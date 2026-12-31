using Avalonia;
using Avalonia.Threading;
using Churchie.App.Services;

namespace Churchie.App;

internal static class Program
{
    // The entry point. Don't use Avalonia or any UI code before AppMain is called.
    [STAThread]
    public static void Main(string[] args)
    {
        // An error that would close Churchie is written to crash-log.txt first (see CrashLog):
        // errors on the window's thread, and errors anywhere else.
        Dispatcher.UIThread.UnhandledException += (_, e) => CrashLog.Write(e.Exception);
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
