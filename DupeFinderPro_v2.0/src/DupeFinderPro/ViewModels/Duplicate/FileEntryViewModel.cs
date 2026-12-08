using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.ViewModels.Duplicate;

public sealed partial class FileEntryViewModel : ObservableObject
{
    private readonly Func<FileEntryViewModel, FileAction, Task> _runSingle;
    private readonly Func<FileEntryViewModel, Task> _restore;

    [ObservableProperty] private FileAction _selectedAction = FileAction.Keep;
    [ObservableProperty] private bool _isProcessing;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRestore), nameof(CanAct), nameof(HasInlineMessage))]
    private bool _isDone;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInlineMessage), nameof(IsFailure))]
    private ActionOutcome _outcome;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInlineMessage))]
    private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isChecked = true;

    /// <summary>지금 파일이 있는 위치. 이동하면 새 위치로 바뀐다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullPath), nameof(ShortPath), nameof(CanRestore))]
    private string _currentPath;

    /// <summary>이동·격리·보관함으로 옮긴 파일은 원래 위치로 되돌릴 수 있다. 휴지통으로 보낸 파일은 휴지통에서 복원한다.</summary>
    public bool CanRestore => IsDone && !string.Equals(CurrentPath, Entry.FullPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>휴지통으로 보냈다(완료됐는데 위치가 그대로). 이동·격리한 파일은 디스크 공간을 그대로 쓴다.</summary>
    public bool IsDeleted => IsDone && !CanRestore;

    /// <summary>이동해서 다른 폴더에 남아 있다. 같은 그룹 삭제의 남는 사본 후보가 된다.</summary>
    public bool IsMoved { get; private set; }

    /// <summary>"삭제"로 보관함에 옮겼다. 되돌릴 수 있지만 남는 사본 후보는 아니다.</summary>
    public bool IsStaged { get; private set; }

    // Injected by ResultsViewModel; updated whenever the paths change
    public string QuarantinePath { get; set; } = string.Empty;
    public string MoveToPath     { get; set; } = string.Empty;

    public FileEntry Entry { get; }

    /// <summary>기준 폴더의 파일. 작업 버튼을 보이지 않고, 계획에도 넣지 않는다.</summary>
    public bool IsReference => Entry.Class == PathClass.Reference;
    /// <summary>프로그램이 쓰는 파일로 보임. 자동 선택·중복 삭제·일괄 설정이 건너뛴다. 줄에서 직접 고르면 처리한다.</summary>
    public bool IsProgramFile => Entry.IsProgramFile;
    public bool CanAct      => !IsDone && !IsReference;

    public string FileName      => Entry.FileName;
    public string FullPath      => CurrentPath;
    /// <summary>가운데를 줄인 경로: 드라이브·첫 폴더와 파일 이름만 남긴다. 전체 경로는 툴팁·복사로 준다.</summary>
    public string ShortPath     => ShortenPath(CurrentPath);
    public string SizeFormatted => FormatBytes(Entry.SizeBytes);
    public string LastModified  => Entry.LastModified.ToString("yyyy-MM-dd HH:mm");
    public string CreatedAt     => Entry.CreatedAt.ToString("yyyy-MM-dd HH:mm");

    /// <summary>파일 줄 이름 아래에 보일 문구(실패·건너뜀·중단). 처리된 파일의 결과는 오른쪽 칸에 보인다.</summary>
    public bool HasInlineMessage => !IsDone && Outcome is not ActionOutcome.None && StatusMessage.Length > 0;
    public bool IsFailure => Outcome == ActionOutcome.Failed;

    public bool IsKeep         => SelectedAction == FileAction.Keep;
    public bool IsMoveToFolder => SelectedAction == FileAction.MoveToFolder;
    public bool IsQuarantine   => SelectedAction == FileAction.Quarantine;
    public bool IsDelete       => SelectedAction == FileAction.Delete;

    /// <param name="runSingle">이 파일 하나에 대한 작업을 그룹의 실행 경로로 보낸다(삭제 확인 포함).</param>
    /// <param name="restore">옮긴 파일을 원래 위치로 되돌린다.</param>
    public FileEntryViewModel(FileEntry entry, Func<FileEntryViewModel, FileAction, Task> runSingle, Func<FileEntryViewModel, Task> restore)
    {
        Entry = entry;
        _currentPath = entry.FullPath;
        _runSingle = runSingle;
        _restore = restore;
    }

    /// <summary>계획에 넣을 지금 상태의 파일 정보.</summary>
    public FileEntry Current => Entry with { FullPath = CurrentPath };

    partial void OnSelectedActionChanged(FileAction value)
    {
        OnPropertyChanged(nameof(IsKeep));
        OnPropertyChanged(nameof(IsMoveToFolder));
        OnPropertyChanged(nameof(IsQuarantine));
        OnPropertyChanged(nameof(IsDelete));
    }

    // ── Individual immediate-apply action commands ─────────────────────────
    /// <summary>"유지"는 선택만 바꾼다. 실행 완료로 잠그지 않으므로 나중에 다른 동작을 고를 수 있다.</summary>
    [RelayCommand]
    private void SetActionKeep()
    {
        if (IsDone || IsProcessing) return;
        SelectedAction = FileAction.Keep;
        Outcome = ActionOutcome.None;
        StatusMessage = "유지";
    }

    [RelayCommand]
    private Task SetActionMove() => _runSingle(this, FileAction.MoveToFolder);

    [RelayCommand]
    private Task SetActionQuarantine() => _runSingle(this, FileAction.Quarantine);

    [RelayCommand]
    private Task SetActionDelete() => _runSingle(this, FileAction.Delete);

    [RelayCommand]
    private Task Restore() => CanRestore && !IsProcessing ? _restore(this) : Task.CompletedTask;

    /// <summary>되돌리기 결과를 표시한다. 성공하면 처리 전 상태(원래 위치, "유지")로 돌아간다.</summary>
    public void ShowRestored(ActionResult result)
    {
        Outcome = result.Outcome;
        StatusMessage = result.Message;
        if (result.Outcome != ActionOutcome.Succeeded)
            return;

        CurrentPath = Entry.FullPath;
        IsMoved = false;
        IsStaged = false;
        IsDone = false;
        SelectedAction = FileAction.Keep;
    }

    /// <summary>실행 결과를 표시한다. 성공만 완료로 잠근다.</summary>
    public void ShowResult(ActionResult result)
    {
        Outcome = result.Outcome;
        StatusMessage = result.Message;
        if (result.Outcome != ActionOutcome.Succeeded)
            return;

        IsDone = true;
        if (result.NewPath is { } path)
        {
            CurrentPath = path;
            IsMoved = SelectedAction == FileAction.MoveToFolder;
            IsStaged = SelectedAction == FileAction.Delete;
        }
    }

    // ── Preview helpers ────────────────────────────────────────────────────
    private static readonly HashSet<string> ImageExtensions =
        [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff", ".tif", ".webp", ".ico"];

    public static bool IsImageFile(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>C:\Users\gs\Downloads\a.mp4 → C:\Users\…\a.mp4. 경로가 짧으면(폴더 둘 이하) 그대로 둔다.</summary>
    public static string ShortenPath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return path;
        var root = Path.GetPathRoot(path) ?? string.Empty;
        var rest = path[root.Length..].Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parts = rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 3)
            return path;
        var sep = Path.DirectorySeparatorChar;
        if (root.Length > 0 && root[^1] != sep && root[^1] != Path.AltDirectorySeparatorChar)
            root += sep;
        return $"{root}{parts[0]}{sep}…{sep}{parts[^1]}";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
