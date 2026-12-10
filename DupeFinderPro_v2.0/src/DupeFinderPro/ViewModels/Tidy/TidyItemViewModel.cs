using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DupeFinderPro.Application;

namespace DupeFinderPro.ViewModels.Tidy;

/// <summary>정리 후보 한 줄. 판정은 규칙이 먼저 매기고, Jev 판정을 받으면 바뀐다. 체크는 사용자만 한다.</summary>
public sealed partial class TidyItemViewModel : ObservableObject
{
    public TidyFile File { get; }
    public TidyRuling Rule { get; }

    [ObservableProperty] private TidyVerdict _verdict;
    [ObservableProperty] private string _reason;
    [ObservableProperty] private string _source;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isJudging;

    /// <summary>Jev에 이미 물었는지(성공한 경우만). 같은 파일을 다시 보내지 않는다.</summary>
    public bool Judged { get; private set; }

    /// <summary>Jev가 확신하지 못해 한 단계 위 모델(agy)에 물을 수 있는지.</summary>
    public bool JevUnsure { get; private set; }

    /// <summary>agy에 이미 물었는지(성공한 경우만).</summary>
    public bool Escalated { get; private set; }

    /// <summary>Jev가 준 답(실패 포함). 물은 적이 없으면 null.</summary>
    public TidyJudgement? JevAnswer { get; private set; }

    /// <summary>agy가 준 답(실패 포함). 물은 적이 없으면 null.</summary>
    public TidyJudgement? AgyAnswer { get; private set; }

    /// <summary>Jev에 보낼 수 있는지: 보호 파일과 규칙이 이미 지워도 된다고 한 파일은 보내지 않는다.</summary>
    public bool IsJudgeable => !Rule.Protected && !(Rule.ByRule && Rule.Verdict == TidyVerdict.Delete) && !Judged;

    public TidyItemViewModel(TidyFile file, TidyRuling rule)
    {
        File = file;
        Rule = rule;
        _verdict = rule.Verdict;
        _reason = rule.Reason;
        _source = rule.ByRule ? "규칙" : string.Empty;
    }

    public string FileName => File.FileName;
    public string Folder => Path.GetDirectoryName(File.FullPath) ?? string.Empty;
    public string SizeText => FormatBytes(File.SizeBytes);
    public string ModifiedText => File.LastModified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public string VerdictText => Verdict switch
    {
        TidyVerdict.Delete => "지워도 됨",
        TidyVerdict.Keep => "남김",
        _ => "확인 필요"
    };

    public bool IsDelete => Verdict == TidyVerdict.Delete;
    public bool IsReview => Verdict == TidyVerdict.Review;
    public bool IsKeep => Verdict == TidyVerdict.Keep;
    public bool HasSource => Source.Length > 0;

    partial void OnVerdictChanged(TidyVerdict value)
    {
        OnPropertyChanged(nameof(VerdictText));
        OnPropertyChanged(nameof(IsDelete));
        OnPropertyChanged(nameof(IsReview));
        OnPropertyChanged(nameof(IsKeep));
    }

    partial void OnSourceChanged(string value) => OnPropertyChanged(nameof(HasSource));

    /// <summary>
    /// 판정을 반영한다. 판정이 바뀌어도 체크는 건드리지 않는다.
    /// 규칙이 "남김"으로 정한 파일은 확신이 낮을 때 "확인 필요"로 끌어내리지 않고 남김으로 둔다.
    /// </summary>
    public void ApplyJudgement(TidyJudgement j, string who = "Jev")
    {
        // 판정 목록(CSV)용으로 Jev와 agy의 답을 따로 남긴다. 나중 답이 앞의 답을 덮어쓰지 않는다.
        if (who == "Jev") JevAnswer = j; else AgyAnswer = j;
        if (j.Verdict is not { } v)
        {
            Source = $"{who} 실패";
            Reason = j.Error ?? "판정을 받지 못했습니다.";
            return;
        }
        var escalated = who != "Jev";
        if (escalated) Escalated = true; else Judged = true;
        var pct = (int)Math.Round(j.Probability * 100);
        var said = j.Choice == "delete" ? "지워도 됨" : "남김";
        var unsure = v == TidyVerdict.Review;
        if (!escalated) JevUnsure = unsure;
        Verdict = unsure && Rule.Verdict == TidyVerdict.Keep ? TidyVerdict.Keep : v;
        Source = $"{who} {pct}%";
        var note = string.IsNullOrWhiteSpace(j.Note) ? string.Empty : $" — {j.Note.Trim()}";
        Reason = unsure
            ? $"{who}는 \"{said}\" 쪽이지만 확신이 낮음 ({pct}%){note}"
            : $"{who} 판정: {said} ({pct}%){note}";
    }

    /// <summary>비교용으로 agy가 낸 답을 남긴다. 화면의 판정·사유·출처는 바꾸지 않는다.</summary>
    public void RecordComparison(TidyJudgement j) => AgyAnswer = j;

    internal static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024) return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
