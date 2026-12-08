using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DupeFinderPro.Application;

namespace DupeFinderPro.Infrastructure.Tidy;

/// <summary>
/// TypeSafe의 판단 전용 모델 Jev를 OpenRouter Decisions API로 부른다. 글을 쓰지 않고, 정해 둔 답
/// (delete / keep) 중 하나와 확률을 돌려준다. 파일마다 한 번씩, 경로·이름·크기·날짜만 보낸다(내용은 보내지 않는다).
/// 확률이 <see cref="TidyRules.JevThreshold"/>보다 낮으면 "확인 필요"로 둔다.
/// 키는 %APPDATA%\DupeFinderPro\jev-key.bin 에 DPAPI(현재 사용자)로 암호화해 둔다. 없으면 OPENROUTER_API_KEY를 쓴다.
/// </summary>
public sealed class JevTidyJudge : ITidyJudge
{
    private const string Endpoint = "https://openrouter.ai/api/alpha/decisions";
    private const string Model = "typesafe/jev-1.13";
    /// <summary>동시에 보내는 요청 수. Jev 한도(분당 1,200건) 안에 머문다.</summary>
    private const int Parallel = 4;

    private static readonly string KeyFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "jev-key.bin");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private string? _key;

    public JevTidyJudge() => _key = LoadKey();

    private string? Key => !string.IsNullOrWhiteSpace(_key) ? _key : Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Key);

    public void SaveKey(string key)
    {
        key = key.Trim();
        if (key.Length == 0)
        {
            if (File.Exists(KeyFile))
                File.Delete(KeyFile);
            _key = null;
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
        File.WriteAllBytes(KeyFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        _key = key;
    }

    private static string? LoadKey()
    {
        try
        {
            return File.Exists(KeyFile)
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), null, DataProtectionScope.CurrentUser))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<TidyJudgement>> JudgeAsync(IReadOnlyList<TidyFile> files, IProgress<int>? progress, CancellationToken ct)
    {
        var key = Key;
        if (string.IsNullOrWhiteSpace(key))
            return files.Select(_ => Failed("OpenRouter 키가 없습니다.")).ToList();

        var results = new TidyJudgement?[files.Count];
        var done = 0;
        string? fatal = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var gate = new SemaphoreSlim(Parallel);
        var now = DateTime.Now;

        var tasks = files.Select(async (file, i) =>
        {
            await gate.WaitAsync(stop.Token).ConfigureAwait(false);
            try
            {
                results[i] = await JudgeOneAsync(key, file, now, stop.Token).ConfigureAwait(false);
            }
            catch (JevFatalException ex)
            {
                // 키가 틀렸거나 잔액이 없으면 나머지도 같은 답이 온다. 더 보내지 않는다.
                fatal ??= ex.Message;
                stop.Cancel();
            }
            finally
            {
                gate.Release();
                progress?.Report(Interlocked.Increment(ref done));
            }
        }).ToList();

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 사용자가 취소했거나 위에서 멈췄다. 받은 판정은 그대로 둔다.
        }

        var leftover = fatal ?? "취소했습니다.";
        return results.Select(r => r ?? Failed(leftover)).ToList();
    }

    private static async Task<TidyJudgement> JudgeOneAsync(string key, TidyFile file, DateTime now, CancellationToken ct)
    {
        var body = BuildRequest(file, now);
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            req.Headers.Add("X-Title", "Filewitch");

            HttpResponseMessage resp;
            try
            {
                resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                return Failed($"Jev에 연결하지 못했습니다: {ex.Message}");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return Failed("Jev가 제때 답하지 않았습니다.");
            }

            using (resp)
            {
                switch (resp.StatusCode)
                {
                    case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                        throw new JevFatalException("OpenRouter 키가 맞지 않습니다.");
                    case HttpStatusCode.PaymentRequired:
                        throw new JevFatalException("OpenRouter 잔액이 부족합니다.");
                    case HttpStatusCode.TooManyRequests when attempt < 3:
                        await Task.Delay(TimeSpan.FromSeconds(2 << attempt), ct).ConfigureAwait(false);
                        continue;
                }
                var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    return Failed($"Jev 응답 오류 (HTTP {(int)resp.StatusCode})");
                return Parse(text);
            }
        }
    }

    /// <summary>Decisions API 요청 본문. 파일 하나가 state, 질문은 delete/keep 고르기 하나.</summary>
    internal static string BuildRequest(TidyFile f, DateTime now)
    {
        var request = new
        {
            model = Model,
            state = new
            {
                path = f.FullPath,
                file_name = f.FileName,
                extension = f.Extension,
                size = SizeText(f.SizeBytes),
                modified = f.LastModified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                last_opened = f.LastAccessed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                days_since_modified = (int)Math.Max(0, (now - f.LastModified).TotalDays),
                folder_kind = f.InDisposableFolder ? "downloads or temporary folder" : "regular folder",
            },
            questions = new Dictionary<string, object>
            {
                ["verdict"] = new
                {
                    type = "choice",
                    instructions =
                        "This file is on a personal Windows PC. Should it be cleaned up to free space? " +
                        "Judge only from the path, name, size and dates. A file marked delete is moved to a holding area " +
                        "that the user reviews, so choose delete only when the file is clearly leftover or replaceable.",
                    criteria = new Dictionary<string, string>
                    {
                        ["delete"] = "Leftover or easy to get again: an installer or setup package that was already used, " +
                                     "a failed or partial download, an old log, cache, dump or temporary file, " +
                                     "a numbered extra copy such as 'name (1)', or an archive whose contents were likely extracted.",
                        ["keep"] = "Something the user made, collected or would miss: personal documents, photos, videos, music, " +
                                   "project or source files, game saves, licenses, keys, receipts, or anything unique or hard to get again.",
                    }
                }
            }
        };
        return JsonSerializer.Serialize(request, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    /// <summary>answers.verdict.choice와 그 확률을 읽어 확신도로 거른다.</summary>
    internal static TidyJudgement Parse(string json, double threshold = TidyRules.JevThreshold)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("answers", out var answers) ||
                !answers.TryGetProperty("verdict", out var verdict) ||
                !verdict.TryGetProperty("choice", out var choiceEl) ||
                choiceEl.GetString() is not { } choice)
                return Failed("Jev 답에서 판정을 찾지 못했습니다.");

            var p = verdict.TryGetProperty("probabilities", out var probs) && probs.TryGetProperty(choice, out var pe) &&
                    pe.ValueKind == JsonValueKind.Number
                ? pe.GetDouble()
                : 0;
            if (choice is not ("delete" or "keep"))
                return Failed($"Jev가 모르는 답을 냈습니다({choice}).");
            return new TidyJudgement(TidyRules.FromJev(choice, p, threshold), choice, p, null);
        }
        catch (JsonException)
        {
            return Failed("Jev 답을 읽지 못했습니다.");
        }
    }

    private static TidyJudgement Failed(string message) => new(null, null, 0, message);

    private static string SizeText(long bytes) => bytes switch
    {
        >= 1_073_741_824 => $"{bytes / 1_073_741_824.0:F1} GB",
        >= 1_048_576 => $"{bytes / 1_048_576.0:F1} MB",
        >= 1_024 => $"{bytes / 1_024.0:F0} KB",
        _ => $"{bytes} B"
    };

    private sealed class JevFatalException(string message) : Exception(message);
}
