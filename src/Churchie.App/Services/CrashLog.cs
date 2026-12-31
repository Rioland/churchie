using System.Runtime.InteropServices;
using Churchie.Core.Services;

namespace Churchie.App.Services;

/// <summary>
/// If Churchie ever closes because of a mistake in its own code, the details are added to
/// crash-log.txt in its data folder (next to settings.json), so the problem can be found and
/// fixed. Without this, the error message disappears with the window.
/// </summary>
internal static class CrashLog
{
    public static void Write(object? error)
    {
        try
        {
            var folder = new AppPaths().Root;
            Directory.CreateDirectory(folder);
            var version = typeof(CrashLog).Assembly.GetName().Version;
            var entry = $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  Churchie {version}  {RuntimeInformation.OSDescription}"
                        + Environment.NewLine + error + Environment.NewLine + Environment.NewLine;
            File.AppendAllText(Path.Combine(folder, "crash-log.txt"), entry);
        }
        catch
        {
            // Writing the log must never cause a second problem.
        }
    }
}
