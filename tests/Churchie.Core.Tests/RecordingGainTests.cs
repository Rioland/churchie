using Churchie.Core.Audio;
using Churchie.Core.Models;
using Churchie.Core.Services;
using Xunit;

namespace Churchie.Core.Tests;

public class RecordingGainTests
{
    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(-6, 0.501)]  // about half as loud
    [InlineData(-12, 0.251)] // about a quarter
    [InlineData(-20, 0.1)]
    [InlineData(6, 1.995)]   // about twice as loud
    public void Decibels_become_a_multiplier(double decibels, double expected)
    {
        Assert.Equal(expected, RecordingGain.ToMultiplier(decibels), 3);
    }

    [Fact]
    public void Settings_outside_the_range_are_kept_inside_it()
    {
        Assert.Equal(RecordingGain.MinDecibels, RecordingGain.Clamp(-100));
        Assert.Equal(RecordingGain.MaxDecibels, RecordingGain.Clamp(40));
        Assert.Equal(RecordingGain.DefaultDecibels, RecordingGain.Clamp(double.NaN));
        Assert.Equal(RecordingGain.ToMultiplier(RecordingGain.MinDecibels), RecordingGain.ToMultiplier(-100));
    }

    [Fact]
    public void Turning_down_makes_every_sample_quieter()
    {
        var samples = new[] { 0.9f, -0.8f, 0.1f, 0f };

        RecordingGain.Apply(samples, RecordingGain.ToMultiplier(-6));

        Assert.Equal(0.451, samples[0], 3);
        Assert.Equal(-0.401, samples[1], 3);
        Assert.Equal(0.050, samples[2], 3);
        Assert.Equal(0, samples[3], 3);
    }

    [Fact]
    public void A_loud_microphone_turned_down_stops_lighting_the_clip_box()
    {
        var samples = new[] { 0.97f, -0.95f, 0.6f };
        Assert.True(AudioLevel.IsClipping(AudioLevel.Peak(samples)));

        RecordingGain.Apply(samples, RecordingGain.ToMultiplier(-6));

        Assert.False(AudioLevel.IsClipping(AudioLevel.Peak(samples)));
    }

    [Fact]
    public void Turned_up_too_far_is_clipped_safely_in_the_file()
    {
        var samples = new[] { 0.7f, -0.7f };

        RecordingGain.Apply(samples, RecordingGain.ToMultiplier(12)); // 4 times: 2.8

        Assert.Equal(short.MaxValue, Pcm.ToInt16(samples[0]));
        Assert.Equal(-short.MaxValue, Pcm.ToInt16(samples[1]));
        Assert.True(AudioLevel.IsClipping(AudioLevel.Peak(samples)));
    }

    [Fact]
    public void Zero_decibels_leaves_the_sound_alone()
    {
        var samples = new[] { 0.123456f, -0.654321f };

        RecordingGain.Apply(samples, RecordingGain.ToMultiplier(0));

        Assert.Equal(new[] { 0.123456f, -0.654321f }, samples);
    }

    [Theory]
    [InlineData(0, "0 dB")]
    [InlineData(-6, "−6 dB")]
    [InlineData(-5.6, "−6 dB")]
    [InlineData(3, "+3 dB")]
    [InlineData(-0.4, "0 dB")]
    [InlineData(-99, "−30 dB")]
    public void The_setting_reads_like_a_sound_desk(double decibels, string expected)
    {
        Assert.Equal(expected, RecordingGain.Describe(decibels));
    }

    [Fact]
    public void The_level_is_remembered_in_the_settings_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"churchie-gain-{Guid.NewGuid():N}.json");
        try
        {
            JsonFile.Write(path, new AppSettings { RecordingLevelDecibels = -9 });
            Assert.Equal(-9, JsonFile.Read<AppSettings>(path)!.RecordingLevelDecibels);

            // Settings saved by an older Churchie have no level: the microphone stays as it is.
            File.WriteAllText(path, "{\"recordingFormat\":\"Mp3\"}");
            Assert.Equal(0, JsonFile.Read<AppSettings>(path)!.RecordingLevelDecibels);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
