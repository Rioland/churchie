using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Churchie.App.Playback;
using Churchie.App.Services;
using Churchie.App.ViewModels;
using Churchie.App.Views;
using Churchie.Core.Backup;
using Churchie.Core.Services;

namespace Churchie.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // An error on the window's thread that would close Churchie goes into crash-log.txt.
        Dispatcher.UIThread.UnhandledException += (_, e) => CrashLog.Write(e.Exception);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new AppPaths();
            // A restore chosen last time (File → Restore from a backup…) is finished now, before
            // anything is read, while no file in the data folder is open.
            try { BackupRestorer.FinishPendingRestore(paths); }
            catch (Exception ex) { CrashLog.Write(ex); } // the old data stays; it is tried again next time
            paths.EnsureCreated();
            VideoLog.Start(paths.Root); // only writes anything when CHURCHIE_VIDEO_LOG is set
            var viewModel = new MainWindowViewModel(paths);
            var window = new MainWindow();
            viewModel.Dialogs = new DialogService(window);
            window.DataContext = viewModel;

            desktop.MainWindow = window;
            // Closing the control window closes the projector output too.
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
