using Avalonia;
using Churchie.App.Services;

namespace Churchie.App;

internal static class Program
{
    // The entry point. Don't use Avalonia or any UI code before AppMain is called.
    [STAThread]
    public static void Main(string[] args)
    {
        // An error that would close Churchie is written to crash-log.txt first (see CrashLog).
        // Errors on the window's thread are caught in App.OnFrameworkInitializationCompleted:
        // Avalonia's dispatcher must not be touched before Avalonia has started.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer in your IDE.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
