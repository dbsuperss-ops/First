using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Application;

/// <summary>LLM이 고른 "남길 사본"과 그 이유. 화면에 보여 줄 뿐, 선택값은 사용자가 [추천대로]를 눌러야 바뀐다.</summary>
/// <param name="Confident">추천한 쪽이 확신하는지. false면 더 강한 추천 방식으로 다시 물을 수 있다.</param>
public sealed record KeeperAdvice(string KeepPath, string Reason, bool Confident = true);

/// <summary>한 그룹의 추천 결과. 실패하면 Advice가 null이고 Error에 화면에 보일 문구가 있다.</summary>
public sealed record KeeperAdviceResult(KeeperAdvice? Advice, string? Error);

/// <summary>추천을 누가 하는지. agy CLI는 사용자가 로그인한 agy 계정을, API는 Anthropic API 키를 쓴다.</summary>
public enum AdvisorProvider { AgyCli, AnthropicApi, Jev }

/// <summary>
/// 애매한 그룹에서 남길 사본을 추천받는다. 파일 경로·크기·날짜를 외부로 보내므로
/// 보내기 전에 한 번 동의해야 쓴다. 추천은 삭제를 직접 정하지 않는다. 해시·그룹·실행은 앱이 한다.
/// </summary>
public interface IKeeperAdvisor
{
    /// <summary>지금 고른 방식으로 추천을 받을 수 있는지.</summary>
    bool IsConfigured { get; }

    /// <summary>지금 고른 방식. 방식을 하나만 아는 구현은 API로 답한다.</summary>
    AdvisorProvider Provider => AdvisorProvider.AnthropicApi;
    void SetProvider(AdvisorProvider provider) { }
    bool AgyInstalled => false;
    bool ApiKeyReady => IsConfigured;

    /// <summary>키를 이 PC 사용자만 풀 수 있게 암호화해 저장한다. 빈 문자열이면 지운다. API 방식에서만 쓴다.</summary>
    void SaveKey(string key);

    /// <exception cref="KeeperAdviceException">추천을 받지 못했을 때. 문구는 화면에 그대로 보인다.</exception>
    Task<KeeperAdvice> AdviseAsync(IReadOnlyList<FileEntry> files, CancellationToken ct);

    /// <summary>여러 그룹을 한 번에. 결과는 groups와 같은 순서다. 기본은 하나씩 부른다.</summary>
    async Task<IReadOnlyList<KeeperAdviceResult>> AdviseManyAsync(IReadOnlyList<IReadOnlyList<FileEntry>> groups, CancellationToken ct)
    {
        var results = new List<KeeperAdviceResult>(groups.Count);
        foreach (var g in groups)
        {
            try { results.Add(new KeeperAdviceResult(await AdviseAsync(g, ct), null)); }
            catch (KeeperAdviceException ex) { results.Add(new KeeperAdviceResult(null, ex.Message)); }
        }
        return results;
    }
}

public sealed class KeeperAdviceException(string message, Exception? inner = null) : Exception(message, inner);
