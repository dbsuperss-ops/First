using System.Text.Json;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>
/// 추천 방식(agy CLI / Anthropic API)을 골라 그쪽으로 넘긴다. 고른 방식은 %APPDATA%\DupeFinderPro\advisor.json 에 남긴다.
/// 처음에는 agy가 설치돼 있으면 agy, 없으면 API.
/// </summary>
public sealed class KeeperAdvisorHub : IKeeperAdvisor
{
    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "advisor.json");

    private readonly AgyKeeperAdvisor _agy = new();
    private readonly ClaudeKeeperAdvisor _api = new();

    public KeeperAdvisorHub() => Provider = Load() ?? (_agy.IsConfigured ? AdvisorProvider.AgyCli : AdvisorProvider.AnthropicApi);

    public AdvisorProvider Provider { get; private set; }

    public bool AgyInstalled => _agy.IsConfigured;
    public bool ApiKeyReady => _api.IsConfigured;

    public void SetProvider(AdvisorProvider provider)
    {
        Provider = provider;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { provider = provider.ToString() }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static AdvisorProvider? Load()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            return Enum.TryParse<AdvisorProvider>(doc.RootElement.GetProperty("provider").GetString(), out var p) ? p : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private IKeeperAdvisor Current => Provider == AdvisorProvider.AgyCli ? _agy : _api;

    public bool IsConfigured => Current.IsConfigured;

    public void SaveKey(string key) => _api.SaveKey(key);

    public Task<KeeperAdvice> AdviseAsync(IReadOnlyList<FileEntry> files, CancellationToken ct) => Current.AdviseAsync(files, ct);

    public Task<IReadOnlyList<KeeperAdviceResult>> AdviseManyAsync(IReadOnlyList<IReadOnlyList<FileEntry>> groups, CancellationToken ct) =>
        Current.AdviseManyAsync(groups, ct);
}
