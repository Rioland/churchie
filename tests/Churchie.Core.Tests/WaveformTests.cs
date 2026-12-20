using Churchie.Core.Audio;

namespace Churchie.Core.Tests;

/// <summary>The waveform drawn on the Record tab, and the time ruler and clock around it.</summary>
public class WaveformTests
{
    [Fact]
    public void Sound_is_cut_into_fifty_slices_a_second()
    {
        var waveform = new Waveform(48000);
        waveform.Add(RecordingFormatTests.Tone(48000, 0.5f));      // one second
        waveform.Add(RecordingFormatTests.Tone(480, 0.5f));        // and half a slice more

        Assert.Equal(50, waveform.SliceCount);
        Assert.Equal(1.01, waveform.Duration.TotalSeconds, 3);
    }

    [Fact]
    public void Quiet_and_loud_parts_show_as_low_and_high_columns()
    {
        var waveform = new Waveform(48000);
        waveform.Add(new float[48000]);                             // a second of silence
        waveform.Add(RecordingFormatTests.Tone(48000, 0.5f));      // then a second at half volume

        var columns = waveform.Columns(4, TimeSpan.FromSeconds(2));

        Assert.Equal(4, columns.Length);
        Assert.Equal(0, columns[0].Peak);
        Assert.Equal(0, columns[1].Peak);
        Assert.Equal(0.5, columns[3].Peak, 2);
        Assert.InRange((double)columns[3].Rms, 0.34, 0.37); // a tone's average loudness is 0.707 of its peak: 0.354
        Assert.True(columns[3].Rms < columns[3].Peak);
    }

    [Fact]
    public void A_recording_still_growing_only_fills_part_of_the_track()
    {
        var waveform = new Waveform(44100);
        waveform.Add(RecordingFormatTests.Tone(44100 * 15, 0.3f, 44100)); // 15 seconds

        // The track shows a whole minute, 600 pixels wide: a quarter of it has sound.
        var columns = waveform.Columns(600, TimeSpan.FromMinutes(1));

        Assert.Equal(150, columns.Length);
        Assert.All(columns, c => Assert.InRange((double)c.Peak, 0.29, 0.31));
    }

    [Fact]
    public void Zoomed_in_columns_share_a_slice()
    {
        var waveform = new Waveform(48000);
        waveform.Add(RecordingFormatTests.Tone(4800, 0.5f)); // a tenth of a second: 5 slices

        var columns = waveform.Columns(100, TimeSpan.FromSeconds(0.1));

        Assert.Equal(100, columns.Length);
        Assert.All(columns, c => Assert.True(c.Peak > 0.4));
    }

    [Fact]
    public void Nothing_recorded_draws_nothing()
    {
        var waveform = new Waveform(48000);

        Assert.Empty(waveform.Columns(500, TimeSpan.FromMinutes(1)));
        Assert.Empty(waveform.Columns(0, TimeSpan.FromMinutes(1)));
        Assert.Equal(TimeSpan.Zero, waveform.Duration);
    }

    [Fact]
    public void Stereo_counts_the_louder_side()
    {
        var waveform = new Waveform(48000);
        var stereo = new short[2 * 960]; // one slice
        for (var i = 0; i < 960; i++)
        {
            stereo[2 * i] = 1000;       // left: quiet
            stereo[2 * i + 1] = -16384; // right: half volume
        }
        waveform.Add(stereo, channels: 2);

        Assert.Equal(1, waveform.SliceCount);
        Assert.Equal(0.5, waveform.Columns(1, TimeSpan.FromSeconds(0.02))[0].Peak, 3);
    }

