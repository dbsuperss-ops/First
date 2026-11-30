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
        Resources["BodyFont"] = BuildBodyFont();
    }

    private const string FontFolder = "avares://DupeFinderPro/Assets/Fonts";

    /// <summary>
    /// 라틴은 Chillax(없으면 Fredoka), 한글은 Pretendard가 맡는다. 글꼴 파일이 Assets/Fonts에 없으면
    /// 그 글꼴은 빼고 Windows 기본 글꼴로 이어 간다. 파일이 빠져도 앱은 그대로 뜬다.
    /// </summary>
    private static FontFamily BuildBodyFont()
    {
        var files = new List<string>();
        try
        {
            files.AddRange(AssetLoader.GetAssets(new Uri(FontFolder), null).Select(u => Path.GetFileName(u.AbsolutePath)));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidOperationException)
        {
            // 내장 글꼴 없음
        }

        bool Has(string family) => files.Any(f => f.StartsWith(family, StringComparison.OrdinalIgnoreCase)
                                                  && (f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)));

        var chain = new List<string>();
        if (Has("Chillax"))      chain.Add($"{FontFolder}#Chillax");
        else if (Has("Fredoka")) chain.Add($"{FontFolder}#Fredoka");
        if (Has("Pretendard"))   chain.Add($"{FontFolder}#Pretendard");
        chain.Add("Malgun Gothic");
        chain.Add("Segoe UI");
        return new FontFamily(string.Join(", ", chain));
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

        // ── ViewModels: duplicate detection (secondary) ──────────────────
        sc.AddSingleton<ResultsViewModel>();
        sc.AddSingleton<DuplicateScanViewModel>();
        sc.AddSingleton<ScanHistoryViewModel>();
        sc.AddSingleton<StagingViewModel>();

        sc.AddSingleton<MainWindowViewModel>();

        return sc.BuildServiceProvider();
    }
}
