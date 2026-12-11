using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Tidy;

namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>
/// Jev(TypeSafe의 판단 전용 모델)로 남길 사본을 고른다. 그룹의 사본마다 "이 사본을 남길까?"를 물어
/// 남길 확률이 가장 높은 사본을 추천한다. 그 확률이 85% 미만이면 확신 낮음으로 표시한다(허브가 agy로 다시 물을 수 있다).
/// 경로·이름·크기·날짜만 OpenRouter로 보내고 파일 내용은 보내지 않는다. 키는 파일 분류 화면과 같은 것을 쓴다.
/// </summary>
public sealed class JevKeeperAdvisor(JevTidyJudge jev) : IKeeperAdvisor
{
    public bool IsConfigured => jev.IsConfigured;

    public void SaveKey(string key) => jev.SaveKey(key);

    public async Task<KeeperAdvice> AdviseAsync(IReadOnlyList<FileEntry> files, CancellationToken ct)
    {
        var r = (await AdviseManyAsync([files], ct))[0];
        return r.Advice ?? throw new KeeperAdviceException(r.Error ?? "추천을 받지 못했습니다.");
    }

    public async Task<IReadOnlyList<KeeperAdviceResult>> AdviseManyAsync(IReadOnlyList<IReadOnlyList<FileEntry>> groups, CancellationToken ct)
    {
        // 사본마다 요청 하나. 모두 한 번에 보내 Jev의 동시 처리 한도 안에서 돌린다.
        var model = jev.ModelName;
        var bodies = groups.SelectMany(g => g.Select(f => JevTidyJudge.BuildKeeperRequest(f, g.Count, model))).ToList();
        var answers = await jev.SendAllAsync(bodies, null, ct);

        var results = new List<KeeperAdviceResult>(groups.Count);
        var at = 0;
        foreach (var g in groups)
        {
            results.Add(Pick(g, answers.Skip(at).Take(g.Count).ToList()));
            at += g.Count;
        }
        return results;
    }

    /// <summary>남길 확률이 가장 높은 사본을 고른다. 하나라도 답을 못 받았으면 그 그룹은 실패로 둔다.</summary>
    internal static KeeperAdviceResult Pick(IReadOnlyList<FileEntry> group, IReadOnlyList<TidyJudgement> answers)
    {
        var failed = answers.FirstOrDefault(a => a.Choice is null);
        if (failed is not null)
            return new KeeperAdviceResult(null, failed.Error ?? "Jev 답을 받지 못했습니다.");

        var best = -1;
        var bestKeep = -1.0;
        for (var i = 0; i < group.Count; i++)
        {
            // 두 답(keep/delete)뿐이라 고른 답의 확률로 "남길 확률"을 구한다.
            var keep = answers[i].Choice == "keep" ? answers[i].Probability : 1 - answers[i].Probability;
            if (keep > bestKeep) { bestKeep = keep; best = i; }
        }
        if (best < 0)
            return new KeeperAdviceResult(null, "Jev 답을 받지 못했습니다.");

        var pct = (int)Math.Round(bestKeep * 100);
        var confident = bestKeep >= TidyRules.JevThreshold;
        var reason = confident
            ? $"Jev: 이 사본을 남길 확률 {pct}%"
            : $"확신 낮음: Jev가 이 사본을 남길 확률 {pct}%";
        return new KeeperAdviceResult(new KeeperAdvice(group[best].FullPath, reason, confident), null);
    }
}
