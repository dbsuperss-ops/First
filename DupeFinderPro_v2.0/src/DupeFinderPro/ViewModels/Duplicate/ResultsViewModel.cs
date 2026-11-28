using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using System.Collections.ObjectModel;

namespace DupeFinderPro.ViewModels.Duplicate;

public sealed partial class ResultsViewModel : ViewModelBase
{
    private readonly ScanJobService _scanJobService;
    private readonly CleanupOrchestrator _cleanup;

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _applyCts;
    private ScanJob? _currentJob;

    // ── Scan progress ─────────────────────────────────────────────────────
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _phaseLabel    = string.Empty;
    [ObservableProperty] private string _currentFile   = string.Empty;
    [ObservableProperty] private int    _progressValue;
    [ObservableProperty] private int    _progressMax   = 100;
    [ObservableProperty] private bool   _isIndeterminate;

    // ── Result summary ────────────────────────────────────────────────────
    [ObservableProperty] private int    _totalGroups;
    [ObservableProperty] private int    _totalFiles;
    [ObservableProperty] private string _totalWasted   = string.Empty;
    [ObservableProperty] private string _freedSpace    = string.Empty;
    [ObservableProperty] private bool   _hasFreedSpace;
    [ObservableProperty] private string _stagedSpace   = string.Empty;
    [ObservableProperty] private bool   _hasStagedSpace;
    [ObservableProperty] private string _scanDuration  = string.Empty;
    [ObservableProperty] private string _scanName      = string.Empty;
    [ObservableProperty] private string _errorMessage  = string.Empty;
    [ObservableProperty] private bool   _hasScanError;
    [ObservableProperty] private bool   _hasSkippedFiles;
    [ObservableProperty] private string _skippedSummary = string.Empty;
    [ObservableProperty] private string _skippedPaths   = string.Empty;
    [ObservableProperty] private bool   _hasMergedAliases;
    [ObservableProperty] private string _mergedAliasSummary = string.Empty;
    [ObservableProperty] private bool   _hasExcludedByRule;
    [ObservableProperty] private string _excludedByRuleSummary = string.Empty;

    /// <summary>
    /// 계획 요약(그룹·파일·용량·폴더별 줄·경고)을 받아 사용자의 동의를 묻는다. View가 설정하며, 없으면 일괄·파일별 모두 실행하지 않는다.
    /// </summary>
    public Func<PlanSummary, Task<bool>>? ConfirmPlanAsync { get; set; }

    /// <summary>한 번에 실행할 수 있는 작업 수. 넘으면 실행하지 않고 나눠서 하라고 알린다.</summary>
    public int MaxActionsPerRun { get; set; } = PlanSummary.DefaultMaxActionsPerRun;

    /// <summary>확인 창이 떠 있는 동안의 계획. 확인 창의 "계획 저장"이 이것을 파일로 남긴다.</summary>
    private IReadOnlyList<GroupPlan> _pendingPlans = [];

    /// <summary>확인 창에서 고른 파일에 지금 동의를 기다리는 계획을 저장한다.</summary>
    public void ExportPendingPlan(string path) => PlanExport.Write(path, _pendingPlans);

    // ── Cleanup options ────────────────────────────────────────────────────
    [ObservableProperty] private string _quarantinePath = QuarantineFolder.DefaultPath;
    [ObservableProperty] private string _moveToPath = string.Empty;
    /// <summary>"삭제"를 휴지통으로 보낸다. 기본(false)은 보관함으로 옮긴다.</summary>
    [ObservableProperty] private bool   _useRecycleBin;
    [ObservableProperty] private bool   _isApplying;
    /// <summary>동의한 뒤 실제로 처리하는 중. 확인 창을 기다리는 동안에는 false라 "처리 중단"을 보이지 않는다.</summary>
    [ObservableProperty] private bool   _isExecuting;

    public string QuarantineFolderName => FolderDisplayName(QuarantinePath);
    public string MoveToFolderName     => FolderDisplayName(MoveToPath);

    // ── Preview ───────────────────────────────────────────────────────────
    [ObservableProperty] private FileEntryViewModel? _selectedFile;
    [ObservableProperty] private Bitmap?             _previewBitmap;
    [ObservableProperty] private bool                _isImagePreview;
    [ObservableProperty] private bool                _hasSelectedFile;

    // ── Sort / Filter ─────────────────────────────────────────────────────
    [ObservableProperty] private string _selectedSortMode   = "낭비 공간";
    [ObservableProperty] private string _filterExtension    = string.Empty;
    [ObservableProperty] private double _filterMinSizeMb;

