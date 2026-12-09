using System.Text.Json;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Tidy;

namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>
/// 추천 방식(Jev / agy CLI / Anthropic API)을 골라 그쪽으로 넘긴다. Jev가 확신하지 못한 그룹은 agy가 있으면 agy로 다시 묻는다. 고른 방식은 %APPDATA%\DupeFinderPro\advisor.json 에 남긴다.
/// 처음에는 agy가 설치돼 있으면 agy, 없으면 API.
/// </summary>
public sealed class KeeperAdvisorHub : IKeeperAdvisor
{
    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "advisor.json");

    private readonly AgyKeeperAdvisor _agy = new();
    private readonly ClaudeKeeperAdvisor _api = new();
    private readonly JevKeeperAdvisor _jev;

    public KeeperAdvisorHub(JevTidyJudge? jev = null)
    {
        _jev = new JevKeeperAdvisor(jev ?? new JevTidyJudge());
        Provider = Load() ?? (_agy.IsConfigured ? AdvisorProvider.AgyCli : AdvisorProvider.AnthropicApi);
    }

    public AdvisorProvider Provider { get; private set; }

    public bool AgyInstalled => _agy.IsConfigured;
    /// <summary>지금 고른 방식의 키가 있는지(agy는 키가 필요 없다).</summary>
    public bool ApiKeyReady => Provider == AdvisorProvider.Jev ? _jev.IsConfigured : _api.IsConfigured;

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

    private IKeeperAdvisor Current => Provider switch
    {
        AdvisorProvider.AgyCli => _agy,
        AdvisorProvider.Jev => _jev,
        _ => _api
    };

    public bool IsConfigured => Current.IsConfigured;

    public void SaveKey(string key) => Current.SaveKey(key);

    public async Task<KeeperAdvice> AdviseAsync(IReadOnlyList<FileEntry> files, CancellationToken ct)
    {
        if (Provider != AdvisorProvider.Jev)
            return await Current.AdviseAsync(files, ct);
        var r = (await AdviseManyAsync([files], ct))[0];
        return r.Advice ?? throw new KeeperAdviceException(r.Error ?? "추천을 받지 못했습니다.");
    }

    public async Task<IReadOnlyList<KeeperAdviceResult>> AdviseManyAsync(IReadOnlyList<IReadOnlyList<FileEntry>> groups, CancellationToken ct)
    {
        var results = (await Current.AdviseManyAsync(groups, ct)).ToList();
        if (Provider != AdvisorProvider.Jev || !_agy.IsConfigured)
            return results;

        // Jev가 확신하지 못했거나 답을 못 받은 그룹은 한 단계 위 모델(agy)에 다시 묻는다.
        var again = Enumerable.Range(0, groups.Count)
            .Where(i => i < results.Count && results[i].Advice is not { Confident: true } && !ct.IsCancellationRequested).ToList();
        if (again.Count == 0)
            return results;
        var second = await _agy.AdviseManyAsync(again.Select(i => groups[i]).ToList(), ct);
        for (var k = 0; k < again.Count; k++)
        {
            if (second[k].Advice is { } a)
                results[again[k]] = new KeeperAdviceResult(a with { Reason = "Jev 확신 낮아 agy가 다시 판단: " + a.Reason }, null);
            // agy도 못 받았으면 Jev가 낸 결과(확신 낮음 표시)를 그대로 둔다.
        }
        return results;
    }
}
