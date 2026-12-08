using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Detection;
using System.Collections.ObjectModel;

namespace DupeFinderPro.ViewModels.Duplicate;

public sealed partial class DuplicateGroupViewModel : ObservableObject
{
    [ObservableProperty] private bool _isExpanded = true;

    public int    GroupNumber { get; set; }
    public string GroupLabel  => $"#{GroupNumber}";

    public string Hash        => Group.Hash[..Math.Min(8, Group.Hash.Length)] + "…";
    public string FileCount   => $"파일 {Group.Files.Count}개";
    public string WastedBytes => FormatBytes(Group.WastedBytes);
    public string ExpandIcon  => IsExpanded ? "▲" : "▼";
    public string TotalSize   => FormatBytes(Group.SizeBytes * Group.Files.Count);
    public DuplicateGroup Group { get; }

    public ObservableCollection<FileEntryViewModel> Files { get; }

    // True when ALL files in the group are checked; setting it checks/unchecks all
    public bool IsGroupChecked
    {
        get => Files.Count > 0 && Files.All(f => f.IsChecked);
        set
        {
            foreach (var f in Files)
                f.IsChecked = value;
            OnPropertyChanged(nameof(IsGroupChecked));
        }
    }

    private readonly CleanupOrchestrator _cleanup;
    private readonly Func<IReadOnlyList<GroupPlan>, Task<bool>> _confirmDelete;
    private readonly Func<CleanupMode> _mode;
    // 같은 그룹의 계획은 한 번에 하나씩 실행한다. 겹치면 서로를 남는 사본으로 셀 수 있다.
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <param name="confirmDelete">계획을 받아 사용자의 동의를 묻는다(요약 확인 창). 파일별 삭제도 이것을 거친다.</param>
    /// <param name="mode">파일별 "삭제"를 보관함으로 옮길지 휴지통으로 보낼지(결과 화면의 선택).</param>
    public DuplicateGroupViewModel(DuplicateGroup group, CleanupOrchestrator cleanup, Func<IReadOnlyList<GroupPlan>, Task<bool>> confirmDelete, Func<CleanupMode> mode)
    {
        Group = group;
        _cleanup = cleanup;
        _confirmDelete = confirmDelete;
        _mode = mode;
        // 처음 선택값은 모두 "유지"다. 삭제는 사용자가 고르거나 "자동 선택"·"중복 삭제"를 눌렀을 때만 정해진다.
        Files = new ObservableCollection<FileEntryViewModel>(
            group.Files.Select(f => new FileEntryViewModel(f, RunSingleAsync, RestoreAsync)));

        // Bubble file-level checkbox changes up to group checkbox
        foreach (var vm in Files)
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileEntryViewModel.IsChecked))
                    OnPropertyChanged(nameof(IsGroupChecked));
            };
    }

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandIcon));

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>남길 사본이 임시 폴더(scratch·tmp·Downloads 등)에 있으면 그 이유. 이런 그룹은 "중복 삭제"에서 뺀다.</summary>
    public string? KeeperWarning => Group.SuggestedKeep?.Class == PathClass.Disposable
        ? "남길 사본이 임시 폴더에 있어 \"중복 삭제\"에서 뺐습니다. 남길 파일을 직접 고르세요."
        : null;
    public bool HasKeeperWarning => KeeperWarning is not null;

    private FileEntryViewModel? FindKeeper()
    {
        // 이미 삭제·이동한 파일은 남길 후보가 아니다. 후보로 삼으면 남은 사본이 모두 삭제된다.
        var present = Files.Where(f => File.Exists(f.FullPath)).ToList();
        if (present.FirstOrDefault(f => f.FullPath == Group.SuggestedKeep?.FullPath) is { } suggested)
            return suggested;
        var first = KeeperRanker.Order(present.Select(f => f.Current)).FirstOrDefault();
        return present.FirstOrDefault(f => first is not null && SamePath(first, f));
    }

    /// <summary>일괄 설정 결과: 바뀐 파일, 이미 그 선택이던 파일, 남길 파일로 지킨 수(0 또는 1), 건너뛴 프로그램 파일.</summary>
    public readonly record struct BulkResult(int Changed, int Already, int Spared, int Program);

    /// <summary>
    /// 체크한 파일의 선택값을 <paramref name="action"/>으로 바꾼다. "유지"인 파일도 바뀐다(전에는 건너뛰어서
    /// 스캔 직후에는 아무것도 바뀌지 않았다). 기준 폴더·프로그램 파일은 건드리지 않는다.
    /// 이 그룹에 남길 파일이 하나도 없게 되면 추천 파일(없으면 순위가 가장 높은 파일) 하나를 유지로 둔다.
    /// 바로 처리하지 않는다. 실제 처리는 [전체 적용]의 확인을 거친다.
    /// </summary>
    public BulkResult SetChecked(FileAction action)
    {
        var program = Files.Count(f => f.IsChecked && !f.IsDone && !f.IsReference && f.IsProgramFile);
        var targets = Files.Where(f => f.IsChecked && !f.IsDone && !f.IsProcessing && !f.IsReference && !f.IsProgramFile).ToList();
        if (targets.Count == 0)
            return new BulkResult(0, 0, 0, program);

        // 바꾸지 않는 파일 중에 남을 파일(유지·기준 폴더·프로그램 파일)이 있으면 그 파일이 남는 사본이다.
        var staying = Files.Any(f => !targets.Contains(f) && (!f.IsDone || f.IsMoved) && !f.IsProcessing
                                     && (f.IsReference || f.IsProgramFile || f.IsKeep));
        var spared = 0;
        if (!staying && action != FileAction.Keep)
        {
            var keeper = FindKeeper();
            var spare = keeper is not null && targets.Contains(keeper) ? keeper : targets[0];
            spare.SelectedAction = FileAction.Keep;
            targets.Remove(spare);
            spared = 1;
        }

        int changed = 0, already = 0;
        foreach (var f in targets)
        {
            if (f.SelectedAction == action) { already++; continue; }
            f.SelectedAction = action;
            changed++;
        }
        return new BulkResult(changed, already, spared, program);
    }

    // ── 계획 ─────────────────────────────────────────────────────────────
    /// <summary>"전체 적용": 체크된, 아직 처리하지 않은 파일의 선택값. 실행할 작업이 없으면 null.</summary>
    public GroupPlan? PlanChecked(string quarantinePath, string moveToPath) =>
        Plan(Files.Where(f => f.IsChecked && !f.IsDone && !f.IsKeep && !f.IsProcessing && !f.IsReference)
                  .Select(f => (f, f.SelectedAction)), quarantinePath, moveToPath);

    /// <summary>"중복 삭제": 선택값을 바꾸지 않고, 추천 파일만 남기고 나머지를 지우는 계획.</summary>
    public GroupPlan? PlanDuplicates(string quarantinePath, string moveToPath)
    {
        var keeper = FindKeeper();
        return keeper is null || keeper.Entry.Class == PathClass.Disposable
            ? null
            : Plan(Files.Where(f => f != keeper && !f.IsDone && !f.IsProcessing && !f.IsReference && !f.IsProgramFile)
                        .Select(f => (f, FileAction.Delete)), quarantinePath, moveToPath);
    }

    /// <summary>동의한 계획을 화면의 선택값에 반영한다.</summary>
    public void ShowPlan(GroupPlan plan)
    {
        foreach (var file in Files.Where(f => !f.IsDone))
        {
            var planned = plan.Actions.FirstOrDefault(a => SamePath(a.File, file));
            file.SelectedAction = planned?.Action ?? FileAction.Keep;
            if (planned is not null)
                file.IsChecked = true;
        }
    }

    private GroupPlan? Plan(IEnumerable<(FileEntryViewModel File, FileAction Action)> actions, string quarantinePath, string moveToPath)
    {
        var planned = actions.Select(x => new PlannedAction(x.File.Current, x.Action, moveToPath)).ToList();
        if (planned.Count == 0)
            return null;

        // 지운 파일·격리한 파일은 후보가 아니다. 이동한 파일은 옮긴 위치에서 후보가 된다.
        // 남길 파일을 맨 앞에 두어, 실행할 때 잠그는 남는 사본이 화면의 추천 파일과 같게 한다.
        var keeper = FindKeeper();
        var rest = KeeperRanker.Order(Files.Where(f => f != keeper && (!f.IsDone || f.IsMoved) && !f.IsProcessing).Select(f => f.Current));
        var candidates = (keeper is { IsProcessing: false } k ? new[] { k.Current } : []).Concat(rest).ToList();
        return new GroupPlan(Group.Hash, candidates, planned, quarantinePath);
    }

    // ── 실행 ─────────────────────────────────────────────────────────────
    /// <summary>이 그룹의 파일이 처리되거나 되돌려진 뒤. 요약 통계를 다시 계산할 때 쓴다.</summary>
    public event Action? Processed;

    /// <summary>제자리 또는 옮긴 폴더에 남아 있는 파일 수. 휴지통·보관함으로 보낸 파일은 뺀다(이동·격리한 파일은 포함).</summary>
    public int RemainingCount => Files.Count(f => !f.IsDeleted && !f.IsStaged);

    public int DeletedCount => Files.Count(f => f.IsDeleted);

    /// <summary>보관함으로 옮긴 파일 수. 디스크 공간은 보관함을 비울 때 확보된다.</summary>
    public int StagedCount => Files.Count(f => f.IsStaged);

    /// <summary>파일별 버튼에서 쓴다. 표시 → 실행 → 결과 반영을 이어서 한다.</summary>
    public async Task ExecuteAsync(GroupPlan plan, CancellationToken ct)
    {
        MarkProcessing(plan);
        IReadOnlyList<ActionResult> results = [];
        try
        {
            results = await RunPlanAsync(plan, ct);
        }
        finally
        {
            ApplyResults(plan, results);
            Processed?.Invoke();
        }
    }

    /// <summary>계획의 파일을 "처리 중"으로 표시한다. 화면 스레드에서 부른다.</summary>
    public void MarkProcessing(GroupPlan plan)
    {
        foreach (var vm in Targets(plan).Select(t => t.Vm))
        {
            vm.IsProcessing = true;
            vm.StatusMessage = "처리 중…";
        }
    }

    /// <summary>
    /// 계획을 실행하고 결과를 돌려준다. 화면 상태를 건드리지 않으므로 화면 밖 스레드에서 불러도 된다.
    /// 같은 그룹의 계획은 하나씩 실행한다. 취소되면 아직 하지 않은 작업은 "취소됨"이다.
    /// </summary>
    public async Task<IReadOnlyList<ActionResult>> RunPlanAsync(GroupPlan plan, CancellationToken ct)
    {
        try
        {
            await _gate.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return plan.Actions.Select(a => new ActionResult(a.File, ActionOutcome.Cancelled, "취소됨")).ToList();
        }
        try
        {
            return await _cleanup.ExecuteAsync(plan, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>실행 결과를 파일 행에 반영한다. 화면 스레드에서 부른다.</summary>
    public void ApplyResults(GroupPlan plan, IReadOnlyList<ActionResult> results)
    {
        foreach (var (action, vm) in Targets(plan))
        {
            vm.ShowResult(results.FirstOrDefault(r => r.File == action.File)
                          ?? new ActionResult(action.File, ActionOutcome.Failed, "실패: 결과 없음"));
            vm.IsProcessing = false;
        }
    }

    private List<(PlannedAction Action, FileEntryViewModel Vm)> Targets(GroupPlan plan) =>
        plan.Actions.Select(a => (Action: a, Vm: Files.First(f => SamePath(a.File, f)))).ToList();

    /// <summary>파일별 버튼. 일괄 처리와 같은 실행 경로를 지나며, 삭제는 확인을 받는다.</summary>
    private async Task RunSingleAsync(FileEntryViewModel file, FileAction action)
    {
        if (file.IsDone || file.IsProcessing || file.IsReference)
            return;
        // 동의하지 않으면 선택값도 바꾸지 않는다. 계획은 선택값과 무관하게 이 파일·이 작업으로 만든다.
        var single = Plan([(file, action)], file.QuarantinePath, file.MoveToPath)! with { Mode = _mode() };
        if (action == FileAction.Delete && !await _confirmDelete([single]))
            return;

        file.SelectedAction = action;
        GroupPlan plan;
        try
        {
            plan = _cleanup.BeginBatch([single])[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            file.StatusMessage = $"작업 계획을 저장하지 못해 실행하지 않음: {ex.Message}";
            return;
        }
        using (await _cleanup.Gate.EnterAsync())
            await ExecuteAsync(plan, CancellationToken.None);
        if (action == FileAction.Delete && file.Outcome == ActionOutcome.Held)
            file.SelectedAction = FileAction.Keep;
    }

    /// <summary>이동·격리한 파일을 원래 위치로 되돌린다. 같은 그룹의 다른 작업과 겹치지 않게 실행한다.</summary>
    private async Task RestoreAsync(FileEntryViewModel file)
    {
        file.IsProcessing = true;
        file.StatusMessage = "되돌리는 중…";
        using var turn = await _cleanup.Gate.EnterAsync();
        await _gate.WaitAsync();
        try
        {
            file.ShowRestored(await _cleanup.RestoreAsync(file.Entry, file.CurrentPath, Group.Hash));
        }
        finally
        {
            _gate.Release();
            file.IsProcessing = false;
            Processed?.Invoke();
        }
    }

    private static bool SamePath(FileEntry entry, FileEntryViewModel file) =>
        string.Equals(entry.FullPath, file.CurrentPath, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void AutoSelect() => SelectKeeper(FindKeeper());

    /// <summary>keeper 하나만 유지하고 나머지를 삭제로 둔다. 기준 폴더·프로그램 파일은 언제나 유지. 바로 처리하지 않는다.</summary>
    private void SelectKeeper(FileEntryViewModel? keeper)
    {
        foreach (var file in Files.Where(f => !f.IsDone))
            file.SelectedAction = file == keeper || file.IsReference || file.IsProgramFile ? FileAction.Keep : FileAction.Delete;
    }

    // ── 폴더 쌍 ──────────────────────────────────────────────────────────
    /// <summary>
    /// 폴더 쌍에서 keep 쪽 사본을 유지하고 반대쪽 사본을 삭제로 둔다. 쌍 밖의 사본은 건드리지 않는다.
    /// keep 쪽에 남아 있는 사본이 없으면 아무것도 바꾸지 않는다(남는 사본이 없어지지 않게). 바뀐 파일 수를 돌려준다.
    /// </summary>
    public int KeepSide(FolderPair pair, char keep)
    {
        if (!Files.Any(f => !f.IsDone && !f.IsProcessing && pair.SideOf(f.FullPath) == keep))
            return 0;
        var changed = 0;
        foreach (var f in Files.Where(f => !f.IsDone && !f.IsProcessing && !f.IsReference && !f.IsProgramFile))
        {
            var side = pair.SideOf(f.FullPath);
            if (side == keep)
                f.SelectedAction = FileAction.Keep;
            else if (side is not null)
            {
                if (f.SelectedAction != FileAction.Delete)
                    changed++;
                f.SelectedAction = FileAction.Delete;
                f.IsChecked = true;
            }
        }
        return changed;
    }

    // ── LLM 추천 ─────────────────────────────────────────────────────────
    /// <summary>결과 화면이 넣는다. 추천을 받아 이 그룹에 ShowAdvice/ShowAdviceError를 부른다.</summary>
    public Func<DuplicateGroupViewModel, Task>? RequestAdvice { get; set; }

    [ObservableProperty] private bool _isAdvising;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdvice), nameof(HasAdviceLine))]
    private string _adviceKeep = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdviceLine))]
    private string _adviceText = string.Empty;
    public bool HasAdvice => AdviceKeep.Length > 0;
    public bool HasAdviceLine => AdviceText.Length > 0;
    private string? _advicePath;

    [RelayCommand]
    private Task AskAdvice() => RequestAdvice?.Invoke(this) ?? Task.CompletedTask;

    public void ShowAdvice(KeeperAdvice advice)
    {
        _advicePath = advice.KeepPath;
        AdviceKeep = advice.KeepPath;
        AdviceText = advice.Reason;
    }

    public void ShowAdviceError(string message)
    {
        _advicePath = null;
        AdviceKeep = string.Empty;
        AdviceText = message;
    }

    /// <summary>추천한 사본을 남기고 나머지를 삭제로 둔다. 그 사본이 이미 처리됐으면 바꾸지 않고 알린다.</summary>
    [RelayCommand]
    private void ApplyAdvice()
    {
        var keeper = Files.FirstOrDefault(f => !f.IsDone && string.Equals(f.FullPath, _advicePath, StringComparison.OrdinalIgnoreCase));
        if (keeper is null)
        {
            ShowAdviceError("추천한 사본이 이미 처리되어 적용하지 않았습니다.");
            return;
        }
        SelectKeeper(keeper);
    }

    [RelayCommand]
    private void KeepAll()
    {
        foreach (var file in Files.Where(f => !f.IsDone))
            file.SelectedAction = FileAction.Keep;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
