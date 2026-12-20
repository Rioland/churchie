using Churchie.Core.Bible;
using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.Core.Tests;

/// <summary>What the schedule list shows for each item: a small picture of its first slide and its first line of words.</summary>
public class ScheduleSummaryTests
{
    private static readonly Lazy<SlideFactory> Factory = new(() =>
    {
        var bibles = new BibleLibrary();
        bibles.Add(BibleLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "kjv.json.gz")));
        return new SlideFactory(bibles, _ => null);
    });

    private static IReadOnlyList<Slide> SlidesFor(ScheduleItem item) => Factory.Value.Build(item, new AppSettings());

    [Fact]
    public void A_song_shows_its_first_slide_and_first_line()
    {
        var song = new Song
        {
            Title = "Amazing Grace",
            Sections = SongParser.Parse("Verse 1\nAmazing grace! How sweet the sound\nThat saved a wretch like me\n\nChorus\nMy chains are gone"),
        };
        var slides = SlidesFor(ScheduleItem.ForSong(song));

        Assert.Equal("Amazing grace! How sweet the sound", ScheduleSummary.FirstLine(slides));
        Assert.Equal(SlideKind.Song, ScheduleSummary.FirstSlide(slides)!.Kind);
        Assert.Contains("That saved a wretch like me", ScheduleSummary.FirstSlide(slides)!.Text);
    }

    [Fact]
    public void A_bible_passage_shows_its_first_verse_like_a_song()
    {
        var slides = SlidesFor(ScheduleItem.ForScripture("KJV", "John 3:16-17"));

        var first = ScheduleSummary.FirstSlide(slides)!;
        Assert.Equal(SlideKind.Scripture, first.Kind);
        Assert.Equal("John 3:16 (KJV)", first.Footer);
        Assert.StartsWith("16 For God so loved the world", ScheduleSummary.FirstLine(slides));
    }

    [Fact]
    public void Text_slides_show_their_first_line()
    {
        var slides = SlidesFor(ScheduleItem.ForText("Notices", "\n\n  Welcome to church!  \nPlease switch off your phone\n\nOffering"));

        Assert.Equal("Welcome to church!", ScheduleSummary.FirstLine(slides));
    }

    [Theory]
    [InlineData("/media/Baptism.jpg", SlideKind.Image)]
    [InlineData("/media/Countdown.mp4", SlideKind.Video)]
    [InlineData("/media/Welcome.gif", SlideKind.Image)]
    public void Pictures_and_videos_show_themselves_and_have_no_words(string path, SlideKind kind)
    {
        var slides = SlidesFor(ScheduleItem.ForMedia(path));

        var first = ScheduleSummary.FirstSlide(slides)!;
        Assert.Equal(kind, first.Kind);
        Assert.Equal(path, first.MediaPath);
        Assert.Equal("", ScheduleSummary.FirstLine(slides));
    }

    [Fact]
    public void Nothing_to_show_gives_no_picture_and_no_words()
    {
        var none = Array.Empty<Slide>();

        Assert.Null(ScheduleSummary.FirstSlide(none));
        Assert.Equal("", ScheduleSummary.FirstLine(none));
    }

    [Theory]
    [InlineData("Jesus\tloves   me,\r\nthis I know", "Jesus loves me,")]
    [InlineData("\r\n   \r\nO come, all ye faithful", "O come, all ye faithful")]
    [InlineData("   ", "")]
    public void The_first_line_is_tidied_for_the_list(string text, string expected)
    {
        var slides = new[] { new Slide(SlideKind.Text, "Slide 1", text) };

        Assert.Equal(expected, ScheduleSummary.FirstLine(slides));
    }
}
