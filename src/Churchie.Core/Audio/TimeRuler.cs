using Churchie.Core.Services;

namespace Churchie.Core.Audio;

/// <summary>
/// The time ruler above the waveform on the Record tab ("0:00   0:30   1:00 …") and the big
/// clock beside the buttons ("00 h 01 m 23 s").
/// </summary>
public static class TimeRuler
{
    // Gaps between labelled ticks that read naturally: seconds, then minutes, then hours.
    private static readonly int[] StepSeconds = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200 };

    /// <summary>
    /// The time between labels, so that labels on a track <paramref name="widthPixels"/> wide
    /// showing <paramref name="visible"/> of sound are at least <paramref name="minPixels"/> apart.
    /// </summary>
    public static TimeSpan Step(TimeSpan visible, double widthPixels, double minPixels = 70)
    {
        if (visible <= TimeSpan.Zero || widthPixels <= 0) return TimeSpan.FromMinutes(1);

        var secondsPerPixel = visible.TotalSeconds / widthPixels;
        foreach (var seconds in StepSeconds)
        {
            if (seconds / secondsPerPixel >= minPixels) return TimeSpan.FromSeconds(seconds);
        }
        return TimeSpan.FromSeconds(StepSeconds[^1]);
    }

    /// <summary>A ruler label: "0:30", "12:00" or "1:00:00".</summary>
    public static string Label(TimeSpan time) => MediaTime.Format(time);

    /// <summary>
    /// How much time the track shows. A finished recording fits the track exactly. One that is
    /// still growing gets room to grow into, rounded to whole minutes (five minutes after the
    /// first ten, a quarter of an hour after the first hour), so the drawing doesn't squeeze
    /// a little more every moment.
    /// </summary>
    public static TimeSpan VisibleLength(TimeSpan duration, bool growing)
    {
        if (!growing) return duration > TimeSpan.Zero ? duration : TimeSpan.FromMinutes(1);

        var step = duration < TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(1)
            : duration < TimeSpan.FromHours(1) ? TimeSpan.FromMinutes(5)
            : TimeSpan.FromMinutes(15);
        // At least a second to spare, so the newest sound is never at the very edge.
        var steps = Math.Ceiling((duration + TimeSpan.FromSeconds(1)).Ticks / (double)step.Ticks);
        return TimeSpan.FromTicks((long)Math.Max(1, steps) * step.Ticks);
    }

    /// <summary>The big clock beside the buttons, e.g. "00 h 01 m 23 s".</summary>
    public static string Clock(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return $"{(int)time.TotalHours:00} h {time.Minutes:00} m {time.Seconds:00} s";
    }
}
