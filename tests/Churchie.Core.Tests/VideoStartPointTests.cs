using Churchie.Core.Models;
using Churchie.Core.Services;
using Xunit;

namespace Churchie.Core.Tests;

public class VideoStartPointTests
{
    private static readonly Slide Video = SlideBuilder.FromMedia("/media/Announcements.mp4", ImageFit.Fit, loopVideo: false, muteVideo: false);

    [Fact]
    public void A_video_moved_on_in_the_preview_goes_live_from_there()
    {
        var live = VideoStartPoint.Apply(Video, "/media/Announcements.mp4", TimeSpan.FromSeconds(80), previewEnded: false);

        Assert.Equal(TimeSpan.FromSeconds(80), live.StartAt);
        Assert.Equal(Video with { StartAt = TimeSpan.FromSeconds(80) }, live); // nothing else changes
    }

    [Fact]
    public void Just_after_the_beginning_counts_as_the_beginning()
    {
        // The preview shows a picture a moment in; that shouldn't skip the first fraction of a second.
        var live = VideoStartPoint.Apply(Video, "/media/Announcements.mp4", TimeSpan.FromSeconds(0.3), previewEnded: false);

        Assert.Equal(TimeSpan.Zero, live.StartAt);
    }

    [Fact]
    public void A_video_played_to_the_end_in_the_preview_starts_from_the_beginning()
    {
        var live = VideoStartPoint.Apply(Video, "/media/Announcements.mp4", TimeSpan.FromMinutes(3), previewEnded: true);

        Assert.Equal(TimeSpan.Zero, live.StartAt);
    }

    [Fact]
    public void A_different_video_in_the_preview_changes_nothing()
    {
        var live = VideoStartPoint.Apply(Video, "/media/Choir.mp4", TimeSpan.FromSeconds(80), previewEnded: false);

        Assert.Equal(TimeSpan.Zero, live.StartAt);
    }

    [Fact]
    public void Nothing_in_the_preview_changes_nothing()
    {
        Assert.Same(Video, VideoStartPoint.Apply(Video, null, TimeSpan.Zero, previewEnded: false));
    }

    [Fact]
    public void Pictures_and_words_are_left_alone()
    {
        var picture = SlideBuilder.FromMedia("/media/Logo.png", ImageFit.Fit, loopVideo: false, muteVideo: false);
        var words = new Slide(SlideKind.Song, "Verse 1", "Amazing grace");

        Assert.Same(picture, VideoStartPoint.Apply(picture, "/media/Logo.png", TimeSpan.FromSeconds(80), previewEnded: false));
        Assert.Same(words, VideoStartPoint.Apply(words, "/media/Announcements.mp4", TimeSpan.FromSeconds(80), previewEnded: false));
    }

    [Fact]
    public void A_slide_starting_later_is_a_different_live_frame()
    {
        // The live screens compare frames to decide whether to change: a new start point must count.
        var theme = SlideTheme.Black();
        var fromStart = new LiveFrame(Video, theme);
        var later = new LiveFrame(Video with { StartAt = TimeSpan.FromSeconds(80) }, theme);

        Assert.False(later.HasSameContentAs(fromStart));
    }
}