    [Theory]
    [InlineData(".wav")]
    [InlineData(".flac")]
    public void A_saved_recording_gives_the_same_shape(string extension)
    {
        var folder = Directory.CreateTempSubdirectory("churchie-wave").FullName;
        try
        {
            var path = Path.Combine(folder, "Sermon" + extension);
            var format = extension == ".wav" ? RecordingFormat.Wav : RecordingFormat.Flac;
            using (var writer = RecordingFormats.CreateWriter(format, path, 48000, (_, _, _) => throw new InvalidOperationException()))
            {
                writer.Write(new float[48000]);
                writer.Write(RecordingFormatTests.Tone(48000, 0.5f));
            }

            var waveform = Waveform.FromFile(path, _ => throw new InvalidOperationException("Not an MP3"));

            Assert.Equal(2.0, waveform.Duration.TotalSeconds, 2);
            var columns = waveform.Columns(2, TimeSpan.FromSeconds(2));
            Assert.Equal(0, columns[0].Peak);
            Assert.Equal(0.5, columns[1].Peak, 2);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void An_mp3_is_read_through_the_decoder()
    {
        var waveform = Waveform.FromFile("Sermon.mp3", path => new FakeMp3Decoder(sampleRate: 44100, channels: 2, seconds: 3));

        Assert.Equal(44100, waveform.SampleRate);
        Assert.Equal(3.0, waveform.Duration.TotalSeconds, 2);
        Assert.Equal(0.25, waveform.Columns(10, TimeSpan.FromSeconds(3))[5].Peak, 2);
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Waveform.FromFile("Long sermon.mp3", _ => new FakeMp3Decoder(48000, 1, seconds: 3600), cancel.Token));
    }

    [Theory]
    [InlineData(60, 600, 10)]      // a minute across 600 pixels: a label every 10 seconds
    [InlineData(3600, 600, 600)]   // an hour: every 10 minutes
    [InlineData(5, 800, 1)]        // five seconds: every second
    [InlineData(3 * 3600, 900, 900)] // three hours: every quarter of an hour
    public void Ruler_labels_are_spaced_so_they_can_be_read(int visibleSeconds, double width, int expectedStep)
    {
        var step = TimeRuler.Step(TimeSpan.FromSeconds(visibleSeconds), width);

        Assert.Equal(TimeSpan.FromSeconds(expectedStep), step);
        Assert.True(step.TotalSeconds / visibleSeconds * width >= 70); // at least 70 pixels apart
    }

    [Theory]
    [InlineData(0, true, 60)]        // just started: a minute of room
    [InlineData(59.5, true, 120)]    // nearly a minute: room for the next one
    [InlineData(9 * 60 + 30, true, 600)]
    [InlineData(12 * 60, true, 15 * 60)] // after ten minutes the room grows five minutes at a time
    [InlineData(61 * 60, true, 75 * 60)] // after an hour, a quarter of an hour at a time
    [InlineData(83, false, 83)]      // a finished recording fits the track exactly
    public void The_track_shows_the_recording_with_room_to_grow(double seconds, bool growing, double expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), TimeRuler.VisibleLength(TimeSpan.FromSeconds(seconds), growing));
    }

    [Theory]
    [InlineData(0, "00 h 00 m 00 s")]
    [InlineData(83, "00 h 01 m 23 s")]
    [InlineData(3 * 3600 + 7 * 60 + 9, "03 h 07 m 09 s")]
    [InlineData(-5, "00 h 00 m 00 s")]
    public void The_big_clock_reads_hours_minutes_seconds(int seconds, string expected)
    {
        Assert.Equal(expected, TimeRuler.Clock(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Ruler_labels_read_like_a_player()
    {
        Assert.Equal("0:30", TimeRuler.Label(TimeSpan.FromSeconds(30)));
        Assert.Equal("1:00:00", TimeRuler.Label(TimeSpan.FromHours(1)));
    }

    /// <summary>A pretend MP3 decoder that "decodes" a steady quarter-volume buzz.</summary>
    private sealed class FakeMp3Decoder : IMp3Decoder
    {
        private long _left;

        public FakeMp3Decoder(int sampleRate, int channels, int seconds)
        {
            SampleRate = sampleRate;
            Channels = channels;
            _left = (long)sampleRate * seconds;
        }

        public int SampleRate { get; }
        public int Channels { get; }

        public int Decode(short[] left, short[] right)
        {
            var count = (int)Math.Min(1152, _left);
            for (var i = 0; i < count; i++)
            {
                left[i] = (short)(i % 2 == 0 ? 8192 : -8192);
                right[i] = (short)(i % 2 == 0 ? -4096 : 4096);
            }
            _left -= count;
            return count;
        }

        public void Dispose() { }
    }
}
