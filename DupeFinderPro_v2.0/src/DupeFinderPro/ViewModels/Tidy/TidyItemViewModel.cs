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

    /// <summary>Jev 판정을 반영한다. 규칙이 정한 줄에는 부르지 않는다. 판정이 바뀌어도 체크는 건드리지 않는다.</summary>
    public void ApplyJudgement(TidyJudgement j)
    {
        if (j.Verdict is not { } v)
        {
            Source = "Jev 실패";
            Reason = j.Error ?? "판정을 받지 못했습니다.";
            return;
        }
        Judged = true;
        Verdict = v;
        var pct = (int)Math.Round(j.Probability * 100);
        var said = j.Choice == "delete" ? "지워도 됨" : "남김";
        Source = $"Jev {pct}%";
        Reason = v == TidyVerdict.Review
            ? $"Jev는 \"{said}\" 쪽이지만 확신이 낮음 ({pct}%)"
            : $"Jev 판정: {said} ({pct}%)";
    }

    internal static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024) return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
