using Avalonia.Controls;

namespace Churchie.App.Views;

/// <summary>The big timer (see TimerFace.axaml). It shows the main window's timer: its DataContext is the MainWindowViewModel.</summary>
public partial class TimerFace : UserControl
{
    public TimerFace()
    {
        InitializeComponent();
    }
}
