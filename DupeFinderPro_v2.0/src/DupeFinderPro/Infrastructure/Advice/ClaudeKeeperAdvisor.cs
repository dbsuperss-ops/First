using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>
/// Claude에게 그룹의 경로·크기·날짜만 보내 남길 사본 하나를 고르게 한다. 파일 내용은 보내지 않는다.
/// 키는 %APPDATA%\DupeFinderPro\advisor-key.bin 에 DPAPI(현재 사용자)로 암호화해 둔다. 없으면 ANTHROPIC_API_KEY를 쓴다.
/// </summary>
public sealed class ClaudeKeeperAdvisor : IKeeperAdvisor
{
    private const string Model = "claude-opus-5-5";

    private static readonly string KeyFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "advisor-key.bin");


    private static readonly OutputConfig Output = new()
    {
        Effort = Effort.Low,
        Format = new JsonOutputFormat
        {
            Schema = new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement("object"),
                ["properties"] = JsonSerializer.SerializeToElement(new
                {
                    keep_index = new { type = "integer", description = "index of the copy to keep" },
                    reason = new { type = "string" },
                    confident = new { type = "boolean" }
                }),
                ["required"] = JsonSerializer.SerializeToElement(new[] { "keep_index", "reason", "confident" }),
                ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
            },
        },
    };

    private string? _key;

    public ClaudeKeeperAdvisor() => _key = LoadKey();

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_key) || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"));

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
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null; // 다른 사용자·다른 PC에서 만든 파일이면 풀 수 없다. 키를 다시 넣게 한다.
        }
    }

    public async Task<KeeperAdvice> AdviseAsync(IReadOnlyList<FileEntry> files, CancellationToken ct)
    {
        if (files.Count < 2)
            throw new KeeperAdviceException("사본이 하나뿐이라 추천할 것이 없습니다.");
        if (!IsConfigured)
            throw new KeeperAdviceException("API 키가 없습니다.");

        AnthropicClient client = string.IsNullOrWhiteSpace(_key) ? new() : new() { ApiKey = _key };

        var listing = files.Select((f, i) => new
        {
            index = i,
            path = f.FullPath,
            size_bytes = f.SizeBytes,
            modified = f.LastModified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            created = f.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            path_class = f.Class.ToString().ToLowerInvariant(),
            program_file = f.IsProgramFile
        });
        var user = "Identical copies:\n" + JsonSerializer.Serialize(listing, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        Message response;
        try
        {
            response = await client.Messages.Create(new MessageCreateParams
            {
                Model = Model,
                MaxTokens = 4000,
                System = AdvicePrompt.SystemPrompt,
                OutputConfig = Output,
                Messages = [new UserMessageParam { Content = user }],
            }, ct);
        }
        catch (AnthropicRateLimitException ex)
        {
            throw new KeeperAdviceException("요청이 많아 잠시 막혔습니다. 조금 뒤에 다시 누르세요.", ex);
        }
        catch (AnthropicUnauthorizedException ex)
        {
            throw new KeeperAdviceException("API 키가 맞지 않습니다. 키를 다시 넣으세요.", ex);
        }
        catch (AnthropicApiException ex)
        {
            throw new KeeperAdviceException($"추천을 받지 못했습니다: {ex.Message}", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new KeeperAdviceException("인터넷에 연결하지 못했습니다.", ex);
        }

        if (response.StopReason == "refusal")
            throw new KeeperAdviceException("이 그룹은 추천을 받지 못했습니다(모델이 거절).");

        var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var index = root.GetProperty("keep_index").GetInt32();
            if (index < 0 || index >= files.Count)
                throw new KeeperAdviceException("추천 결과가 목록에 없는 파일을 가리킵니다.");
            var reason = root.GetProperty("reason").GetString() ?? string.Empty;
            if (!root.GetProperty("confident").GetBoolean())
                reason = "확신 낮음: " + reason;
            return new KeeperAdvice(files[index].FullPath, reason);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new KeeperAdviceException("추천 결과를 읽지 못했습니다.", ex);
        }
    }
}
