using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Infrastructure.Detection;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Hashing;
using DupeFinderPro.Infrastructure.Organize;
using DupeFinderPro.Infrastructure.Storage;
using DupeFinderPro.ViewModels;
using DupeFinderPro.ViewModels.Duplicate;
using DupeFinderPro.ViewModels.Organize;
using DupeFinderPro.Views;
using Microsoft.Extensions.DependencyInjection;
using AvaloniaApp = Avalonia.Application;

namespace DupeFinderPro;

public sealed partial class App : AvaloniaApp
{
    private IServiceProvider? _services;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // 글꼴은 Styles/Tokens.axaml 의 BodyFont·DisplayFont·MonoFont 가 정한다(Pretendard, 숫자·경로는 JetBrains Mono).
        // 내장 글꼴 파일이 없으면 Windows 기본 맑은 고딕으로 이어진다.
    }

    public override void OnFrameworkInitializationCompleted()
    {
        _services = BuildServices();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = _services.GetRequiredService<MainWindowViewModel>()
            };

            desktop.Exit += (_, _) => _services.GetRequiredService<IWatcherService>().StopAll();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static IServiceProvider BuildServices()
    {
        var sc = new ServiceCollection();

        // ── Infrastructure: duplicate detection ──────────────────────────
        sc.AddSingleton<IHashingService,       HashingService>();
        sc.AddSingleton<IFileScanner,          FileScanner>();
        sc.AddSingleton<IDuplicateDetector,    DuplicateDetector>();
        sc.AddSingleton<IFileOperationService, FileOperationService>();
        sc.AddSingleton<IFileVerifier,         FileVerifier>();
        sc.AddSingleton<OperationGate>();
        sc.AddSingleton<ICleanupLog>(_ => new JsonlCleanupLog());
        sc.AddSingleton<IStagingStore>(sp => new StagingStore(sp.GetRequiredService<IFileOperationService>()));
        sc.AddSingleton<IAutoSelectStrategy,   KeeperRanker>();
        sc.AddSingleton<IScanJobRepository,    InMemoryScanJobRepository>();
        // Jev는 파일 분류 화면과 중복 추천이 같은 인스턴스(같은 키)를 쓴다.
        sc.AddSingleton<DupeFinderPro.Infrastructure.Tidy.JevTidyJudge>();
        sc.AddSingleton<IKeeperAdvisor>(sp => new DupeFinderPro.Infrastructure.Advice.KeeperAdvisorHub(
            sp.GetRequiredService<DupeFinderPro.Infrastructure.Tidy.JevTidyJudge>()));
        sc.AddSingleton<ITidyJudge>(sp => sp.GetRequiredService<DupeFinderPro.Infrastructure.Tidy.JevTidyJudge>());

        // ── Infrastructure: organize ─────────────────────────────────────
        sc.AddSingleton<IScenarioRepository,       JsonScenarioRepository>();
        sc.AddSingleton<IOrganizeLogRepository,    JsonOrganizeLogRepository>();
        sc.AddSingleton<IClassifyRecordRepository, JsonClassifyRecordRepository>();
        sc.AddSingleton<IClassifyService,          ClassifyService>();
        sc.AddSingleton<IWatcherService,           WatcherService>();
        sc.AddSingleton<ISchedulerService,         WindowsSchedulerService>();

        // ── Application ──────────────────────────────────────────────────
        sc.AddSingleton<ScanOrchestrator>();
        sc.AddSingleton<CleanupOrchestrator>();
        sc.AddSingleton<ScanJobService>();
        sc.AddSingleton<OrganizeOrchestrator>();
        sc.AddSingleton<HomeStatsService>();

        // ── ViewModels: organize (core) ──────────────────────────────────
        sc.AddSingleton<HomeViewModel>();
        sc.AddSingleton<ScenarioEditViewModel>();
        sc.AddSingleton<ScenarioListViewModel>();
        sc.AddSingleton<OrganizeRunViewModel>();
        sc.AddSingleton<OrganizeLogViewModel>();
        sc.AddSingleton<OrganizeStatisticsViewModel>();
        sc.AddSingleton(sp => new DupeFinderPro.ViewModels.Tidy.TidyViewModel(
            sp.GetRequiredService<ITidyJudge>(), sp.GetRequiredService<IStagingStore>(), sp.GetRequiredService<OperationGate>(),
            escalate: new DupeFinderPro.Infrastructure.Tidy.AgyTidyJudge(),
            fileOp: sp.GetRequiredService<IFileOperationService>()));

        // ── ViewModels: duplicate detection (secondary) ──────────────────
        sc.AddSingleton<ResultsViewModel>();
        sc.AddSingleton<DuplicateScanViewModel>();
        sc.AddSingleton<ScanHistoryViewModel>();
        sc.AddSingleton<StagingViewModel>();

        sc.AddSingleton<MainWindowViewModel>();

        return sc.BuildServiceProvider();
    }
}
