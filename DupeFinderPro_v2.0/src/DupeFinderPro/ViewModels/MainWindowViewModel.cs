using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.ViewModels.Duplicate;
using DupeFinderPro.ViewModels.Organize;
using DupeFinderPro.ViewModels.Tidy;

namespace DupeFinderPro.ViewModels;

public enum AppPage
{
    // 공통
    Home,

    // 파일 분류 (핵심)
    ScenarioList,
    ScenarioEdit,
    OrganizeRun,
    OrganizeLog,
    OrganizeStats,
    Tidy,

    // 중복 탐지 (보조)
    DuplicateScan,
    DuplicateResults,
    DuplicateHistory,
    Staging,
}

public sealed partial class MainWindowViewModel : ViewModelBase
{
    private readonly HomeViewModel              _homeVm;
    private readonly ScenarioListViewModel      _scenarioListVm;
    private readonly ScenarioEditViewModel      _scenarioEditVm;
    private readonly OrganizeRunViewModel       _organizeRunVm;
    private readonly OrganizeLogViewModel       _organizeLogVm;
    private readonly OrganizeStatisticsViewModel _organizeStatsVm;
    private readonly DuplicateScanViewModel     _duplicateScanVm;
    private readonly ResultsViewModel           _resultsVm;
    private readonly ScanHistoryViewModel       _historyVm;
    private readonly StagingViewModel           _stagingVm;
    private readonly TidyViewModel              _tidyVm;

    [ObservableProperty] private AppPage      _activePage = AppPage.Home;
    [ObservableProperty] private ViewModelBase _currentView;

    /// <summary>창 위쪽 알림(폴더 감시 실패, 자동 실행이 꺼진 감시 시나리오).</summary>
    [ObservableProperty] private string _alert = string.Empty;
    public bool HasAlert => Alert.Length > 0;
    partial void OnAlertChanged(string value) => OnPropertyChanged(nameof(HasAlert));

    [RelayCommand] private void DismissAlert() => Alert = string.Empty;

    public MainWindowViewModel(
        HomeViewModel              homeVm,
        ScenarioListViewModel      scenarioListVm,
        ScenarioEditViewModel      scenarioEditVm,
        OrganizeRunViewModel       organizeRunVm,
        OrganizeLogViewModel       organizeLogVm,
        OrganizeStatisticsViewModel organizeStatsVm,
        DuplicateScanViewModel     duplicateScanVm,
        ResultsViewModel           resultsVm,
        ScanHistoryViewModel       historyVm,
        StagingViewModel           stagingVm,
        IWatcherService            watcher,
        IScenarioRepository        scenarios,
        TidyViewModel              tidyVm)
    {
        _homeVm          = homeVm;
        _scenarioListVm  = scenarioListVm;
        _scenarioEditVm  = scenarioEditVm;
        _organizeRunVm   = organizeRunVm;
        _organizeLogVm   = organizeLogVm;
        _organizeStatsVm = organizeStatsVm;
        _duplicateScanVm = duplicateScanVm;
        _resultsVm       = resultsVm;
        _historyVm       = historyVm;
        _stagingVm       = stagingVm;
        _tidyVm          = tidyVm;
        _currentView     = homeVm;

        // 폴더 감시 실패는 백그라운드에서 온다. 화면 스레드로 넘겨 창 위쪽에 보인다.
        watcher.Problem += message => Dispatcher.UIThread.Post(() => Alert = message);
        // 이전 버전의 감시 시나리오는 자동 실행이 꺼진 상태로 읽힌다. 한 번 알린다.
        if (scenarios.GetAll().Any(s => s.IsActive && !s.AllowAutoRun))
            _alert = "켜져 있는 파일 분류 시나리오의 자동 실행이 꺼져 있습니다. 폴더 감시는 새 파일을 옮기지 않고 기록만 남깁니다. " +
                     "자동으로 옮기려면 시나리오 편집에서 \"자동 실행\"을 허용하세요.";

        // Home → 파일 분류 네비게이션
        _homeVm.NavigateToScenarios += () => NavigateTo(AppPage.ScenarioList);
        _homeVm.NavigateToOrganize  += () => { _organizeRunVm.Refresh(); NavigateTo(AppPage.OrganizeRun); };

        // Home → 중복 탐지 네비게이션
        _homeVm.NavigateToDuplicateScan    += () => NavigateTo(AppPage.DuplicateScan);
        _homeVm.NavigateToDuplicateResults += () => NavigateTo(AppPage.DuplicateResults);
        _organizeLogVm.NavigateToOrganize += () => { _organizeRunVm.Refresh(); NavigateTo(AppPage.OrganizeRun); };
        _homeVm.NavigateToOrganizeLog      += () => { _organizeLogVm.Refresh(); NavigateTo(AppPage.OrganizeLog); };
        _homeVm.NavigateToStaging          += () => { _stagingVm.Open(); NavigateTo(AppPage.Staging); };

        // 시나리오 편집 완료 시 목록으로 복귀
        _scenarioEditVm.SaveCompleted += () => { _scenarioListVm.Refresh(); NavigateTo(AppPage.ScenarioList); };
        _scenarioEditVm.Cancelled     += () => NavigateTo(AppPage.ScenarioList);

        // 시나리오 목록 → 편집 진입
        _scenarioListVm.NavigateToEdit += scenario =>
        {
            _scenarioEditVm.Load(scenario);
            NavigateTo(AppPage.ScenarioEdit);
        };
        _scenarioListVm.NavigateToCreate += () =>
        {
            _scenarioEditVm.LoadNew();
            NavigateTo(AppPage.ScenarioEdit);
        };
        _scenarioListVm.NavigateToOrganize += () =>
        {
            _organizeRunVm.Refresh();
            NavigateTo(AppPage.OrganizeRun);
        };

        // 중복 스캔 시작 시 결과 화면으로 이동
        _duplicateScanVm.ScanStarted += () => NavigateTo(AppPage.DuplicateResults);

        // 스캔 실패 → 실패한 폴더를 빼고 새 스캔 화면 (시작은 사용자가 누른다)
        _resultsVm.ExcludeAndRescanRequested += (filter, failedPath) =>
        {
            _duplicateScanVm.LoadFilter(filter, failedPath);
            NavigateTo(AppPage.DuplicateScan);
        };
        // 처리 완료 → 보관함
        _resultsVm.OpenStagingRequested += () =>
        {
            _stagingVm.Open();
            NavigateTo(AppPage.Staging);
        };

        _tidyVm.OpenStagingRequested += () => { _stagingVm.Open(); NavigateTo(AppPage.Staging); };

        _resultsVm.NewScanRequested += () => NavigateTo(AppPage.DuplicateScan);
        _resultsVm.HistoryRequested += () => { _historyVm.Refresh(); NavigateTo(AppPage.DuplicateHistory); };

        // 스캔 기록 → 결과 화면으로 이동
        _historyVm.ViewResultsRequested += job =>
        {
            _resultsVm.LoadJob(job);
            NavigateTo(AppPage.DuplicateResults);
        };
    }

