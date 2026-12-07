using System.Text;
using Churchie.Core.Bible;
using Churchie.Core.Services;

namespace Churchie.Core.Tests;

/// <summary>
/// The Catholic Yoruba Bible (Bíbélì Mímọ́ Àtọ̀ka), with the deuterocanonical books, and the
/// book names and slides that go with them.
/// </summary>
public class AtokaBibleTests
{
    private static readonly Lazy<BibleLibrary> Library = new(() =>
    {
        var lib = new BibleLibrary();
        foreach (var file in new[] { "kjv.json.gz", "yo-atoka.json.gz" })
            lib.Add(BibleLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, file)));
        return lib;
    });

    private static BibleTranslation Atoka => Library.Value.Find("ATOKA")!;

    [Fact]
    public void Has_73_books_in_the_order_of_a_catholic_bible()
    {
        Assert.Equal(73, Atoka.Books.Count);
        Assert.Equal("yo", Atoka.Language);
        // ... Ezra, Nehemiah, Tobit, Judith, Esther, 1 and 2 Maccabees, Job ...
        Assert.Equal(new[] { 15, 16, 69, 67, 17, 72, 73, 18 }, Atoka.Books.Skip(14).Take(8).Select(b => b.Number));
        Assert.Equal("Tóbíásì", Atoka.GetBook(69)!.Name);
        Assert.Contains("Fagun", Atoka.Copyright);
        Assert.Contains("permission", Atoka.Copyright);
    }

    [Theory]
    [InlineData("Jòhánù 3:16", "Jòhánù 3:16")]          // Yoruba name
    [InlineData("John 3:16", "Jòhánù 3:16")]            // English name
    [InlineData("Tobit 1:1", "Tóbíásì 1:1")]
    [InlineData("Tóbíásì 1:1", "Tóbíásì 1:1")]
    [InlineData("Sir 1:1", "Eklesiástíkù (Sírà) 1:1")]
    [InlineData("Ecclesiasticus 1:1", "Eklesiástíkù (Sírà) 1:1")]
    [InlineData("Wisdom 7:1", "Ìwé Ọgbọ́n 7:1")]
    [InlineData("1 Macc 1:1", "1 Makabéè 1:1")]
    [InlineData("Judith 1:1", "Júdítì 1:1")]
    [InlineData("Baruch 6:1", "Bárúkù 6:1")]
    public void Finds_verses_by_yoruba_or_english_names(string typed, string title)
    {
        var passage = Library.Value.Lookup("ATOKA", typed, out var error);

        Assert.Null(error);
        Assert.Equal(title, passage!.Title);
        Assert.False(string.IsNullOrWhiteSpace(passage.Verses.Single().Text));
    }

    [Fact]
    public void Psalm_23_starts_with_its_title_like_the_jerusalem_bible()
    {
        var passage = Library.Value.Lookup("ATOKA", "Psalm 23", out _)!;

        Assert.Equal(6, passage.Verses.Count);
        Assert.StartsWith("Orin Dáfídì. Yáhwè ni olùṣọ́ àgùntàn mi", passage.Verses[0].Text);
    }

    [Fact]
    public void Daniel_has_the_song_of_the_three_young_men_susanna_and_bel()
    {
        var daniel = Atoka.GetBook(27)!;

        Assert.Equal(14, daniel.ChapterCount);
        Assert.Equal(100, daniel.VerseCount(3)); // 3:24-90 are the prayer and the song
        Assert.Contains("Asaŕásì dìde láti gbàdúrà", Library.Value.Lookup("ATOKA", "Daniel 3:25", out _)!.Verses[0].Text);
    }

    [Fact]
    public void Protestant_bibles_say_they_do_not_have_these_books()
    {
        Assert.Null(Library.Value.Lookup("KJV", "Tobit 1", out var error));
        Assert.Equal("Tobit is not in KJV", error);
    }

    [Fact]
    public void A_chapter_missing_from_the_source_says_so()
    {
        // Job21.txt in the source holds a second copy of Job 22, so chapter 21 was left empty.
        Assert.Null(Library.Value.Lookup("ATOKA", "Job 21", out var error));
        Assert.Contains("not included", error);
        Assert.NotNull(Library.Value.Lookup("ATOKA", "Job 22:1", out _));
    }

    [Fact]
    public void The_long_additions_to_esther_get_one_slide_per_part()
    {
        var passage = Library.Value.Lookup("ATOKA", "Esther 4:17", out _)!;

        var slides = SlideBuilder.FromPassage(passage);

        Assert.True(slides.Count > 10);
        Assert.Equal(new[] { "4:17", "4:17 (2)" }, slides.Take(2).Select(s => s.Label));
        Assert.StartsWith("17 ", slides[0].Text);
        Assert.StartsWith("(1) ", slides[1].Text);
        Assert.All(slides, s => Assert.Equal("Ẹ́stà 4:17 (ATOKA)", s.Footer));
        Assert.All(slides, s => Assert.DoesNotContain("\n\n", s.Text));
    }

    [Fact]
    public void Osis_files_with_deuterocanonical_books_are_read()
    {
        const string xml = """
            <osis xmlns="http://www.bibletechnologies.net/2003/OSIS/namespace">
              <osisText osisIDWork="CAT"><div type="book" osisID="Tob"><chapter osisID="Tob.1">
                <verse osisID="Tob.1.1">The book of the words of Tobit.</verse></chapter></div></osisText>
            </osis>
            """;

        var bible = BibleLoader.LoadXml(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "CAT");

        Assert.Equal("Tobit", bible.GetBook(69)!.Name);
        Assert.Equal("The book of the words of Tobit.", bible.GetBook(69)!.Chapters[0][0]);
    }

    [Fact]
    public void No_letters_of_the_old_yoruba_font_are_left()
    {
        var text = string.Concat(Atoka.Books.SelectMany(b => b.Chapters).SelectMany(c => c));

        foreach (var oldFontLetter in "æÆñÑðþ¿ÅÏçÇË")
            Assert.DoesNotContain(oldFontLetter, text);
    }
}
