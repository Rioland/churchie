using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.Core.Tests;

/// <summary>The volume and mute for videos on the Live screens.</summary>
public class VideoSoundTests
{
    [Theory]
    [InlineData(70, false, 70)]
    [InlineData(70, true, 0)]     // muted: silent, whatever the level
    [InlineData(150, false, 100)] // never louder than the video itself
    [InlineData(-5, false, 0)]
    public void The_player_gets_the_level_or_silence_when_muted(int level, bool muted, int expected) =>
        Assert.Equal(expected, VideoSoundLevel.Effective(level, muted));

    [Fact]
    public void The_label_next_to_the_volume_bar_reads_simply()
    {
        Assert.Equal("70%", VideoSoundLevel.Describe(70, muted: false));
        Assert.Equal("Muted", VideoSoundLevel.Describe(70, muted: true));
        Assert.Equal("100%", VideoSoundLevel.Describe(250, muted: false));
    }

    [Fact]
    public void Volume_is_remembered_and_starts_at_full_for_old_settings_files()
    {
        Assert.Equal(100, new AppSettings().VideoVolume);

        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{ \"loopVideos\": true }"); // a settings file from before there was a volume
            Assert.Equal(100, SettingsStore.Load(path).VideoVolume);

            var settings = new AppSettings { VideoVolume = 40 };
            SettingsStore.Save(path, settings);
            Assert.Equal(40, SettingsStore.Load(path).VideoVolume);
        }
        finally { File.Delete(path); }
    }
}
