using Churchie.Core.Services;

namespace Churchie.Core.Tests;

/// <summary>The service timer: countdowns, counting up, pauses, and going over time.</summary>
public class ServiceTimerTests
{
    private static readonly DateTime Start = new(2026, 12, 31, 10, 0, 0);
    private static DateTime At(double seconds) => Start.AddSeconds(seconds);

    [Fact]
    public void A_thirty_minute_countdown_starts_at_30_00_and_ticks_down()
    {
        var timer = new ServiceTimer();
        timer.StartCountDown(TimeSpan.FromMinutes(30), Start);

        Assert.Equal("30:00", timer.Read(At(0)).Text);
        Assert.Equal("30:00", timer.Read(At(0.4)).Text); // a part second still shows the whole one
        Assert.Equal("29:59", timer.Read(At(1)).Text);
        Assert.Equal("10:00", timer.Read(At(20 * 60)).Text);
        Assert.Equal(TimerLevel.Normal, timer.Read(At(20 * 60)).Level);
    }

    [Fact]
    public void The_last_minute_is_amber_and_going_over_counts_on_in_red()
    {
        var timer = new ServiceTimer();
        timer.StartCountDown(TimeSpan.FromMinutes(30), Start);

        Assert.Equal(TimerLevel.Normal, timer.Read(At(29 * 60 - 1)).Level);
        Assert.Equal(TimerLevel.Warning, timer.Read(At(29 * 60)).Level);
        Assert.Equal("00:01", timer.Read(At(30 * 60 - 0.5)).Text);

        var zero = timer.Read(At(30 * 60));
        Assert.Equal(("00:00", TimerLevel.Over), (zero.Text, zero.Level));

        var over = timer.Read(At(32 * 60 + 15));
        Assert.Equal(("+02:15", TimerLevel.Over), (over.Text, over.Level));
    }

    [Fact]
    public void A_short_countdown_is_only_amber_for_its_last_fifth()
    {
        var timer = new ServiceTimer();
        timer.StartCountDown(TimeSpan.FromMinutes(1), Start);

        Assert.Equal(TimerLevel.Normal, timer.Read(At(47)).Level);
        Assert.Equal(TimerLevel.Warning, timer.Read(At(48)).Level); // 12 seconds left
    }

    [Fact]
    public void Pausing_stops_the_clock_and_carrying_on_starts_it_again()
    {
        var timer = new ServiceTimer();
        timer.StartCountDown(TimeSpan.FromMinutes(10), Start);

        timer.TogglePause(At(60));               // a minute in
        Assert.True(timer.IsPaused);
        Assert.Equal("09:00", timer.Read(At(500)).Text);

        timer.TogglePause(At(600));              // carry on ten minutes later
        Assert.True(timer.IsRunning);
        Assert.Equal("08:30", timer.Read(At(630)).Text);
    }

    [Fact]
    public void Plus_one_minute_gives_more_time_and_minus_takes_it_away()
    {
        var timer = new ServiceTimer();
        timer.StartCountDown(TimeSpan.FromMinutes(5), Start);

        timer.Adjust(TimeSpan.FromMinutes(1));
        Assert.Equal("06:00", timer.Read(At(0)).Text);

        timer.Adjust(TimeSpan.FromMinutes(-2));
        Assert.Equal("04:00", timer.Read(At(0)).Text);

        timer.Adjust(TimeSpan.FromMinutes(-10)); // can't go below nothing
        Assert.Equal(TimeSpan.FromSeconds(1), timer.Length);
    }

    [Fact]
    public void Before_it_starts_a_countdown_shows_its_full_length()
    {
        var timer = new ServiceTimer();
        timer.StartCountDown(TimeSpan.FromMinutes(45), Start);
        timer.Reset();

        Assert.False(timer.IsActive);
        Assert.Equal("45:00", timer.Read(At(300)).Text);
    }

    [Fact]
    public void Counting_up_shows_how_long_it_has_been()
    {
        var timer = new ServiceTimer();
        timer.StartCountUp(Start);

        Assert.Equal("00:00", timer.Read(At(0.9)).Text);
        Assert.Equal("12:34", timer.Read(At(12 * 60 + 34)).Text);
        Assert.Equal("1:00:05", timer.Read(At(3605)).Text);
        Assert.Equal(TimerLevel.Normal, timer.Read(At(99999)).Level); // never "over"
    }

    [Fact]
    public void Counting_down_to_a_time_of_day()
    {
        var timer = new ServiceTimer();
        timer.StartCountDownTo(new TimeSpan(10, 30, 0), Start); // at 10:00, until 10:30

        Assert.Equal("30:00", timer.Read(At(0)).Text);
        Assert.Equal(TimerLevel.Warning, timer.Read(At(29 * 60 + 30)).Level);
        Assert.Equal("+00:05", timer.Read(At(30 * 60 + 5)).Text);
    }

    [Fact]
    public void A_countdown_to_a_time_of_day_cant_be_paused()
    {
        var timer = new ServiceTimer();
        timer.StartCountDownTo(new TimeSpan(10, 30, 0), Start);

        timer.TogglePause(At(60));

        Assert.True(timer.IsRunning);
        Assert.Equal("28:00", timer.Read(At(120)).Text);
    }

