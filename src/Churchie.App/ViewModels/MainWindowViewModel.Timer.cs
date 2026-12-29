using System.Collections.ObjectModel;
using Avalonia.Layout;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.App.ViewModels;

// The Timer tab: a countdown (or count up) for whoever is ministering. It can show in a corner
// of the projector, full screen on the projector, on a separate screen facing the minister, and
// always on the Timer tab and in the status bar for the operator.
//
// The counting itself is Core's ServiceTimer (tested there); this file is the buttons and labels.
// The windows (projector, minister's screen) bind to the Timer* properties below.
public partial class MainWindowViewModel
{
    private readonly ServiceTimer _serviceTimer = new();
    private DispatcherTimer? _timerTick; // updates the time shown, five times a second, while it counts

    // ------------------------------------------------------------------
    // What kind of timer, and for how long
    // ------------------------------------------------------------------

    public string[] TimerKindChoices { get; } = { "Count down a length", "Count down to a time", "Count up" };

    /// <summary>0 = count down a length, 1 = count down to a time, 2 = count up (the order of <see cref="TimerKind"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLengthTimer), nameof(IsClockTimer))]
    private int _timerKindIndex;

    public bool IsLengthTimer => TimerKindIndex == (int)TimerKind.CountDown;
    public bool IsClockTimer => TimerKindIndex == (int)TimerKind.CountDownTo;

    /// <summary>The length typed in: "30" (minutes), "1:30" (minutes and seconds) or "1:30:00".</summary>
    [ObservableProperty] private string _timerLengthText = "30";

    /// <summary>The time of day typed in: "9:00", "6:30 pm", "midnight"…</summary>
    [ObservableProperty] private string _timerClockText = "9:00";

    /// <summary>Words shown above the time, e.g. "Sermon" or "Service starts in". Can be empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTimerLabel))]
    private string _timerLabel = "";

    public bool HasTimerLabel => TimerLabel.Trim().Length > 0;

    // ------------------------------------------------------------------
    // What it shows now
    // ------------------------------------------------------------------

    /// <summary>The time on every timer display, e.g. "29:59", or "+02:15" when over time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimerBadge))]
    private string _timerReadout = "30:00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimerWarning), nameof(IsTimerOver))]
    private TimerLevel _timerLevel;

    /// <summary>The last minute: the time turns amber.</summary>
    public bool IsTimerWarning => TimerLevel == TimerLevel.Warning;

    /// <summary>Past zero: the time turns red and counts how far over.</summary>
    public bool IsTimerOver => TimerLevel == TimerLevel.Over;

