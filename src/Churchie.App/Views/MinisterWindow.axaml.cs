using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Churchie.App.Views;

/// <summary>
/// The timer window for the minister (see MinisterWindow.axaml). It works like the projector
/// window: Esc closes it, F11 or a double-click switches full screen on and off, and the mouse
/// pointer is hidden while it is full screen.
/// </summary>
public partial class MinisterWindow : Window
{
    public MinisterWindow()
    {
        InitializeComponent();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.F11) ToggleFullScreen();
        };
        DoubleTapped += (_, _) => ToggleFullScreen();
    }

    private void ToggleFullScreen() =>
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
            Cursor = WindowState == WindowState.FullScreen ? new Cursor(StandardCursorType.None) : Cursor.Default;
    }
}