    [Fact]
    public void A_crossover_countdown_to_midnight_means_the_coming_midnight()
    {
        var evening = new DateTime(2026, 12, 31, 23, 0, 0);
        var timer = new ServiceTimer();
        timer.StartCountDownTo(TimeSpan.Zero, evening);

        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0), timer.Target);
        Assert.Equal("1:00:00", timer.Read(evening).Text);
        Assert.Equal("00:10", timer.Read(evening.AddSeconds(3590)).Text);
    }

    [Theory]
    [InlineData(9, 5, 9, 0, 0)]    // 9:00 set at 9:05: this morning, so the service shows as late
    [InlineData(8, 50, 9, 0, 0)]   // 9:00 set at 8:50: today
    [InlineData(23, 0, 0, 0, 1)]   // midnight set at 23:00: tomorrow's start
    [InlineData(18, 0, 9, 0, 1)]   // 9:00 set at 18:00: tomorrow morning
    public void Which_day_a_time_means(int nowHour, int nowMinute, int hour, int minute, int daysLater)
    {
        var now = new DateTime(2026, 12, 20, nowHour, nowMinute, 0);

        var target = ServiceTimer.NextTime(new TimeSpan(hour, minute, 0), now);

        Assert.Equal(now.Date.AddDays(daysLater) + new TimeSpan(hour, minute, 0), target);
    }

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(59.9, "00:59")]
    [InlineData(300, "05:00")]
    [InlineData(3723, "1:02:03")]
    [InlineData(36000, "10:00:00")]
    public void Times_are_written_like_a_clock(double seconds, string expected)
    {
        Assert.Equal(expected, TimerText.Format(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData("30", 30 * 60)]
    [InlineData("5", 5 * 60)]
    [InlineData("1.5", 90)]
    [InlineData("45 min", 45 * 60)]
    [InlineData("90s", 90)]
    [InlineData("2h", 7200)]
    [InlineData("1:30", 90)]          // minutes and seconds
    [InlineData("1:30:00", 5400)]     // hours, minutes and seconds
    public void Lengths_can_be_typed_several_ways(string text, int seconds)
    {
        Assert.True(TimerText.TryParseLength(text, out var length));
        Assert.Equal(TimeSpan.FromSeconds(seconds), length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("1:75")]
    [InlineData("-5")]
    public void Nonsense_lengths_are_refused(string text)
    {
        Assert.False(TimerText.TryParseLength(text, out _));
    }

    [Theory]
    [InlineData("9:00", 9, 0)]
    [InlineData("09:30", 9, 30)]
    [InlineData("18:30", 18, 30)]
    [InlineData("6:30 pm", 18, 30)]
    [InlineData("6:30PM", 18, 30)]
    [InlineData("9pm", 21, 0)]
    [InlineData("9 a.m.", 9, 0)]
    [InlineData("12am", 0, 0)]
    [InlineData("12 pm", 12, 0)]
    [InlineData("0:00", 0, 0)]
    [InlineData("midnight", 0, 0)]
    [InlineData("noon", 12, 0)]
    public void Times_of_day_can_be_typed_several_ways(string text, int hour, int minute)
    {
        Assert.True(TimerText.TryParseClockTime(text, out var time));
        Assert.Equal(new TimeSpan(hour, minute, 0), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("9")]       // could be a length: ask for 9:00
    [InlineData("25:00")]
    [InlineData("9:61")]
    [InlineData("13pm")]
    [InlineData("soon")]
    public void Nonsense_times_are_refused(string text)
    {
        Assert.False(TimerText.TryParseClockTime(text, out _));
    }

    [Fact]
    public void Times_of_day_are_shown_back_plainly()
    {
        Assert.Equal("9:00", TimerText.FormatClockTime(new TimeSpan(9, 0, 0)));
        Assert.Equal("0:00", TimerText.FormatClockTime(TimeSpan.Zero));
        Assert.Equal("18:30", TimerText.FormatClockTime(new TimeSpan(18, 30, 0)));
    }

    [Fact]
    public void The_timer_tab_remembers_its_last_choices()
    {
        var folder = Directory.CreateTempSubdirectory("churchie-timer").FullName;
        try
        {
            var path = Path.Combine(folder, "settings.json");
            Assert.Equal(TimeSpan.FromMinutes(30), new Models.AppSettings().TimerLength); // a sermon, to start with

            SettingsStore.Save(path, new Models.AppSettings
            {
                TimerKind = TimerKind.CountDownTo, TimerClockTime = TimeSpan.Zero, TimerLabel = "Happy New Year in",
                TimerLength = TimeSpan.FromMinutes(45), TimerCorner = Models.TimerCorner.BottomLeft,
            });
            var again = SettingsStore.Load(path);

            Assert.Equal(TimerKind.CountDownTo, again.TimerKind);
            Assert.Equal(TimeSpan.Zero, again.TimerClockTime);
            Assert.Equal("Happy New Year in", again.TimerLabel);
            Assert.Equal(TimeSpan.FromMinutes(45), again.TimerLength);
            Assert.Equal(Models.TimerCorner.BottomLeft, again.TimerCorner);
        }
        finally { Directory.Delete(folder, true); }
    }
}
