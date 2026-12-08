using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>
/// 이 PC에 설치된 agy CLI(사용자가 로그인한 계정)로 추천을 받는다. API 키가 필요 없다.
/// 한 번 부를 때 프로세스를 띄우는 데 시간이 걸리므로(측정 약 20초) 여러 그룹을 한 번에 보낸다.
/// agy는 파일을 고치지 못하게 plan 모드·sandbox로, 빈 임시 폴더에서 띄운다. 경로는 글로만 넘기고 폴더를 열어 주지 않는다.
/// 해시·그룹 판정·삭제는 앱이 하고, agy는 "어느 사본을 남길지" 의견만 낸다.
/// </summary>
public sealed class AgyKeeperAdvisor : IKeeperAdvisor
{
    /// <summary>한 번 부르는 시간 한도. 넘으면 프로세스를 끝내고 실패로 알린다.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(4);
    private const int MaxPromptChars = 24_000;

    private const string Schema =
        """
        {"type":"object","properties":{"items":{"type":"array","items":{"type":"object","properties":{
        "group":{"type":"integer"},"keep_index":{"type":"integer"},"reason":{"type":"string"},"confident":{"type":"boolean"}},
        "required":["group","keep_index","reason","confident"],"additionalProperties":false}}},
        "required":["items"],"additionalProperties":false}
        """;

    private readonly string? _exe = FindExe();

    public bool IsConfigured => _exe is not null;

    public void SaveKey(string key) { }

    public static string? FindExe()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
        if (File.Exists(local))
            return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "agy.exe");
                if (dir.Length > 0 && File.Exists(p))
                    return p;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public async Task<KeeperAdvice> AdviseAsync(IReadOnlyList<FileEntry> files, CancellationToken ct)
    {
        var r = (await AdviseManyAsync([files], ct))[0];
        return r.Advice ?? throw new KeeperAdviceException(r.Error ?? "추천을 받지 못했습니다.");
    }

    public async Task<IReadOnlyList<KeeperAdviceResult>> AdviseManyAsync(IReadOnlyList<IReadOnlyList<FileEntry>> groups, CancellationToken ct)
    {
        if (_exe is null)
            return Fail(groups, "agy CLI를 찾지 못했습니다.");

        var listing = groups.Select((files, g) => new
        {
            group = g,
            copies = files.Select((f, i) => new
            {
                index = i,
                path = f.FullPath,
                size_bytes = f.SizeBytes,
                modified = f.LastModified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                created = f.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                path_class = f.Class.ToString().ToLowerInvariant(),
                program_file = f.IsProgramFile
            })
        });
        var prompt = AdvicePrompt.SystemPrompt +
                     "\n\nDo not use any tools and do not open any file or folder; decide from this text only.\n" +
                     "Each group below is a separate set of identical copies. Return one item per group, using the group number given.\n\n" +
                     JsonSerializer.Serialize(listing, new JsonSerializerOptions
                     {
                         Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                     });

        // 글은 명령줄로 넘긴다(Windows 한도 약 32,000자). 길면 그룹을 반으로 나눠 따로 부른다.
        if (prompt.Length > MaxPromptChars)
        {
            if (groups.Count == 1)
                return Fail(groups, "경로가 너무 많아 agy로 보내지 못했습니다.");
            var half = groups.Count / 2;
            var first = await AdviseManyAsync(groups.Take(half).ToList(), ct);
            var second = await AdviseManyAsync(groups.Skip(half).ToList(), ct);
            return first.Concat(second).ToList();
        }

        // 빈 임시 폴더에서 띄운다: agy의 작업 폴더에 사용자의 파일이 없게 한다.
        string? work = null;
        try
        {
            work = Directory.CreateTempSubdirectory("filewitch-agy-").FullName;
            var schemaFile = Path.Combine(work, "schema.json");
            await File.WriteAllTextAsync(schemaFile, Schema, new UTF8Encoding(false), ct);

            var psi = new ProcessStartInfo(_exe)
            {
                WorkingDirectory = work,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { "--output-format", "json", "--json-schema", schemaFile, "--mode", "plan", "--sandbox",
                                      "--effort", "low", "--disable-slash-commands",
                                      "--print-timeout", $"{(int)Timeout.TotalSeconds}s", $"-p={prompt}" })
                psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("agy를 시작하지 못했습니다.");
            proc.StandardInput.Close();
            var stdout = proc.StandardOutput.ReadToEndAsync(ct);
            var stderr = proc.StandardError.ReadToEndAsync(ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout + TimeSpan.FromSeconds(30));
            try
            {
                await proc.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                // 읽기 태스크가 취소·실패 상태로 남지 않게 마무리한다.
                try { await Task.WhenAll(stdout, stderr); } catch (Exception) { }
                return Fail(groups, ct.IsCancellationRequested ? "취소했습니다." : "agy가 제때 답하지 않았습니다.");
            }

            var output = await stdout;
            if (proc.ExitCode != 0)
            {
                var err = (await stderr).Trim();
                return Fail(groups, $"agy 실행 실패: {FirstLine(err.Length > 0 ? err : output)}");
            }
            return Parse(output, groups);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return Fail(groups, $"agy를 실행하지 못했습니다: {ex.Message}");
        }
        finally
        {
            if (work is not null)
            {
                try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>agy --output-format json 의 structured_output.items 를 그룹 순서대로 맞춘다. 빠지거나 범위 밖이면 그 그룹만 실패.</summary>
    internal static IReadOnlyList<KeeperAdviceResult> Parse(string output, IReadOnlyList<IReadOnlyList<FileEntry>> groups)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var status) && status.GetString() != "SUCCESS")
                return Fail(groups, $"agy가 답하지 못했습니다({status.GetString()}).");
            if (!root.TryGetProperty("structured_output", out var so) || !so.TryGetProperty("items", out var items))
                return Fail(groups, "agy 답에서 추천을 찾지 못했습니다.");

            var byGroup = new Dictionary<int, KeeperAdviceResult>();
            foreach (var it in items.EnumerateArray())
            {
                var g = it.GetProperty("group").GetInt32();
                var k = it.GetProperty("keep_index").GetInt32();
                if (g < 0 || g >= groups.Count || byGroup.ContainsKey(g))
                    continue;
                if (k < 0 || k >= groups[g].Count)
                {
                    byGroup[g] = new KeeperAdviceResult(null, "추천 결과가 목록에 없는 파일을 가리킵니다.");
                    continue;
                }
                var reason = it.GetProperty("reason").GetString() ?? string.Empty;
                if (!it.GetProperty("confident").GetBoolean())
                    reason = "확신 낮음: " + reason;
                byGroup[g] = new KeeperAdviceResult(new KeeperAdvice(groups[g][k].FullPath, reason), null);
            }
            return groups.Select((_, g) => byGroup.GetValueOrDefault(g) ?? new KeeperAdviceResult(null, "agy가 이 그룹에 답하지 않았습니다.")).ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Fail(groups, "agy 답을 읽지 못했습니다.");
        }
    }

    private static List<KeeperAdviceResult> Fail(IReadOnlyList<IReadOnlyList<FileEntry>> groups, string message) =>
        groups.Select(_ => new KeeperAdviceResult(null, message)).ToList();

    private static string FirstLine(string s)
    {
        var line = s.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
        return line.Length > 160 ? line[..160] + "…" : line;
    }
}