    public static IReadOnlyList<string> SortModeLabels { get; } =
        ["낭비 공간", "파일 수", "파일명", "파일 크기"];

    // ── Groups ────────────────────────────────────────────────────────────
    private readonly List<DuplicateGroupViewModel> _allGroups = [];
    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    public ResultsViewModel(ScanJobService scanJobService, CleanupOrchestrator cleanup)
    {
        _scanJobService = scanJobService;
        _cleanup = cleanup;
    }

    public void StartScan(ScanJob job)
    {
        _currentJob = job;
        ScanName = job.Name;
        IsScanning = true;
        HasResults = false;
        IsEmpty = false;
        HasScanError = false;
        ErrorMessage = string.Empty;
        HasSkippedFiles = false;
        HasMergedAliases = false;
        HasExcludedByRule = false;
        Groups.Clear();
        PhaseLabel = "준비 중…";
        CurrentFile = string.Empty;
        ProgressValue = 0;
        IsIndeterminate = true;
        SelectedFile = null;
        PreviewBitmap = null;
        HasSelectedFile = false;

        _cts = new CancellationTokenSource();
        _ = RunScanAsync(job, _cts.Token);
    }

    private async Task RunScanAsync(ScanJob job, CancellationToken ct)
    {
        var progress = new Progress<ScanProgress>(OnProgress);
        await _scanJobService.RunJobAsync(job, progress, ct);

        IsScanning = false;
        IsIndeterminate = false;

        if (job.Status == ScanJobStatus.Completed && job.Result is { } result)
            LoadResults(result);
        else if (job.Status == ScanJobStatus.Failed)
        {
            HasScanError = true;
            ErrorMessage = job.ErrorMessage ?? "알 수 없는 오류";
        }
    }

    private void OnProgress(ScanProgress p)
    {
        PhaseLabel = p.Phase switch
        {
            ScanPhase.Collecting     => "파일 수집 중…",
            ScanPhase.PartialHashing => $"빠른 해시 중… ({p.ProcessedCount}/{p.TotalCount})",
            ScanPhase.FullHashing    => $"전체 해시 중… ({p.ProcessedCount}/{p.TotalCount})",
            ScanPhase.Completed      => "완료",
            _                        => string.Empty
        };

        CurrentFile = p.CurrentFile;

        if (p.TotalCount > 0)
        {
            IsIndeterminate = false;
            ProgressMax = p.TotalCount;
            ProgressValue = p.ProcessedCount;
        }
        else
        {
            IsIndeterminate = true;
        }
    }

    private void LoadResults(ScanResult result)
    {
        TotalGroups  = result.DuplicateGroups.Count; // 아래 RefreshSummary가 처리 상태를 반영해 다시 센다
        TotalFiles   = result.FilesScanned;
        TotalWasted  = FormatBytes(result.TotalWastedBytes);
        ScanDuration = $"{result.ElapsedTime.TotalSeconds:F1}s";

        var skippedPaths = result.SkippedFiles.Select(f => f.FullPath)
            .Concat(result.UnreadablePaths ?? [])
            .ToList();
        HasSkippedFiles = skippedPaths.Count > 0;
        SkippedSummary  = $"검사하지 못한 파일 {skippedPaths.Count}개 (읽을 수 없거나 클라우드에만 있음). 중복 여부를 알 수 없습니다. " +
                          "접근 권한이 없는 폴더 안의 파일은 이 목록에도 나오지 않습니다.";
        SkippedPaths    = string.Join(Environment.NewLine, skippedPaths);

        var aliases = result.MergedAliases ?? [];
        HasMergedAliases   = aliases.Count > 0;
        MergedAliasSummary = $"같은 실제 파일을 가리키는 경로 {aliases.Count}개(정션·매핑 드라이브·하드 링크 등)는 한 번만 셌습니다.";

        var byRule = result.ExcludedByRule ?? new Dictionary<string, int>();
        HasExcludedByRule     = byRule.Count > 0;
        ExcludedByRuleSummary = $"그 위치에 있어야 하는 파일이라 검사하지 않은 파일 {byRule.Values.Sum():N0}개: " +
                                string.Join(", ", byRule.OrderByDescending(r => r.Value).Select(r => $"{r.Key} {r.Value:N0}개"));

        _allGroups.Clear();
        Groups.Clear();
        var index = 1;
        foreach (var g in result.DuplicateGroups.OrderByDescending(g => g.WastedBytes))
        {
            var groupVm = new DuplicateGroupViewModel(g, _cleanup, ConfirmPlansAsync, () => Mode) { GroupNumber = index++ };
            groupVm.Processed += () => UpdateSummary(groupVm);
            SyncPathsToGroup(groupVm);
            _allGroups.Add(groupVm);
        }

        ApplySortFilter();
        HasResults = TotalGroups > 0;
        IsEmpty    = TotalGroups == 0;
        RefreshSummary();
    }

