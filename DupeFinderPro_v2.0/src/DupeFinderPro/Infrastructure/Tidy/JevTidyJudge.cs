using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DupeFinderPro.Application;
using DupeFinderPro.Infrastructure.Storage;

namespace DupeFinderPro.Infrastructure.Tidy;

/// <summary>
/// TypeSafe의 판단 전용 모델 Jev를 Decisions API(TypeSafe 직접 또는 OpenRouter)로 부른다. 글을 쓰지 않고, 정해 둔 답
/// (delete / keep) 중 하나와 확률을 돌려준다. 파일마다 한 번씩, 경로·이름·크기·날짜만 보낸다(내용은 보내지 않는다).
/// 확률이 <see cref="TidyRules.JevThreshold"/>보다 낮으면 "확인 필요"로 둔다.
/// 키는 %APPDATA%\DupeFinderPro\jev-key.bin 에 DPAPI(현재 사용자)로 암호화해 둔다. 없으면 TYPESAFE_API_KEY, OPENROUTER_API_KEY 순으로 쓴다.
/// </summary>
public sealed class JevTidyJudge : ITidyJudge
{
    // 키 모양으로 길을 고른다. OpenRouter 키(sk-or-…)는 OpenRouter로, 그 밖의 키는 TypeSafe 직접 API로 보낸다.
    // 요청·응답 형식은 둘이 같고 주소와 모델 이름만 다르다.
    private const string OpenRouterEndpoint = "https://openrouter.ai/api/alpha/decisions";
    private const string DirectEndpoint = "https://api.typesafe.ai/v1/systemone";
    private const string Model = "typesafe/jev-1.13";
    private const string DirectModel = "jev-latest";

    internal static bool IsOpenRouterKey(string key) => key.StartsWith("sk-or-", StringComparison.Ordinal);
    /// <summary>동시에 보내는 요청 수. Jev 한도(분당 1,200건) 안에 머문다.</summary>
    private const int Parallel = 4;

    private const string KeyFileName = "jev-key.bin";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private string? _key;

    public JevTidyJudge() => _key = LoadKey();

    private string? Key => !string.IsNullOrWhiteSpace(_key) ? _key : EnvKey("TYPESAFE_API_KEY") ?? EnvKey("OPENROUTER_API_KEY");

    private static string? EnvKey(string name) =>
        Environment.GetEnvironmentVariable(name) is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    /// <summary>키에 맞는 주소와 모델 이름. sk-or- 키는 OpenRouter, 그 밖은 TypeSafe 직접 API.</summary>
    internal static (string Endpoint, string Model) RouteFor(string key) =>
        IsOpenRouterKey(key) ? (OpenRouterEndpoint, Model) : (DirectEndpoint, DirectModel);

