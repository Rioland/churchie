using System.Globalization;
using System.Text.RegularExpressions;

namespace Churchie.Core.Services;

/// <summary>
/// Writing and reading the times on the Timer tab: "05:00" or "1:02:03" on screen, and what
/// the operator types ("30" for 30 minutes, "9:00" or "9pm" for a time of day).
/// </summary>
public static class TimerText
{
    /// <summary>
    /// "05:00" under an hour, "1:02:03" from an hour. <paramref name="roundUp"/> shows a part
    /// second as a whole one, which is what a countdown needs (it reads "00:01" until it reaches zero).
    /// </summary>
    public static string Format(TimeSpan time, bool roundUp = false)
    {
        if (time < TimeSpan.Zero) time = -time;
        var seconds = roundUp ? (long)Math.Ceiling(time.TotalSeconds - 1e-9) : (long)Math.Floor(time.TotalSeconds + 1e-9);
        var hours = seconds / 3600;
        var minutes = seconds / 60 % 60;
        var secs = seconds % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{secs:00}" : $"{minutes:00}:{secs:00}";
    }

    /// <summary>
    /// Reads a length the operator typed: "30" (minutes), "1:30" (minutes and seconds) or
    /// "1:30:00" (hours, minutes and seconds). "30 min", "45m" and "90s" work too.
    /// </summary>
    public static bool TryParseLength(string? text, out TimeSpan length)
    {
        length = TimeSpan.Zero;
        var s = (text ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) return false;

        var unit = Regex.Match(s, @"^(\d+(?:[.,]\d+)?)\s*(s|sec|secs|seconds?|m|min|mins|minutes?|h|hr|hrs|hours?)?$");
        if (unit.Success)
        {
            var number = double.Parse(unit.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            var u = unit.Groups[2].Value;
            length = u.StartsWith('s') ? TimeSpan.FromSeconds(number)
                : u.StartsWith('h') ? TimeSpan.FromHours(number)
                : TimeSpan.FromMinutes(number); // a plain number means minutes
            return length > TimeSpan.Zero && length < TimeSpan.FromDays(1);
        }

        var parts = s.Split(':');
        if (parts.Length is < 2 or > 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsDigit))) return false;
        var n = parts.Select(int.Parse).ToArray();
        if (n.Skip(1).Any(v => v > 59)) return false;
        length = parts.Length == 2
            ? new TimeSpan(0, n[0], n[1])        // mm:ss
            : new TimeSpan(n[0], n[1], n[2]);    // h:mm:ss
        return length > TimeSpan.Zero && length < TimeSpan.FromDays(1);
    }

    /// <summary>
    /// Reads a time of day: "9:00", "09:30", "18:30", "9:30 pm", "9pm", "12am", "0:00",
    /// "midnight" or "noon". Gives the time after midnight, e.g. 18:30 for "6:30 pm".
    /// </summary>
    public static bool TryParseClockTime(string? text, out TimeSpan timeOfDay)
    {
        timeOfDay = TimeSpan.Zero;
        var s = (text ?? "").Trim().ToLowerInvariant().Replace(".", "");
        if (s == "midnight") return true;
        if (s == "noon" || s == "midday") { timeOfDay = TimeSpan.FromHours(12); return true; }

        var m = Regex.Match(s, @"^(\d{1,2})(?:[:h](\d{2}))?\s*(am|pm|a|p)?$");
        if (!m.Success) return false;
        var hour = int.Parse(m.Groups[1].Value);
        var minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        var half = m.Groups[3].Value;
        if (minute > 59) return false;
        if (!m.Groups[2].Success && half.Length == 0) return false; // "9" alone could be a length; ask for "9:00"

        if (half.Length > 0)
        {
            if (hour is < 1 or > 12) return false;
            hour %= 12;                       // 12 am is midnight, 12 pm is noon
            if (half.StartsWith('p')) hour += 12;
        }
        else if (hour > 23) return false;

        timeOfDay = new TimeSpan(hour, minute, 0);
        return true;
    }

    /// <summary>A time of day for showing back to the operator, e.g. "9:00" or "18:30".</summary>
    public static string FormatClockTime(TimeSpan timeOfDay) => $"{(int)timeOfDay.TotalHours % 24}:{timeOfDay.Minutes:00}";
}
