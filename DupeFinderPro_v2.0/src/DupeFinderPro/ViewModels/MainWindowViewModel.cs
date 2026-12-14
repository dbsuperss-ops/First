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

    // 기록·보관함
    ScanHistory,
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
        _historyVm       = historyVm;
        _stagingVm       = stagingVm;
        _tidyVm          = tidyVm;
        _currentView     = homeVm;

        // 폴더 감시 실패는 백그라운드에서 온다. 화면 스레드로 넘겨 창 위쪽에 보인다.
        watcher.Problem += message => Dispatcher.UIThread.Post(() => Alert = message);
        // 이전 버전의 감시 시나리오는 자동 실행이 꺼진 상태로 읽힌다. 한 번 알린다.
        if (scenarios.GetAll().Any(s => s.IsActive && !s.AllowAutoRun))
            _alert = "자동 실행이 꺼져 있어 폴더 감시는 기록만 남깁니다. 시나리오 편집에서 켤 수 있어요.";

        // Home → 파일 분류 네비게이션
        _homeVm.NavigateToScenarios += () => NavigateTo(AppPage.ScenarioList);
        _homeVm.NavigateToOrganize  += () => { _organizeRunVm.Refresh(); NavigateTo(AppPage.OrganizeRun); };

        // Home → 정리 후보 찾기·스캔 기록
        _homeVm.NavigateToTidy    += () => NavigateTo(AppPage.Tidy);
        _homeVm.NavigateToHistory += () => { _historyVm.Refresh(); NavigateTo(AppPage.ScanHistory); };
        _organizeLogVm.NavigateToOrganize += () => { _organizeRunVm.Refresh(); NavigateTo(AppPage.OrganizeRun); };
        _homeVm.NavigateToOrganizeLog      += () => { _organizeLogVm.Refresh(); NavigateTo(AppPage.OrganizeLog); };
        _homeVm.NavigateToStaging          += () => { _stagingVm.Open(); NavigateTo(AppPage.Staging); };

        // 시나리오 편집 완료 시 목록으로 복귀
        _scenarioEditVm.SaveCompleted += () => { _scenarioListVm.Refresh(); NavigateTo(AppPage.ScenarioList); };
        _scenarioEditVm.Cancelled     += () => { _scenarioListVm.Refresh(); NavigateTo(AppPage.ScenarioList); };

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

        _tidyVm.OpenStagingRequested += () => { _stagingVm.Open(); NavigateTo(AppPage.Staging); };

        // 스캔 기록 → 정리 후보 찾기에 그 폴더를 채워 두고 이동(살펴보기는 사용자가 누른다)
        _historyVm.RescanRequested += job =>
        {
            _tidyVm.LoadFolders(job.Filter.IncludePaths);
            NavigateTo(AppPage.Tidy);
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

    // ── 기록·보관함 활성 상태 ───────────────────────────────────────────
    public bool IsScanHistoryActive => ActivePage == AppPage.ScanHistory;
    public bool IsStagingActive     => ActivePage == AppPage.Staging;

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

    // ── 스캔 기록·보관함 네비게이션 ──────────────────────────────────────
    [RelayCommand]
    private void NavigateToScanHistory()
    {
        _historyVm.Refresh();
        NavigateTo(AppPage.ScanHistory);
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
            AppPage.ScanHistory    => _historyVm,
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
        OnPropertyChanged(nameof(IsScanHistoryActive));
        OnPropertyChanged(nameof(IsStagingActive));
    }
}