    /// <summary>지금 키로 보낼 때 요청 본문에 넣을 모델 이름(키가 없으면 OpenRouter 쪽 이름).</summary>
    internal string ModelName => Key is { } k ? RouteFor(k).Model : Model;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Key);

    public void SaveKey(string key)
    {
        key = key.Trim();
        SecretStore.Save(KeyFileName, key);
        _key = key.Length == 0 ? null : key;
    }

    private static string? LoadKey() => SecretStore.Load(KeyFileName);

    public Task<IReadOnlyList<TidyJudgement>> JudgeAsync(IReadOnlyList<TidyFile> files, IProgress<int>? progress, CancellationToken ct)
    {
        var now = DateTime.Now;
        var model = ModelName;
        return SendAllAsync(files.Select(f => BuildRequest(f, now, model)).ToList(), progress, ct);
    }

    /// <summary>요청 본문마다 Decisions API를 한 번씩 부른다(동시에 <see cref="Parallel"/>개). 결과는 같은 순서다.</summary>
    internal async Task<IReadOnlyList<TidyJudgement>> SendAllAsync(IReadOnlyList<string> bodies, IProgress<int>? progress, CancellationToken ct)
    {
        var key = Key;
        if (string.IsNullOrWhiteSpace(key))
            return bodies.Select(_ => Failed("Jev 키가 없습니다.")).ToList();

        var results = new TidyJudgement?[bodies.Count];
        var done = 0;
        string? fatal = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var gate = new SemaphoreSlim(Parallel);

        var tasks = bodies.Select(async (body, i) =>
        {
            await gate.WaitAsync(stop.Token).ConfigureAwait(false);
            try
            {
                results[i] = await JudgeOneAsync(key, body, stop.Token).ConfigureAwait(false);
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

    private static async Task<TidyJudgement> JudgeOneAsync(string key, string body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, RouteFor(key).Endpoint)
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
                LogError($"연결 실패: {ex.Message}", null);
                return Failed($"Jev에 연결하지 못했습니다: {ex.Message}");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                LogError("시간 초과(30초)", null);
                return Failed("Jev가 제때 답하지 않았습니다.");
            }

            using (resp)
            {
                switch (resp.StatusCode)
                {
                    case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                        LogError($"HTTP {(int)resp.StatusCode} 키 거부", null);
                        throw new JevFatalException("Jev 키가 맞지 않습니다.");
                    // 요청 자체가 거절되면(모델 이름·형식 문제) 나머지도 같은 답이 온다. 더 보내지 않는다.
                    case HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity:
                        var rejected = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        LogError($"HTTP {(int)resp.StatusCode} 요청 거절", rejected);
                        throw new JevFatalException($"Jev가 요청을 받아들이지 않았습니다 (HTTP {(int)resp.StatusCode}). jev-errors.log를 확인하세요.");
                    case HttpStatusCode.PaymentRequired:
                        LogError("HTTP 402 잔액 부족", null);
                        throw new JevFatalException("Jev 잔액이 부족합니다.");
                    case HttpStatusCode.TooManyRequests when attempt < 3:
                        await Task.Delay(TimeSpan.FromSeconds(2 << attempt), ct).ConfigureAwait(false);
                        continue;
                }
                var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    LogError($"HTTP {(int)resp.StatusCode}", text);
                    return Failed($"Jev 응답 오류 (HTTP {(int)resp.StatusCode})");
                }
                var judged = Parse(text);
                if (judged.Verdict is null) LogError(judged.Error ?? "답을 읽지 못함", text);
                return judged;
            }
        }
    }

    /// <summary>Decisions API 요청 본문. 파일 하나가 state, 질문은 delete/keep 고르기 하나.</summary>
    internal static string BuildRequest(TidyFile f, DateTime now, string model = Model)
    {
        var request = new
        {
            model,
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
                                     "or an archive whose contents were likely extracted. " +
                                     "A name like 'name (1)' alone is not enough: the original may not exist, so choose keep.",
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

    /// <summary>
    /// 중복 사본 하나에 대한 요청 본문: "이 사본을 남길까?" keep / delete 중 고르기.
    /// 같은 내용의 사본이 여러 곳에 있고 하나만 남는다는 사실과, 이 사본의 위치·이름·날짜만 보낸다(내용은 보내지 않는다).
    /// </summary>
    internal static string BuildKeeperRequest(Domain.Models.FileEntry f, int copies, string model = Model)
    {
        var request = new
        {
            model,
            state = new
            {
                path = f.FullPath,
                file_name = f.FileName,
                extension = Path.GetExtension(f.FullPath).ToLowerInvariant(),
                size = SizeText(f.SizeBytes),
                modified = f.LastModified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                created = f.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                identical_copies = copies,
                folder_kind = f.Class.ToString().ToLowerInvariant(),
                used_by_a_program = f.IsProgramFile,
            },
            questions = new Dictionary<string, object>
            {
                ["verdict"] = new
                {
                    type = "choice",
                    instructions =
                        "This Windows file has identical copies in other places. Exactly one copy will be kept and the others go to an archive. " +
                        "Should THIS copy be the one that is kept? Judge only from the path, name and dates.",
                    criteria = new Dictionary<string, string>
                    {
                        ["keep"] = "The copy the person thinks of as the original or expects to find later: an organized, long-lived location " +
                                   "(Documents, Pictures, a named project or archive folder), a name without copy markers, " +
                                   "a location a program uses, or a folder marked reference.",
                        ["delete"] = "A redundant copy: Downloads, Desktop clutter, temp or cache, a folder that is itself a copy or backup " +
                                     "('복사본', '- Copy', 'backup', 'old'), or a name with copy markers like '(1)'.",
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
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // 객체가 아닌 요소(null·배열)에 TryGetProperty, 문자열이 아닌 값에 GetString 하면 InvalidOperationException이다.
            return Failed("Jev 답을 읽지 못했습니다.");
        }
    }

    private static readonly object LogLock = new();

    /// <summary>
    /// Jev 호출이 실패하거나 답을 읽지 못한 일을 %APPDATA%\DupeFinderPro\jev-errors.log에 한 줄 남긴다(원인을 나중에 보려는 것).
    /// 키·요청 본문(파일 경로)은 남기지 않고, 응답은 앞 300자만 남긴다. 1MB를 넘으면 새로 시작한다. 쓰기 실패는 무시한다.
    /// </summary>
    private static void LogError(string what, string? response)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "jev-errors.log");
            var snippet = response is null ? string.Empty : " | 응답: " + response.Replace('\r', ' ').Replace('\n', ' ')[..Math.Min(300, response.Length)];
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{snippet}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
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
