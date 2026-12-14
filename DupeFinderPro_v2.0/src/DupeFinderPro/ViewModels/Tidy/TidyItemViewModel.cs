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

    /// <summary>빈 폴더 한 줄인지. 파일이 아니므로 크기가 없고, 판정(Jev)에도 보내지 않는다.</summary>
    public bool IsFolder { get; private set; }

    /// <summary>같은 파일 묶음 번호. 0이면 묶음에 들지 않는다.</summary>
    public int GroupId { get; private set; }

    public string GroupHash { get; private set; } = string.Empty;

    /// <summary>묶음에 든 파일 수(처음 찾았을 때).</summary>
    public int GroupSize { get; private set; }

    /// <summary>묶음에서 남길 것으로 정한 파일인지.</summary>
    public bool IsGroupKeeper { get; private set; }

    /// <summary>묶음의 사본인지(남길 것이 아닌 것).</summary>
    public bool IsDuplicateCopy => GroupId > 0 && !IsGroupKeeper;

    /// <summary>묶음에서 사본을 지우면 아끼는 용량(파일 크기 × (수 - 1)). 묶음을 큰 순서로 늘어놓는 데 쓴다.</summary>
    public long GroupWasteBytes => GroupId > 0 ? File.SizeBytes * Math.Max(0, GroupSize - 1) : 0;

    public bool InGroup => GroupId > 0;
    public string GroupText { get; private set; } = string.Empty;
    public bool HasGroupText => GroupText.Length > 0;

    /// <summary>
    /// Jev에 보낼 수 있는지: 보호 파일과 규칙이 이미 지워도 된다고 한 파일은 보내지 않는다.
    /// 같은 파일의 사본(남길 것이 아닌 것)과 빈 폴더도 보내지 않는다. 사본은 남길 것의 판정을 따른다.
    /// </summary>
    public bool IsJudgeable => !IsFolder && !IsDuplicateCopy && !Rule.Protected &&
                               !(Rule.ByRule && Rule.Verdict == TidyVerdict.Delete) && !Judged;

    public TidyItemViewModel(TidyFile file, TidyRuling rule)
    {
        File = file;
        Rule = rule;
        _verdict = rule.Verdict;
        _reason = rule.Reason;
        _source = rule.ByRule ? "규칙" : string.Empty;
    }

    /// <summary>빈 폴더 한 줄을 만든다. 최근 30일 안에 바뀐 빈 폴더는 곧 쓸 수도 있으니 "확인 필요"로 둔다.</summary>
    public static TidyItemViewModel ForEmptyFolder(string path, DateTime modified, DateTime now)
    {
        var file = new TidyFile(path, 0, modified, modified, modified, false, false);
        var recent = now - modified < TidyRules.RecentWindow;
        var rule = recent
            ? new TidyRuling(TidyVerdict.Review, "비어 있지만 최근 30일 안에 바뀐 폴더", false)
            : new TidyRuling(TidyVerdict.Delete, "안에 파일이 하나도 없는 폴더", true);
        return new TidyItemViewModel(file, rule) { IsFolder = true };
    }

    /// <summary>같은 파일 묶음에 넣는다. 사본은 규칙이 보호하지 않는 한 "지워도 됨"으로 바뀐다.</summary>
    public void JoinGroup(int groupId, int size, bool keeper, string keeperPath, string contentHash = "")
    {
        GroupId = groupId;
        GroupHash = contentHash;
        GroupSize = size;
        IsGroupKeeper = keeper;
        if (keeper)
        {
            GroupText = $"같은 파일 {size}개 중 남길 것";
            Reason = $"내용이 같은 파일 {size}개 중 남길 것으로 골랐습니다.";
        }
        else if (Rule.Protected)
        {
            GroupText = $"같은 파일 {size}개 중 하나";
            Reason = $"내용이 같은 파일이 더 있지만 {Rule.Reason}라 남깁니다.";
        }
        else
        {
            GroupText = $"같은 파일 {size}개 중 사본";
            Verdict = TidyVerdict.Delete;
            Source = "같은 파일";
            Reason = $"내용이 같은 사본입니다. 남길 것: {keeperPath}";
        }
        NotifyGroup();
    }

    /// <summary>묶음에서 하나만 남았을 때 묶음 표시를 거둔다.</summary>
    public void LeaveGroup()
    {
        GroupId = 0;
        GroupHash = string.Empty;
        GroupSize = 0;
        IsGroupKeeper = false;
        GroupText = string.Empty;
        Reason = "같은 파일의 사본을 정리하고 남은 하나";
        Verdict = TidyVerdict.Keep;
        Source = string.Empty;
        NotifyGroup();
    }

    private void NotifyGroup()
    {
        OnPropertyChanged(nameof(GroupId));
        OnPropertyChanged(nameof(InGroup));
        OnPropertyChanged(nameof(IsGroupKeeper));
        OnPropertyChanged(nameof(IsDuplicateCopy));
        OnPropertyChanged(nameof(GroupText));
        OnPropertyChanged(nameof(HasGroupText));
    }

    private static readonly char[] Slashes = ['\\', '/'];
    public string FileName => IsFolder ? Path.GetFileName(File.FullPath.TrimEnd(Slashes)) is { Length: > 0 } n ? n : File.FullPath : File.FileName;
    public string Folder => Path.GetDirectoryName(IsFolder ? File.FullPath.TrimEnd(Slashes) : File.FullPath) ?? string.Empty;
    public string SizeText => IsFolder ? "—" : FormatBytes(File.SizeBytes);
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

    /// <summary>전체 판정에서 Jev가 낸 답을 남긴다. 화면의 판정·사유·출처는 바꾸지 않는다(보호 파일 등 평소 보내지 않는 파일용).</summary>
    public void RecordJevAnswer(TidyJudgement j) => JevAnswer = j;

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