    /// <summary>Started: running or paused.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditTimer), nameof(TimerStartText))]
    [NotifyCanExecuteChangedFor(nameof(PauseTimerCommand), nameof(ResetTimerCommand), nameof(AdjustTimerCommand))]
    private bool _isTimerActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimerPauseText))]
    private bool _isTimerPaused;

    /// <summary>What it is set to can only be changed while it isn't counting (+1 / −1 min still work).</summary>
    public bool CanEditTimer => !IsTimerActive;

    public string TimerStartText => IsTimerActive ? "Start again" : "Start";
    public string TimerPauseText => IsTimerPaused ? "Carry on" : "Pause";

    /// <summary>In the status bar on every tab while the timer is counting.</summary>
    public string TimerBadge => "⏱ " + TimerReadout;

    /// <summary>A line under the buttons: what the timer is doing, or what was typed wrong.</summary>
    [ObservableProperty] private string _timerStatus = "Choose a kind of timer, then press Start.";

    // ------------------------------------------------------------------
    // Where it shows
    // ------------------------------------------------------------------

    /// <summary>A small timer in a corner of the projector, over the slide.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTimerCornerNow))]
    private bool _showTimerInCorner;

    /// <summary>The timer on its own, full screen on the projector, covering the slide.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTimerCornerNow))]
    private bool _showTimerFullScreen;

    /// <summary>The main window watches this and opens or closes the minister's timer window.</summary>
    [ObservableProperty] private bool _showTimerForMinister;

    /// <summary>The corner timer isn't needed while the full-screen one covers everything.</summary>
    public bool ShowTimerCornerNow => ShowTimerInCorner && !ShowTimerFullScreen;

    public string[] TimerCornerChoices { get; } = { "Top left", "Top right", "Bottom left", "Bottom right" };

    /// <summary>The order of <see cref="TimerCorner"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimerCornerHorizontal), nameof(TimerCornerVertical))]
    private int _timerCornerIndex = (int)TimerCorner.TopRight;

    public HorizontalAlignment TimerCornerHorizontal =>
        (TimerCorner)TimerCornerIndex is TimerCorner.TopLeft or TimerCorner.BottomLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;

    public VerticalAlignment TimerCornerVertical =>
        (TimerCorner)TimerCornerIndex is TimerCorner.TopLeft or TimerCorner.TopRight ? VerticalAlignment.Top : VerticalAlignment.Bottom;

    /// <summary>The Minister screen list: "Automatic", then one entry per screen (filled in <see cref="SetScreens"/>).</summary>
    public ObservableCollection<string> MinisterScreenNames { get; } = new();

    [ObservableProperty] private int _ministerScreenIndex;

    /// <summary>Raised when another minister screen is picked, so an open minister window can move there.</summary>
    public event Action? MinisterScreenChanged;

    /// <summary>Which of <paramref name="screens"/> the minister's timer goes on, or -1 for a movable window.</summary>
    public int ChooseMinisterScreen(IReadOnlyList<ScreenInfo> screens, int projector) =>
        ProjectorScreens.ChooseForMinister(screens, _settings.MinisterScreen, projector);

    /// <summary>Fills the Minister screen list (called from <see cref="SetScreens"/>, while settings are loading).</summary>
    private void FillMinisterScreens(IReadOnlyList<ScreenInfo> screens)
    {
        MinisterScreenNames.Clear();
        MinisterScreenNames.Add(ProjectorScreens.MinisterAutomaticLabel);
        for (var i = 0; i < screens.Count; i++) MinisterScreenNames.Add(ProjectorScreens.Label(screens[i], i + 1));
        MinisterScreenIndex = ProjectorScreens.Find(screens, _settings.MinisterScreen) + 1;
    }

    partial void OnMinisterScreenIndexChanged(int value)
    {
        if (_loading || value < 0) return;
        _settings.MinisterScreen = value >= 1 && value <= _screens.Count ? ProjectorScreens.Remember(_screens[value - 1]) : null;
        SaveSettings();
        MinisterScreenChanged?.Invoke();
    }

    // ------------------------------------------------------------------
    // Loading and remembering the choices
    // ------------------------------------------------------------------

    /// <summary>Puts the Timer tab back the way it was last time (called with the other settings).</summary>
    private void LoadTimerSettings()
    {
        TimerKindIndex = Math.Clamp((int)_settings.TimerKind, 0, TimerKindChoices.Length - 1);
        var length = _settings.TimerLength;
        // Whole minutes as a plain number ("30"); anything else like the clock shows it ("1:30").
        TimerLengthText = length.Seconds == 0 && length.TotalMinutes is >= 1 and < 1000
            ? ((int)length.TotalMinutes).ToString()
            : TimerText.Format(length);
        TimerClockText = TimerText.FormatClockTime(_settings.TimerClockTime);
        TimerLabel = _settings.TimerLabel;
        TimerCornerIndex = Math.Clamp((int)_settings.TimerCorner, 0, TimerCornerChoices.Length - 1);
        ShowWaitingTime();
    }

    partial void OnTimerKindIndexChanged(int value)
    {
        if (_loading || value < 0) return;
        _settings.TimerKind = (TimerKind)value;
        SaveSettings();
        ShowWaitingTime();
    }

    partial void OnTimerLengthTextChanged(string value)
    {
        if (_loading) return;
        if (TimerText.TryParseLength(value, out var length))
        {
            _settings.TimerLength = length;
            SaveSettings();
        }
        ShowWaitingTime();
    }

    partial void OnTimerClockTextChanged(string value)
    {
        if (_loading) return;
        if (TimerText.TryParseClockTime(value, out var time))
        {
            _settings.TimerClockTime = time;
            SaveSettings();
        }
        ShowWaitingTime();
    }

    partial void OnTimerLabelChanged(string value)
    {
        if (_loading) return;
        _settings.TimerLabel = value;
        SaveSettings();
    }

    partial void OnTimerCornerIndexChanged(int value)
    {
        if (_loading || value < 0) return;
        _settings.TimerCorner = (TimerCorner)value;
        SaveSettings();
    }

    /// <summary>
    /// Before it starts, every display shows what the timer will start from ("30:00"), so the
    /// operator can put it on screen first and press Start at the right moment.
    /// </summary>
    private void ShowWaitingTime()
    {
        if (IsTimerActive) return;
        TimerLevel = TimerLevel.Normal;
        switch ((TimerKind)TimerKindIndex)
        {
            case TimerKind.CountDown:
                if (TimerText.TryParseLength(TimerLengthText, out var length))
                {
                    TimerReadout = TimerText.Format(length);
                    TimerStatus = "Press Start to count down " + TimerReadout + ".";
                }
                else TimerStatus = "Type a length: 30 for 30 minutes, 1:30 for a minute and a half, or 1:15:00.";
                break;
            case TimerKind.CountDownTo:
                if (TimerText.TryParseClockTime(TimerClockText, out var time))
                {
                    var target = ServiceTimer.NextTime(time, DateTime.Now);
                    TimerReadout = TimerText.Format(target - DateTime.Now > TimeSpan.Zero ? target - DateTime.Now : TimeSpan.Zero, roundUp: true);
                    TimerStatus = $"Press Start to count down to {TimerText.FormatClockTime(time)}{(target.Date > DateTime.Today ? " tomorrow" : "")}.";
                }
                else TimerStatus = "Type a time of day: 9:00, 18:30, 6:30 pm or midnight.";
                break;
            default:
                TimerReadout = TimerText.Format(TimeSpan.Zero);
                TimerStatus = "Press Start to count up from 00:00.";
                break;
        }
    }

    // ------------------------------------------------------------------
    // The buttons
    // ------------------------------------------------------------------

    /// <summary>Starts the timer (or starts it again from the beginning).</summary>
    [RelayCommand]
    private void StartTimer()
    {
        var now = DateTime.Now;
        switch ((TimerKind)TimerKindIndex)
        {
            case TimerKind.CountDown:
                if (!TimerText.TryParseLength(TimerLengthText, out var length))
                {
                    TimerStatus = "Type a length first: 30 for 30 minutes, 1:30 for a minute and a half.";
                    return;
                }
                _serviceTimer.StartCountDown(length, now);
                TimerStatus = $"Counting down {TimerText.Format(length)}. It turns yellow in the last minute, and red when the time is up.";
                break;
            case TimerKind.CountDownTo:
                if (!TimerText.TryParseClockTime(TimerClockText, out var time))
                {
                    TimerStatus = "Type a time of day first: 9:00, 18:30, 6:30 pm or midnight.";
                    return;
                }
                _serviceTimer.StartCountDownTo(time, now);
                TimerStatus = $"Counting down to {_serviceTimer.Target:H:mm}{(_serviceTimer.Target.Date > now.Date ? " tomorrow" : "")}.";
                break;
            default:
                _serviceTimer.StartCountUp(now);
                TimerStatus = "Counting up.";
                break;
        }

        IsTimerActive = true;
        IsTimerPaused = false;
        _timerTick ??= new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, (_, _) => OnTimerTick());
        _timerTick.Start();
        OnTimerTick();
        StatusMessage = "Timer started";
    }

    private bool CanPauseTimer() => IsTimerActive && (TimerKind)TimerKindIndex != TimerKind.CountDownTo;

    /// <summary>Pauses, or carries on. (A countdown to a time of day can't pause: the clock goes on.)</summary>
    [RelayCommand(CanExecute = nameof(CanPauseTimer))]
    private void PauseTimer()
    {
        _serviceTimer.TogglePause(DateTime.Now);
        IsTimerPaused = _serviceTimer.IsPaused;
        TimerStatus = IsTimerPaused ? "Paused. Press Carry on to continue." : "Counting again.";
        OnTimerTick();
    }

    private bool IsTimerStarted() => IsTimerActive;

    /// <summary>Stops the timer and puts it back to the start.</summary>
    [RelayCommand(CanExecute = nameof(IsTimerStarted))]
    private void ResetTimer()
    {
        _serviceTimer.Reset();
        _timerTick?.Stop();
        IsTimerActive = false;
        IsTimerPaused = false;
        ShowWaitingTime();
        StatusMessage = "Timer stopped";
    }

    /// <summary>"+1" or "-1": a minute more or less, while it counts.</summary>
    [RelayCommand(CanExecute = nameof(IsTimerStarted))]
    private void AdjustTimer(string minutes)
    {
        if (!int.TryParse(minutes, out var by)) return;
        _serviceTimer.Adjust(TimeSpan.FromMinutes(by));
        OnTimerTick();
    }

    /// <summary>A quick-length button ("5", "10", "30"…): sets a countdown of that many minutes.</summary>
    [RelayCommand]
    private void SetTimerMinutes(string minutes)
    {
        if (IsTimerActive) return;
        TimerKindIndex = (int)TimerKind.CountDown;
        TimerLengthText = minutes;
    }

    private void OnTimerTick()
    {
        var reading = _serviceTimer.Read(DateTime.Now);
        TimerReadout = reading.Text;
        TimerLevel = reading.Level;
    }
}