    // ── 파일 분류 활성 상태 ─────────────────────────────────────────────
    public bool IsHomeActive         => ActivePage == AppPage.Home;
    public bool IsScenarioListActive => ActivePage == AppPage.ScenarioList;
    public bool IsScenarioEditActive => ActivePage == AppPage.ScenarioEdit;
    public bool IsOrganizeRunActive  => ActivePage == AppPage.OrganizeRun;
    public bool IsOrganizeLogActive  => ActivePage == AppPage.OrganizeLog;
    public bool IsOrganizeStatsActive => ActivePage == AppPage.OrganizeStats;
    public bool IsTidyActive         => ActivePage == AppPage.Tidy;

    // ── 중복 탐지 활성 상태 ─────────────────────────────────────────────
    public bool IsDuplicateScanActive    => ActivePage == AppPage.DuplicateScan;
    public bool IsDuplicateResultsActive => ActivePage == AppPage.DuplicateResults;
    public bool IsDuplicateHistoryActive => ActivePage == AppPage.DuplicateHistory;
    public bool IsStagingActive          => ActivePage == AppPage.Staging;

    // ── 파일 분류 네비게이션 ────────────────────────────────────────────
    [RelayCommand] private void NavigateToHome() => NavigateTo(AppPage.Home);

    [RelayCommand]
    private void NavigateToScenarioList() => NavigateTo(AppPage.ScenarioList);

    [RelayCommand]
    private void NavigateToOrganizeRun()
    {
        _organizeRunVm.Refresh();
        NavigateTo(AppPage.OrganizeRun);
    }

    [RelayCommand]
    private void NavigateToOrganizeLog()
    {
        _organizeLogVm.Refresh();
        NavigateTo(AppPage.OrganizeLog);
    }

    [RelayCommand]
    private void NavigateToOrganizeStats()
    {
        _organizeStatsVm.Refresh();
        NavigateTo(AppPage.OrganizeStats);
    }

    [RelayCommand] private void NavigateToTidy() => NavigateTo(AppPage.Tidy);

    // ── 중복 탐지 네비게이션 ────────────────────────────────────────────
    [RelayCommand] private void NavigateToDuplicateScan()    => NavigateTo(AppPage.DuplicateScan);
    [RelayCommand] private void NavigateToDuplicateResults() => NavigateTo(AppPage.DuplicateResults);

    [RelayCommand]
    private void NavigateToDuplicateHistory()
    {
        _historyVm.Refresh();
        NavigateTo(AppPage.DuplicateHistory);
    }

    [RelayCommand]
    private void NavigateToStaging()
    {
        _stagingVm.Open();
        NavigateTo(AppPage.Staging);
    }

    private void NavigateTo(AppPage page)
    {
        ActivePage   = page;
        CurrentView  = page switch
        {
            AppPage.Home           => _homeVm,
            AppPage.ScenarioList   => _scenarioListVm,
            AppPage.ScenarioEdit   => _scenarioEditVm,
            AppPage.OrganizeRun    => _organizeRunVm,
            AppPage.OrganizeLog    => _organizeLogVm,
            AppPage.OrganizeStats  => _organizeStatsVm,
            AppPage.Tidy           => _tidyVm,
            AppPage.DuplicateScan  => _duplicateScanVm,
            AppPage.DuplicateResults => _resultsVm,
            AppPage.DuplicateHistory => _historyVm,
            AppPage.Staging        => _stagingVm,
            _                      => _homeVm
        };

        OnPropertyChanged(nameof(IsHomeActive));
        OnPropertyChanged(nameof(IsScenarioListActive));
        OnPropertyChanged(nameof(IsScenarioEditActive));
        OnPropertyChanged(nameof(IsOrganizeRunActive));
        OnPropertyChanged(nameof(IsOrganizeLogActive));
        OnPropertyChanged(nameof(IsOrganizeStatsActive));
        OnPropertyChanged(nameof(IsTidyActive));
        OnPropertyChanged(nameof(IsDuplicateScanActive));
        OnPropertyChanged(nameof(IsDuplicateResultsActive));
        OnPropertyChanged(nameof(IsDuplicateHistoryActive));
        OnPropertyChanged(nameof(IsStagingActive));
    }
}