    /// <summary>
    /// 처리 결과로 요약을 다시 센다. 휴지통으로 보낸 파일만 확보한 공간으로 치고,
    /// 이동·격리한 파일은 디스크 공간을 그대로 쓰므로 남은 사본으로 센다.
    /// </summary>
    private void RefreshSummary()
    {
        _contribution.Clear();
        _summary = default;
        foreach (var g in _allGroups)
            UpdateSummary(g);
    }

    private readonly Dictionary<DuplicateGroupViewModel, SummaryPart> _contribution = [];
    private SummaryPart _summary;

    /// <summary>그룹 하나가 바뀌었을 때 그 그룹의 이전 기여분을 빼고 새 기여분을 더한다. 전체 그룹을 다시 세지 않는다.</summary>
    private void UpdateSummary(DuplicateGroupViewModel g)
    {
        var now = new SummaryPart(
            g.RemainingCount > 1 ? 1 : 0,
            g.Group.SizeBytes * Math.Max(0, g.RemainingCount - 1),
            g.Group.SizeBytes * g.DeletedCount,
            g.Group.SizeBytes * g.StagedCount);
        _summary = _summary - _contribution.GetValueOrDefault(g) + now;
        _contribution[g] = now;

        TotalGroups = _summary.Groups;
        TotalWasted = FormatBytes(_summary.Wasted);
        FreedSpace = FormatBytes(_summary.Freed);
        HasFreedSpace = _summary.Freed > 0;
        StagedSpace = FormatBytes(_summary.Staged);
        HasStagedSpace = _summary.Staged > 0;
    }

    private readonly record struct SummaryPart(int Groups, long Wasted, long Freed, long Staged)
    {
        public static SummaryPart operator +(SummaryPart a, SummaryPart b) => new(a.Groups + b.Groups, a.Wasted + b.Wasted, a.Freed + b.Freed, a.Staged + b.Staged);
        public static SummaryPart operator -(SummaryPart a, SummaryPart b) => new(a.Groups - b.Groups, a.Wasted - b.Wasted, a.Freed - b.Freed, a.Staged - b.Staged);
    }

    private CleanupMode Mode => UseRecycleBin ? CleanupMode.RecycleBin : CleanupMode.Staging;

    private async Task<bool> ConfirmPlansAsync(IReadOnlyList<GroupPlan> plans)
    {
        if (ConfirmPlanAsync is null)
            return false;
        _pendingPlans = plans;
        try
        {
            return await ConfirmPlanAsync(PlanSummary.From(plans, Mode));
        }
        finally
        {
            _pendingPlans = [];
        }
    }

    private void SyncPathsToGroup(DuplicateGroupViewModel group)
    {
        foreach (var f in group.Files)
        {
            f.QuarantinePath = QuarantinePath;
            f.MoveToPath     = MoveToPath;
        }
    }

    partial void OnQuarantinePathChanged(string value)
    {
        OnPropertyChanged(nameof(QuarantineFolderName));
        foreach (var g in Groups)
            foreach (var f in g.Files)
                f.QuarantinePath = value;
    }

    partial void OnMoveToPathChanged(string value)
    {
        OnPropertyChanged(nameof(MoveToFolderName));
        foreach (var g in Groups)
            foreach (var f in g.Files)
                f.MoveToPath = value;
    }

    partial void OnSelectedSortModeChanged(string value)  => ApplySortFilter();
    partial void OnFilterExtensionChanged(string value)   => ApplySortFilter();
    partial void OnFilterMinSizeMbChanged(double value)   => ApplySortFilter();

    private void ApplySortFilter()
    {
        var filtered = _allGroups.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(FilterExtension))
        {
            var ext = FilterExtension.Trim().TrimStart('.');
            filtered = filtered.Where(g => g.Group.Files.Any(f =>
                Path.GetExtension(f.FileName).TrimStart('.')
                    .Equals(ext, StringComparison.OrdinalIgnoreCase)));
        }

        if (FilterMinSizeMb > 0)
        {
            var minBytes = (long)(FilterMinSizeMb * 1_048_576);
            filtered = filtered.Where(g => g.Group.WastedBytes >= minBytes);
        }

