using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Churchie.App.ViewModels;
using Churchie.Core.Bible;
using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.App.Views;

/// <summary>
/// Code-behind for the main window. Almost everything lives in the view model;
/// this file only handles things that need the actual window: keyboard shortcuts,
/// double-clicks, and opening the projector window on the right monitor.
/// Drag and drop is in MainWindow.DragDrop.cs (the other half of this "partial" class).
/// </summary>
public partial class MainWindow : Window
{
    private OutputWindow? _output;
    private MinisterWindow? _minister; // the timer for the minister (Timer tab)
    private MainWindowViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        // "Tunnel" means we see key presses before the focused control does.
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        // Dragging things around with the mouse (see MainWindow.DragDrop.cs).
        SetUpDragAndDrop();

        Opened += (_, _) =>
        {
            // After a restore, say what came back (only the first time Churchie opens afterwards).
            if (_viewModel is not null) _ = _viewModel.ShowRestoreNoteAsync();
            RefreshScreens();
            // A projector plugged in (or out) while Churchie is open shows up in the list straight away.
            Screens.Changed += (_, _) => RefreshScreens();
        };
        Closing += (_, _) =>
        {
            _output?.Close();
            _minister?.Close();
            _viewModel?.ShutdownRecording(); // finish a running recording so the file isn't cut off
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.ProjectorScreenChanged -= OnProjectorScreenChanged;
            _viewModel.MinisterScreenChanged -= OnMinisterScreenChanged;
            _viewModel.CloseRequested -= OnCloseRequested;
        }
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.ProjectorScreenChanged += OnProjectorScreenChanged;
            _viewModel.MinisterScreenChanged += OnMinisterScreenChanged;
            // A restore has been unpacked: quit, so the restored data is used next time.
            _viewModel.CloseRequested += OnCloseRequested;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null) return;
        if (e.PropertyName == nameof(MainWindowViewModel.IsOutputOpen))
        {
            if (_viewModel.IsOutputOpen) OpenOutput();
            else CloseOutput();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.ShowTimerForMinister))
        {
            if (_viewModel.ShowTimerForMinister) OpenMinisterWindow();
            else CloseMinisterWindow();
        }
    }

    // ---------------------------------------------------------------
    // Projector output
    // ---------------------------------------------------------------

    private void RefreshScreens()
    {
        if (_viewModel is null) return;
        _viewModel.SetScreens(Describe(Screens.All));
    }

    /// <summary>The screens as Core's ProjectorScreens sees them: name, place, size and whether it's the main one.</summary>
    private static List<ScreenInfo> Describe(IReadOnlyList<Screen> screens) =>
        screens.Select(s => new ScreenInfo(s.DisplayName ?? "", s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height, s.IsPrimary))
            .ToList();

    private void OpenOutput()
    {
        if (_output is not null || _viewModel is null) return;
        RefreshScreens();

        var screens = Screens.All;
        if (screens.Count == 0) return;
        var target = screens[Math.Max(0, _viewModel.ChooseProjectorScreen(Describe(screens)))];

        var window = new OutputWindow { DataContext = _viewModel };
        window.WindowStartupLocation = WindowStartupLocation.Manual;

        if (screens.Count > 1)
        {
            // A real second screen: borderless and full screen on it.
            ShowFullScreenOn(window, target, stillWanted: () => _output == window);
        }
        else
        {
            // Only one screen: a normal window that floats above this one, so it
            // doesn't disappear behind the (often maximised) control window.
            window.Topmost = true;
            window.Width = 960;
            window.Height = 540;
            window.Position = new PixelPoint(target.WorkingArea.X + 60, target.WorkingArea.Y + 60);
            window.Show();
        }

        window.Closed += (_, _) =>
        {
            // Only when this is still the projector window (not one being replaced on another screen).
            if (_output != window) return;
            _output = null;
            if (_viewModel is not null) _viewModel.IsOutputOpen = false;
        };
        _output = window;
        Activate(); // keep keyboard focus on the control window
    }

    /// <summary>
    /// Shows <paramref name="window"/> borderless and full screen on <paramref name="target"/>.
    /// "Full screen" fills whichever screen the window is on at that moment, so first the window is
    /// put entirely on the target: small (so no part of it hangs over onto another screen, whatever
    /// the screens' sizes and scaling) and at its top-left corner. Then full screen, once Windows or
    /// macOS has finished moving it (and adjusting it to that screen's scaling); if it still ended
    /// up elsewhere, it is put back first.
    /// </summary>
    /// <param name="stillWanted">False if the window was closed again before it went full screen.</param>
    private void ShowFullScreenOn(Window window, Screen target, Func<bool> stillWanted)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SystemDecorations = SystemDecorations.None;
        window.Width = 640;
        window.Height = 360;
        window.Position = target.Bounds.Position;
        window.Show();
        window.Position = target.Bounds.Position; // again: showing it can nudge it back onto the main screen

        Dispatcher.UIThread.Post(() =>
        {
            if (!stillWanted()) return;
            if (Screens.ScreenFromWindow(window) is { } now && !now.Equals(target))
                window.Position = target.Bounds.Position;
            window.WindowState = WindowState.FullScreen;
        }, DispatcherPriority.Background);
    }

    // ---------------------------------------------------------------
    // The minister's timer (Timer tab)
    // ---------------------------------------------------------------

    /// <summary>
    /// Opens the timer for the minister: full screen on a screen that is neither the main one nor
    /// the projector's (or the one picked on the Timer tab). Without a spare screen, it opens as a
    /// small window on top, to drag to a TV or monitor and double-click to fill it.
    /// </summary>
    private void OpenMinisterWindow()
    {
        if (_minister is not null || _viewModel is null) return;
        RefreshScreens();

        var screens = Screens.All;
        if (screens.Count == 0) return;
        var described = Describe(screens);
        var projector = _viewModel.ChooseProjectorScreen(described);
        var index = _viewModel.ChooseMinisterScreen(described, projector);

        var window = new MinisterWindow { DataContext = _viewModel };
        _minister = window;
        window.Closed += (_, _) =>
        {
            if (_minister != window) return; // one being replaced on another screen
            _minister = null;
            if (_viewModel is not null) _viewModel.ShowTimerForMinister = false;
        };

        if (index >= 0)
        {
            ShowFullScreenOn(window, screens[index], stillWanted: () => _minister == window);
        }
        else
        {
            var main = screens.FirstOrDefault(s => s.IsPrimary) ?? screens[0];
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Topmost = true;
            window.Width = 480;
            window.Height = 270;
            // Near the top-right corner of the main screen, out of the way of the schedule and Preview.
            window.Position = new PixelPoint(
                main.WorkingArea.Right - (int)((480 + 40) * main.Scaling),
                main.WorkingArea.Y + (int)(40 * main.Scaling));
            window.Show();
        }
        Activate(); // keep keyboard focus on the control window
    }

    private void CloseMinisterWindow()
    {
        var window = _minister;
        _minister = null;
        window?.Close();
    }

    /// <summary>
    /// After a restore, Churchie must really stop, so that opening it again swaps the restored
    /// folder in. Closing just this window straight after the message box left Churchie running
    /// without a window on a Mac, so the whole app is shut down instead, once the message box has
    /// fully gone.
    /// </summary>
    private void OnCloseRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown();
            else
                Close();
        }, DispatcherPriority.Background);
    }

    /// <summary>Another minister screen was picked on the Timer tab: an open timer window moves there.</summary>
    private void OnMinisterScreenChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_minister is null) return;
            CloseMinisterWindow();
            OpenMinisterWindow();
        });
    }

    /// <summary>Another projector screen was picked: an open projector window moves there.</summary>
    private void OnProjectorScreenChanged()
    {
        // Just after the list has finished changing its selection: reopening the window refreshes
        // the list of screens, which shouldn't happen while the list is still busy.
        Dispatcher.UIThread.Post(() =>
        {
            if (_output is null) return;
            CloseOutput();
            OpenOutput();
        });
    }

    private void CloseOutput()
    {
        var window = _output;
        _output = null;
        window?.Close();
    }

    // ---------------------------------------------------------------
    // Keyboard
    // ---------------------------------------------------------------

    /// <summary>True when <paramref name="visual"/> is <paramref name="container"/> or somewhere inside it.</summary>
    private static bool IsInside(Visual visual, Visual container) =>
        visual == container || container.IsVisualAncestorOf(visual);

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } vm) return;
        var focused = FocusManager?.GetFocusedElement();
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        // Shortcuts that work everywhere
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.S: vm.SaveScheduleCommand.Execute(null); e.Handled = true; return;
                case Key.O: vm.OpenScheduleCommand.Execute(null); e.Handled = true; return;
                case Key.N: vm.NewScheduleCommand.Execute(null); e.Handled = true; return;
                case Key.Enter: vm.GoLiveCommand.Execute(null); e.Handled = true; return;
            }
            return;
        }

        // Enter in the scripture box looks the passage up
        if (e.Key == Key.Enter && focused == ReferenceBox)
        {
            vm.FindScriptureCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Presentation clickers send Page Down / Page Up
        if (e.Key is Key.PageDown or Key.PageUp && focused is not TextBox)
        {
            if (e.Key == Key.PageDown) vm.NextSlideCommand.Execute(null);
            else vm.PreviousSlideCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Don't steal letters or arrows while someone is typing or picking from a list
        if (focused is TextBox or ComboBox) return;

        // F2 renames (or edits) whatever is selected in the list that has focus — as in Finder and Explorer.
        if (e.Key == Key.F2 && focused is Visual f2Target)
        {
            if (IsInside(f2Target, ScheduleList)) vm.EditScheduleEntryCommand.Execute(null);
            else if (IsInside(f2Target, MediaList)) vm.RenameMediaCommand.Execute(null);
            else if (IsInside(f2Target, RecordingList)) vm.RenameRecordingCommand.Execute(null);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.B: vm.IsBlack = !vm.IsBlack; e.Handled = true; return;
            case Key.C: vm.IsCleared = !vm.IsCleared; e.Handled = true; return;
            case Key.L: vm.IsLogo = !vm.IsLogo; e.Handled = true; return;
            case Key.M: vm.ToggleVideoMuteCommand.Execute(null); e.Handled = true; return;
        }

        // In the Preview panel, arrows and Space step through the schedule and Enter
        // sends the previewed slide live. (Enter on a button still presses that button.)
        var inPreviewPanel = focused is Visual previewVisual &&
                             (previewVisual == PreviewPanel || PreviewPanel.IsVisualAncestorOf(previewVisual));
        if (inPreviewPanel)
        {
            switch (e.Key)
            {
                case Key.Right or Key.Down or Key.Space:
                    vm.PreviewNextCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Left or Key.Up:
                    vm.PreviewPreviousCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Enter when focused is not Button:
                    vm.GoLiveCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
            return;
        }

        // Arrows and Space drive the live slides when the Live panel has focus
        // (or nothing does), and keep their normal meaning everywhere else.
        var inLivePanel = focused is null || focused == this ||
                          (focused is Visual visual && (visual == LivePanel || LivePanel.IsVisualAncestorOf(visual)));
        if (!inLivePanel) return;

        switch (e.Key)
        {
            case Key.Right or Key.Down or Key.Space:
                vm.NextSlideCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Left or Key.Up:
                vm.PreviousSlideCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    // ---------------------------------------------------------------
    // Double-clicks
    // ---------------------------------------------------------------

    private void OnPreviewSlideDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is SlideItemViewModel slide)
            _viewModel?.GoLiveAt(slide);
    }

    private void OnScheduleDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is ScheduleEntryViewModel entry)
            _viewModel?.GoLiveWith(entry);
    }

    private void OnSongDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is Song song)
            _viewModel?.AddSongToScheduleFromList(song);
    }

    /// <summary>A verse in the Scripture tab: show the passage live from that verse.</summary>
    private void OnVerseDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is Verse verse)
            _viewModel?.GoLiveFromVerse(verse);
    }

    /// <summary>A picture or video in the Media tab: show it live.</summary>
    private void OnMediaDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is MediaItemViewModel media)
            _viewModel?.GoLiveWithMedia(media);
    }
}
