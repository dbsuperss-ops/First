using Avalonia;
using DupeFinderPro.Application;
using Microsoft.Extensions.DependencyInjection;

namespace DupeFinderPro;

internal static class Program
{
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DupeFinderPro", "crash.log");

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException     += OnUnobservedTaskException;

        try
        {
            if (args.Contains("--run-scenario"))
            {
                if (args.Length != 2 || args[0] != "--run-scenario") { Environment.ExitCode = 2; return; }
                using var services = App.BuildServices();
                Environment.ExitCode = services.GetRequiredService<ScheduledScenarioRunner>()
                    .RunAsync(args[1]).GetAwaiter().GetResult();
                return;
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex.ToString());
            throw;
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        => WriteCrashLog(e.ExceptionObject?.ToString() ?? "Unknown exception");

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception?.ToString() ?? "Unknown task exception");
        e.SetObserved();
    }

    private static void WriteCrashLog(string content)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]{Environment.NewLine}{content}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* 로그 쓰기 실패는 무시 */ }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
                  .UsePlatformDetect()
                  .WithInterFont()
                  .LogToTrace();
}
