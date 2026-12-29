namespace Churchie.Core.Services;

/// <summary>The three kinds of timer on the Timer tab.</summary>
public enum TimerKind
{
    /// <summary>Counts down a length of time, e.g. 30 minutes for the sermon.</summary>
    CountDown,

    /// <summary>Counts down to a time of day, e.g. until the service starts at 9:00, or to midnight at a crossover service.</summary>
    CountDownTo,

    /// <summary>Counts up from zero: how long someone has been speaking.</summary>
    CountUp,
}

/// <summary>How the timer looks right now.</summary>
public enum TimerLevel
{
    /// <summary>Plenty of time left (and always for a count up).</summary>
    Normal,

    /// <summary>The last minute (or the last fifth of a short timer): shown in amber.</summary>
    Warning,

    /// <summary>Past zero: shown in red, counting how far over, e.g. "+02:15".</summary>
    Over,
}

/// <summary>What the timer shows at one moment: the time, how it should look, and the text, e.g. "29:59" or "+02:15".</summary>
public readonly record struct TimerReading(TimeSpan Time, TimerLevel Level, string Text);

/// <summary>
/// The service timer: counts down a length, counts down to a time of day, or counts up.
/// When a countdown reaches zero it keeps going, in red, to show how far over time it is.
///
/// It never reads the clock itself: every method is given "now", so the tests can say
/// exactly what time it is. The app calls <see cref="Read"/> a few times a second.
/// </summary>
public sealed class ServiceTimer
{
    private TimeSpan _elapsedBeforePause; // time counted in earlier runs, before the last pause
    private DateTime? _runningSince;      // when the current run started; null when stopped or paused

    public TimerKind Kind { get; private set; } = TimerKind.CountDown;

    /// <summary>For <see cref="TimerKind.CountDown"/>: how long it counts down from.</summary>
    public TimeSpan Length { get; private set; } = TimeSpan.FromMinutes(5);

    /// <summary>For <see cref="TimerKind.CountDownTo"/>: the moment it counts down to.</summary>
    public DateTime Target { get; private set; }

    /// <summary>True while it is counting (not paused, not reset).</summary>
    public bool IsRunning => _runningSince is not null;

    /// <summary>True when it was started and then paused.</summary>
    public bool IsPaused => _runningSince is null && _elapsedBeforePause > TimeSpan.Zero;

    /// <summary>Started (running or paused), as opposed to reset and waiting.</summary>
    public bool IsActive => IsRunning || IsPaused;

    /// <summary>Counts down <paramref name="length"/> from now.</summary>
    public void StartCountDown(TimeSpan length, DateTime now)
    {
        if (length <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(length), "A countdown needs a length.");
        Kind = TimerKind.CountDown;
        Length = length;
        Begin(now);
    }

    /// <summary>
    /// Counts down to <paramref name="timeOfDay"/> (e.g. 9:00 or 0:00). See <see cref="NextTime"/>
    /// for which day that means.
    /// </summary>
    public void StartCountDownTo(TimeSpan timeOfDay, DateTime now)
    {
        Kind = TimerKind.CountDownTo;
        Target = NextTime(timeOfDay, now);
        Begin(now);
    }

    /// <summary>Counts up from zero.</summary>
    public void StartCountUp(DateTime now)
    {
        Kind = TimerKind.CountUp;
        Begin(now);
    }

    private void Begin(DateTime now)
    {
        _elapsedBeforePause = TimeSpan.Zero;
        _runningSince = now;
    }

    /// <summary>
    /// Pauses, or carries on after a pause. A countdown to a time of day can't be paused:
    /// the clock doesn't stop for anyone.
    /// </summary>
    public void TogglePause(DateTime now)
    {
        if (Kind == TimerKind.CountDownTo) return;
        if (_runningSince is { } since)
        {
            _elapsedBeforePause += now - since;
            _runningSince = null;
        }
        else if (IsPaused)
        {
            _runningSince = now;
        }
    }

    /// <summary>Stops and goes back to the start.</summary>
    public void Reset()
    {
        _elapsedBeforePause = TimeSpan.Zero;
        _runningSince = null;
    }

    /// <summary>
    /// Gives more (or less) time: "+1 min" while a countdown runs makes it end a minute later.
    /// For a count up, it adds to the time counted so far.
    /// </summary>
    public void Adjust(TimeSpan by)
    {
        switch (Kind)
        {
            case TimerKind.CountDown:
                Length = Length + by > TimeSpan.Zero ? Length + by : TimeSpan.FromSeconds(1);
                break;
            case TimerKind.CountDownTo:
                Target += by;
                break;
            case TimerKind.CountUp:
                _elapsedBeforePause = _elapsedBeforePause + by > TimeSpan.Zero ? _elapsedBeforePause + by : TimeSpan.Zero;
                break;
        }
    }

    /// <summary>How long it has been counting (not including pauses).</summary>
    public TimeSpan Elapsed(DateTime now) =>
        _elapsedBeforePause + (_runningSince is { } since ? now - since : TimeSpan.Zero);

    /// <summary>What to show at <paramref name="now"/>.</summary>
    public TimerReading Read(DateTime now)
    {
        if (Kind == TimerKind.CountUp)
        {
            var counted = Elapsed(now);
            return new TimerReading(counted, TimerLevel.Normal, TimerText.Format(counted));
        }

        var left = Kind == TimerKind.CountDown
            ? (IsActive ? Length - Elapsed(now) : Length)
            : Target - now;
        // A tiny bit left still shows as a whole second ("00:01"), so "00:00" appears exactly at zero.
        if (left > TimeSpan.Zero)
        {
            var level = left <= WarningTime() ? TimerLevel.Warning : TimerLevel.Normal;
            return new TimerReading(left, level, TimerText.Format(left, roundUp: true));
        }

        var over = -left;
        // On the dot it reads "00:00"; then "+00:01", "+00:02"... in red.
        if (over < TimeSpan.FromSeconds(1)) return new TimerReading(TimeSpan.Zero, TimerLevel.Over, TimerText.Format(TimeSpan.Zero));
        return new TimerReading(over, TimerLevel.Over, "+" + TimerText.Format(over));
    }

    /// <summary>
    /// When the warning colour starts: the last minute, or the last fifth of a short countdown
    /// (12 seconds of a one-minute timer), so a short timer isn't amber nearly all the time.
    /// </summary>
    private TimeSpan WarningTime()
    {
        if (Kind == TimerKind.CountDownTo) return TimeSpan.FromMinutes(1);
        return TimeSpan.FromSeconds(Math.Min(60, Length.TotalSeconds / 5));
    }

    /// <summary>
    /// The moment a "count down to" time means. Usually today; but if that time was more
    /// than six hours ago, tomorrow. So at 23:00, "0:00" means the coming midnight (a
    /// crossover service), while "9:00" set at 9:05 means this morning: the service is
    /// running late, and the timer shows it in red.
    /// </summary>
    public static DateTime NextTime(TimeSpan timeOfDay, DateTime now)
    {
        var today = now.Date + timeOfDay;
        return today < now - TimeSpan.FromHours(6) ? today.AddDays(1) : today;
    }
}
