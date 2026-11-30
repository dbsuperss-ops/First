namespace DupeFinderPro.ViewModels.Duplicate;

/// <summary>
/// 결과 화면의 한 줄. 그룹 머리와 파일 줄을 한 목록으로 펴서, 화면에 보이는 줄만 만들게 한다(가상화).
/// 그룹 카드마다 파일 목록을 따로 두면, 파일이 많은 그룹을 펼칠 때 그 줄이 한꺼번에 다 만들어진다.
/// </summary>
public abstract class LedgerRow
{
    protected LedgerRow(DuplicateGroupViewModel group) => Group = group;

    public DuplicateGroupViewModel Group { get; }
}

/// <summary>그룹 머리: 체크, 번호, 해시, 파일 수, 낭비 용량, 자동 선택, 펼치기, 임시 폴더 경고.</summary>
public sealed class GroupHeaderRow(DuplicateGroupViewModel group) : LedgerRow(group);

/// <summary>파일 줄. 그룹의 마지막 줄이면 카드 아래 모서리를 둥글게 닫는다.</summary>
public sealed class FileRow(DuplicateGroupViewModel group, FileEntryViewModel file, bool isLast) : LedgerRow(group)
{
    public FileEntryViewModel File { get; } = file;
    public bool IsLast { get; } = isLast;
}
