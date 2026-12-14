using System.Globalization;
using System.Text.Json;
using DupeFinderPro.Application;
using DupeFinderPro.Infrastructure.Advice;

namespace DupeFinderPro.Infrastructure.Tidy;

/// <summary>
/// Jev가 확신하지 못한 파일을 한 단계 위 모델(이 PC의 agy CLI, 사용자가 로그인한 계정)에 다시 묻는다. API 키가 필요 없다.
/// 파일 여러 개를 한 번에 보낸다(프로세스를 띄우는 데 시간이 걸린다). 경로·이름·크기·날짜만 글로 보내고 내용은 보내지 않는다.
/// 판정은 의견이다: agy는 파일을 고치지 못하는 모드로 돌고, 옮기는 것은 사용자가 고른 파일뿐이다.
/// </summary>
public sealed class AgyTidyJudge : ITidyJudge
{
    /// <summary>한 번 부를 때 보내는 파일 수.</summary>
    public const int BatchSize = 30;

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(4);

    private const string Schema =
        """
        {"type":"object","properties":{"items":{"type":"array","items":{"type":"object","properties":{
        "index":{"type":"integer"},"choice":{"type":"string","enum":["delete","keep"]},
        "confidence":{"type":"number"},"reason":{"type":"string"}},
        "required":["index","choice","confidence","reason"],"additionalProperties":false}}},
        "required":["items"],"additionalProperties":false}
        """;

    private const string Instructions =
        "You help a person clean up a personal Windows PC. For each file below decide whether it can be moved to a holding area " +
        "the user reviews later (choice \"delete\") or should stay (choice \"keep\"). Judge only from the path, name, size and dates; " +
        "do not use any tools and do not open any file or folder. Choose \"delete\" only when the file is clearly leftover or easy to get again: " +
        "an installer that was already used, a failed or partial download, an old log, cache, dump or temporary file, " +
        "or an archive whose contents were likely extracted. A name like \"name (1)\" alone is not enough. " +
        "Choose \"keep\" for anything the user made, collected or would miss: documents, photos, videos, music, project or source files, " +
        "game saves, licenses, keys, receipts, or anything unique or hard to get again. " +
        "Give confidence from 0 to 1 for your choice and a short reason in Korean. Return one item per file, using the index given.";

    private readonly string? _exe = AgyRunner.FindExe();

    public bool IsConfigured => _exe is not null;

    public void SaveKey(string key) { }

    public async Task<IReadOnlyList<TidyJudgement>> JudgeAsync(IReadOnlyList<TidyFile> files, IProgress<int>? progress, CancellationToken ct)
    {
        var results = new List<TidyJudgement>(files.Count);
        for (var i = 0; i < files.Count; i += BatchSize)
        {
            var batch = files.Skip(i).Take(BatchSize).ToList();
            if (ct.IsCancellationRequested)
                results.AddRange(batch.Select(_ => Failed("취소했습니다.")));
            else
                results.AddRange(await JudgeBatchAsync(batch, ct));
            progress?.Report(Math.Min(files.Count, i + batch.Count));
        }
        return results;
    }

    private async Task<IReadOnlyList<TidyJudgement>> JudgeBatchAsync(IReadOnlyList<TidyFile> batch, CancellationToken ct)
    {
        if (_exe is null)
            return batch.Select(_ => Failed("agy CLI를 찾지 못했습니다.")).ToList();

        var prompt = BuildPrompt(batch, DateTime.Now);
        if (prompt.Length > AgyRunner.MaxPromptChars)
        {
            if (batch.Count == 1)
                return [Failed("경로가 너무 길어 agy로 보내지 못했습니다.")];
            var half = batch.Count / 2;
            var first = await JudgeBatchAsync(batch.Take(half).ToList(), ct);
            var second = await JudgeBatchAsync(batch.Skip(half).ToList(), ct);
            return first.Concat(second).ToList();
        }

        var run = await AgyRunner.RunAsync(_exe, prompt, Schema, Timeout, ct);
        return run.Ok ? Parse(run.Output, batch.Count) : batch.Select(_ => Failed(run.Error)).ToList();
    }

    internal static string BuildPrompt(IReadOnlyList<TidyFile> batch, DateTime now)
    {
        var listing = batch.Select((f, i) => new
        {
            index = i,
            path = f.FullPath,
            size_bytes = f.SizeBytes,
            modified = f.LastModified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            last_opened = f.LastAccessed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            days_since_modified = (int)Math.Max(0, (now - f.LastModified).TotalDays),
            folder_kind = f.InDisposableFolder ? "downloads or temporary folder" : "regular folder"
        });
        return Instructions + "\n\n" + JsonSerializer.Serialize(listing, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    /// <summary>agy의 structured_output.items를 파일 순서에 맞춘다. 빠지거나 범위 밖이면 그 파일만 실패. 확신도는 Jev와 같은 기준으로 거른다.</summary>
    internal static IReadOnlyList<TidyJudgement> Parse(string output, int count)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var status) && status.GetString() != "SUCCESS")
                return Fail(count, $"agy가 답하지 못했습니다({status.GetString()}).");
            if (!root.TryGetProperty("structured_output", out var so) || !so.TryGetProperty("items", out var items))
                return Fail(count, "agy 답에서 판정을 찾지 못했습니다.");

            var byIndex = new TidyJudgement?[count];
            foreach (var it in items.EnumerateArray())
            {
                var idx = it.GetProperty("index").GetInt32();
                if (idx < 0 || idx >= count || byIndex[idx] is not null)
                    continue;
                var choice = it.GetProperty("choice").GetString();
                if (choice is not ("delete" or "keep"))
                {
                    byIndex[idx] = Failed($"agy가 모르는 답을 냈습니다({choice}).");
                    continue;
                }
                var p = Math.Clamp(it.GetProperty("confidence").GetDouble(), 0, 1);
                var note = it.GetProperty("reason").GetString();
                byIndex[idx] = new TidyJudgement(TidyRules.FromJev(choice, p), choice, p, null, note);
            }
            return byIndex.Select(j => j ?? Failed("agy가 이 파일에 답하지 않았습니다.")).ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Fail(count, "agy 답을 읽지 못했습니다.");
        }
    }

    private static List<TidyJudgement> Fail(int count, string message) => Enumerable.Range(0, count).Select(_ => Failed(message)).ToList();

    private static TidyJudgement Failed(string message) => new(null, null, 0, message);
}
