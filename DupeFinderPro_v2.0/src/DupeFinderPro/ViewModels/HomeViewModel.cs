using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.ViewModels.Duplicate;

namespace DupeFinderPro.ViewModels;

public sealed partial class HomeViewModel : ViewModelBase
{
    private readonly HomeStatsService _statsService;
    private readonly CleanupOrchestrator _cleanup;
    private readonly IStagingStore _staging;

    // ── Navigation events wired by MainWindowViewModel ───────────────────
    public event Action? NavigateToScenarios;
    public event Action? NavigateToOrganize;
    public event Action? NavigateToDuplicateScan;
    public event Action? NavigateToDuplicateResults;
    /// <summary>확인할 일 알림의 [정리 기록 열기]·[보관함 열기].</summary>
    public event Action? NavigateToOrganizeLog;
    public event Action? NavigateToStaging;

    // ── Organize stats ───────────────────────────────────────────────────
    [ObservableProperty] private int    _activeScenarioCount;
    [ObservableProperty] private int    _totalScenariosCount;
    [ObservableProperty] private string _totalFilesOrganized  = "0";
    [ObservableProperty] private string _totalBytesOrganized  = "0 B";
    [ObservableProperty] private string _lastOrganizeTime     = "없음";

    // ── Duplicate stats ──────────────────────────────────────────────────
    [ObservableProperty] private string _totalDuplicatesFound = "0";
    [ObservableProperty] private string _totalWastedBytes     = "0 B";
    [ObservableProperty] private int    _totalScansRun;
    [ObservableProperty] private string _lastScanTime         = "없음";

    // ── 끝나지 않은 정리 작업 ─────────────────────────────────────────────
    [ObservableProperty] private bool   _hasUnfinishedBatches;
    [ObservableProperty] private string _unfinishedBatchSummary = string.Empty;

    // ── 보관 기간이 지난 보관함 작업(자동으로 비우지 않고 알리기만) ─────────
    [ObservableProperty] private bool   _hasExpiredStaging;
    [ObservableProperty] private string _expiredStagingSummary = string.Empty;

    public HomeViewModel(HomeStatsService statsService, CleanupOrchestrator cleanup, IStagingStore staging)
    {
        _statsService = statsService;
        _cleanup = cleanup;
        _staging = staging;
        Refresh();
        ShowUnfinishedBatches();
        ShowExpiredStaging();
    }

    private void ShowExpiredStaging()
    {
        try
        {
            var expired = _staging.ListBatches().Where(b => DateTime.Now - b.Started > StagingViewModel.RetentionPeriod).ToList();
            HasExpiredStaging = expired.Count > 0;
            ExpiredStagingSummary = $"보관함에 30일이 지난 작업 {expired.Count}건(파일 {expired.Sum(b => b.Files):N0}개, " +
                                    $"{FormatBytes(expired.Sum(b => b.Bytes))})이 있습니다. 필요 없으면 보관함에서 비우세요.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            HasExpiredStaging = false;
        }
    }

    /// <summary>계획만 저장되고 결과가 덜 기록된 정리 작업을 알린다. 기록을 읽지 못해도 앱 시작은 막지 않는다.</summary>
    private void ShowUnfinishedBatches()
    {
        try
        {
            var batches = _cleanup.FindUnfinishedBatches();
            HasUnfinishedBatches = batches.Count > 0;
            UnfinishedBatchSummary = "끝나지 않은 정리 작업이 있습니다(실행 중 앱이 꺼졌을 수 있음). " +
                string.Join(" / ", batches.Select(b =>
                    $"{b.Started:yyyy-MM-dd HH:mm}: 계획 {b.Planned}개 중 기록 {b.Recorded}개, 기록 없는 파일 중 원래 자리에 있는 것 {b.StillPresent}개"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            HasUnfinishedBatches = true;
            UnfinishedBatchSummary = $"정리 작업 기록을 읽지 못했습니다: {ex.Message}";
        }
    }

    public void Refresh()
    {
        var s = _statsService.GetStats();

        ActiveScenarioCount  = s.ActiveScenarioCount;
        TotalScenariosCount  = s.TotalScenariosCount;
        TotalFilesOrganized  = s.TotalFilesOrganized.ToString("N0");
        TotalBytesOrganized  = FormatBytes(s.TotalBytesOrganized);
        LastOrganizeTime     = s.LastOrganizeTime;

        TotalDuplicatesFound = s.TotalDuplicatesFound.ToString("N0");
        TotalWastedBytes     = FormatBytes(s.TotalWastedBytes);
        TotalScansRun        = s.TotalScansRun;
        LastScanTime         = s.LastScanTime;

        // ── 홈 문장: 숫자 칸 대신 한 문장으로 말한다 ──
        var scanned  = s.TotalScansRun > 0;
        var organized = s.TotalFilesOrganized > 0;
        Headline = scanned
            ? $"중복 {TotalWastedBytes}를 찾았습니다"
            : "중복 파일을 찾아 비웁니다";
        SubLine = scanned
            ? $"마지막 스캔 {LastScanTime}. 다시 스캔하면 새로 생긴 중복까지 찾습니다."
            : "폴더를 고르면 같은 내용의 파일을 묶어 보여 줍니다. 지우기 전에 늘 확인을 받습니다.";
        HasScans = scanned;
        ScanLine = scanned
            ? $"{s.TotalScansRun}번 스캔해 중복 {TotalDuplicatesFound}묶음을 찾았습니다."
            : "아직 스캔한 적이 없습니다.";
        OrganizeLine = organized
            ? $"파일 {TotalFilesOrganized}개({TotalBytesOrganized})를 옮겼습니다. 마지막 정리 {LastOrganizeTime}."
            : s.ActiveScenarioCount > 0
                ? $"시나리오 {s.ActiveScenarioCount}개가 켜져 있습니다. 아직 정리한 적은 없습니다."
                : "켜진 시나리오가 없습니다.";
    }

    [ObservableProperty] private string _headline     = string.Empty;
    [ObservableProperty] private string _subLine      = string.Empty;
    [ObservableProperty] private string _scanLine     = string.Empty;
    [ObservableProperty] private string _organizeLine = string.Empty;
    [ObservableProperty] private bool   _hasScans;

    // ── Commands ─────────────────────────────────────────────────────────
    [RelayCommand] private void GoToScenarios()        => NavigateToScenarios?.Invoke();
    [RelayCommand] private void GoToOrganize()         => NavigateToOrganize?.Invoke();
    [RelayCommand] private void GoToDuplicateScan()    => NavigateToDuplicateScan?.Invoke();
    [RelayCommand] private void GoToDuplicateResults() => NavigateToDuplicateResults?.Invoke();
    [RelayCommand] private void GoToOrganizeLog()      => NavigateToOrganizeLog?.Invoke();
    [RelayCommand] private void GoToStaging()          => NavigateToStaging?.Invoke();

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