        var sorted = SelectedSortMode switch
        {
            "파일 수"  => filtered.OrderByDescending(g => g.Group.Files.Count),
            "파일명"   => filtered.OrderBy(g => g.Group.Files.FirstOrDefault()?.FileName ?? string.Empty),
            "파일 크기" => filtered.OrderByDescending(g => g.Group.SizeBytes),
            _          => filtered.OrderByDescending(g => g.Group.WastedBytes)
        };

        Groups.Clear();
        foreach (var g in sorted)
            Groups.Add(g);
    }

    // ── Preview ───────────────────────────────────────────────────────────
    [RelayCommand]
    private async Task SelectFile(FileEntryViewModel file)
    {
        SelectedFile = file;
        HasSelectedFile = true;
        PreviewBitmap = null;
        IsImagePreview = false;

        if (FileEntryViewModel.IsImageFile(file.FullPath) && File.Exists(file.FullPath))
        {
            IsImagePreview = true;
            try
            {
                PreviewBitmap = await Task.Run(() =>
                {
                    using var stream = File.OpenRead(file.FullPath);
                    return new Bitmap(stream);
                });
            }
            catch
            {
                IsImagePreview = false;
            }
        }
    }

    // ── Commands ──────────────────────────────────────────────────────────
    [RelayCommand]
    private void CancelScan() => _cts?.Cancel();

    /// <summary>모든 파일의 체크박스를 선택합니다.</summary>
    [RelayCommand]
    private void CheckAll()
    {
        foreach (var g in Groups)
            g.IsGroupChecked = true;
    }

    /// <summary>각 그룹에서 추천 파일만 남기고 나머지를 지우는 계획을 만들어, 확인을 받은 뒤 실행합니다.</summary>
    [RelayCommand]
    private Task DeleteDuplicatesAsync() =>
        ConfirmAndRunAsync(g => g.PlanDuplicates(QuarantinePath, MoveToPath), showPlan: true);

    /// <summary>체크된 파일(Keep 제외)을 삭제로 설정합니다.</summary>
    [RelayCommand]
    private void SetAllDelete()
    {
        foreach (var g in Groups)
            foreach (var f in g.Files)
                if (!f.IsDone && f.IsChecked && f.SelectedAction != FileAction.Keep)
                    f.SelectedAction = FileAction.Delete;
    }

    /// <summary>체크된 파일(Keep 제외)을 격리로 설정합니다.</summary>
    [RelayCommand]
    private void SetAllQuarantine()
    {
        foreach (var g in Groups)
            foreach (var f in g.Files)
                if (!f.IsDone && f.IsChecked && f.SelectedAction != FileAction.Keep)
                    f.SelectedAction = FileAction.Quarantine;
    }

    /// <summary>체크된 파일(Keep 제외)을 이동으로 설정합니다.</summary>
    [RelayCommand]
    private void SetAllMove()
    {
        foreach (var g in Groups)
            foreach (var f in g.Files)
                if (!f.IsDone && f.IsChecked && f.SelectedAction != FileAction.Keep)
                    f.SelectedAction = FileAction.MoveToFolder;
    }

    [RelayCommand]
    private Task ApplyAllAsync() =>
        ConfirmAndRunAsync(g => g.PlanChecked(QuarantinePath, MoveToPath), showPlan: false);

    /// <summary>진행 중인 일괄 처리를 멈춘다. 이미 끝난 파일은 그대로이고, 남은 파일은 "취소됨"이 된다.</summary>
    [RelayCommand]
    private void CancelApply() => _applyCts?.Cancel();

    /// <summary>
    /// 동의하기 전에 그룹마다 실행 계획을 확정하고, 동의한 뒤에는 그 계획만 실행합니다.
    /// 확인 창이 떠 있는 동안 선택값이나 파일이 바뀌어도 실행 대상은 바뀌지 않습니다.
    /// </summary>
    private async Task ConfirmAndRunAsync(Func<DuplicateGroupViewModel, GroupPlan?> planFor, bool showPlan)
    {
        if (IsApplying) return;
        IsApplying = true;
        try
        {
            // 계획을 만들 때도 파일이 있는지 확인하므로, 그룹이 많으면 나눠서 만들어 창이 멈추지 않게 한다.
            var planned = new List<(DuplicateGroupViewModel Group, GroupPlan Plan)>();
            foreach (var g in Groups.ToList())
            {
                if (planFor(g) is { } plan)
                    planned.Add((g, plan));
                if (planned.Count > 0 && planned.Count % 200 == 0)
                    await Task.Yield();
            }

            if (planned.Count == 0)
                return;
            var actionCount = planned.Sum(x => x.Plan.Actions.Count);
            if (actionCount > MaxActionsPerRun)
            {
                HasScanError = true;
                ErrorMessage = $"한 번에 {MaxActionsPerRun:N0}개까지만 처리합니다(이번 계획 {actionCount:N0}개). " +
                               "확장자·크기 필터로 그룹을 나누거나 일부만 체크해서 나눠 실행하세요.";
                return;
            }
            var withMode = planned.Select(x => x.Plan with { Mode = Mode }).ToList();
            if (withMode.Any(p => p.Actions.Any(a => a.Action == FileAction.Delete)) && !await ConfirmPlansAsync(withMode))
                return;

            // 동의한 계획을 실행 전에 저장한다. 저장하지 못하면 실행하지 않는다.
            IReadOnlyList<GroupPlan> stamped;
            try
            {
                stamped = _cleanup.BeginBatch(withMode);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                HasScanError = true;
                ErrorMessage = $"작업 계획을 저장하지 못해 실행하지 않았습니다: {ex.Message}";
                return;
            }
            var plans = planned.Select((x, i) => (x.Group, Plan: stamped[i])).ToList();

            // 화면 갱신은 화면 스레드에서 조금씩 나눠 한다. 한 번에 수천 그룹을 바꾸면 창이 멈춘다.
            var sinceYield = 0;
            foreach (var (group, plan) in plans)
            {
                if (showPlan)
                    group.ShowPlan(plan);
                group.MarkProcessing(plan);
                if (++sinceYield % 200 == 0)
                    await Task.Yield();
            }

            using var cts = new CancellationTokenSource();
            _applyCts = cts;
            IsExecuting = true;
            // 파일 분류·폴더 감시가 돌고 있으면 끝날 때까지 기다린다. 그동안 감시는 대기열처럼 기다린다.
            using var turn = await _cleanup.Gate.EnterAsync();
            await RunInBackgroundAsync(plans, cts.Token);
        }
        finally
        {
            _applyCts = null;
            IsExecuting = false;
            IsApplying = false;
        }
    }

    /// <summary>
    /// 그룹 실행(파일 열기·내용 확인·옮기기·기록)은 화면 밖 스레드에서 하고, 결과는 0.2초마다 모아 화면에 반영한다.
    /// 2026-11-28 측정: 화면 스레드에서 실행하면 2,000그룹 처리 시간의 93%를 화면 스레드가 묶여 창이 멈췄다.
    /// 서로 다른 그룹은 파일이 겹치지 않으므로 몇 개씩 함께 실행한다(같은 그룹은 그룹 안에서 하나씩).
    /// </summary>
    private async Task RunInBackgroundAsync(List<(DuplicateGroupViewModel Group, GroupPlan Plan)> plans, CancellationToken ct)
    {
        var done = new System.Collections.Concurrent.ConcurrentQueue<(DuplicateGroupViewModel Group, GroupPlan Plan, IReadOnlyList<ActionResult> Results)>();
        var work = Task.Run(() => Parallel.ForEachAsync(plans, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            async (x, _) => done.Enqueue((x.Group, x.Plan, await x.Group.RunPlanAsync(x.Plan, ct)))));

        while (!work.IsCompleted)
        {
            await Task.WhenAny(work, Task.Delay(200));
            await DrainAsync(done);
        }
        try
        {
            await work;
        }
        finally
        {
            await DrainAsync(done);
        }
    }

    private async Task DrainAsync(System.Collections.Concurrent.ConcurrentQueue<(DuplicateGroupViewModel Group, GroupPlan Plan, IReadOnlyList<ActionResult> Results)> done)
    {
        var applied = 0;
        while (done.TryDequeue(out var item))
        {
            item.Group.ApplyResults(item.Plan, item.Results);
            UpdateSummary(item.Group);
            if (++applied % 200 == 0)
                await Task.Yield();
        }
    }

    public void LoadJob(ScanJob job)
    {
        _currentJob = job;
        ScanName = job.Name;
        IsScanning = false;
        HasScanError = false;
        ErrorMessage = string.Empty;
        HasSkippedFiles = false;
        HasMergedAliases = false;
        HasExcludedByRule = false;
        Groups.Clear();
        SelectedFile = null;
        PreviewBitmap = null;
        HasSelectedFile = false;

        if (job.Result is { } result)
            LoadResults(result);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }

    private static string FolderDisplayName(string path)
    {
        if (string.IsNullOrEmpty(path)) return "미설정";
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }
}
