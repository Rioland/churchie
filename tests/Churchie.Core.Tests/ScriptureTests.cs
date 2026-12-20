using Churchie.Core.Bible;
using Churchie.Core.Services;

namespace Churchie.Core.Tests;

public class ScriptureTests
{
    private static readonly Lazy<BibleLibrary> Library = new(() =>
    {
        var lib = new BibleLibrary();
        lib.Add(BibleLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "kjv.json.gz")));
        return lib;
    });

    [Theory]
    [InlineData("John 3:16", 43, 3, 16, null)]
    [InlineData("jn 3 16", 43, 3, 16, null)]
    [InlineData("1 Cor 13:4-7", 46, 13, 4, 7)]
    [InlineData("1cor13:4", 46, 13, 4, null)]
    [InlineData("I Samuel 3", 9, 3, null, null)]
    [InlineData("ii kings 2:11", 12, 2, 11, null)]
    [InlineData("Psalm 23", 19, 23, null, null)]
    [InlineData("Rev. 21:4", 66, 21, 4, null)]
    [InlineData("Gen", 1, 1, null, null)]
    [InlineData("Jude 3", 65, 3, null, null)]
    [InlineData("Judg 6:12", 7, 6, 12, null)]
    [InlineData("Phil 4:13", 50, 4, 13, null)]
    [InlineData("Phm 1", 57, 1, null, null)]
    [InlineData("Song of Solomon 2:1", 22, 2, 1, null)]
    [InlineData("Isaiah 53:5", 23, 53, 5, null)]
    [InlineData("3 jn 1:2", 64, 1, 2, null)]
    [InlineData("John 3:18-16", 43, 3, 16, 18)]
    public void Parses_common_references(string input, int book, int chapter, int? start, int? end)
    {
        Assert.True(ScriptureReference.TryParse(input, null, out var r, out var error), error);
        Assert.Equal(new ScriptureReference(book, chapter, start, end), r);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Hezekiah 1:1")]
    [InlineData("12345")]
    public void Rejects_nonsense(string input)
    {
        Assert.False(ScriptureReference.TryParse(input, null, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Kjv_has_all_books()
    {
        var kjv = Library.Value.Find("KJV");
        Assert.NotNull(kjv);
        Assert.Equal(66, kjv!.Books.Count);
        Assert.Equal("1 Samuel", kjv.GetBook(9)!.Name);
        Assert.Equal("Revelation", kjv.GetBook(66)!.Name);
    }

    [Fact]
    public void Looks_up_a_verse()
    {
        var passage = Library.Value.Lookup("KJV", "John 3:16", out var error);

        Assert.Null(error);
        Assert.NotNull(passage);
        Assert.Equal("John 3:16", passage!.Title);
        Assert.StartsWith("For God so loved the world", passage.Verses.Single().Text);
    }

    [Fact]
    public void Whole_chapter_returns_every_verse()
    {
        var passage = Library.Value.Lookup("KJV", "Psalm 23", out _);

        Assert.Equal(6, passage!.Verses.Count);
        Assert.Equal("Psalms 23", passage.Title);
    }

    [Fact]
    public void Range_past_the_end_is_trimmed()
    {
        var passage = Library.Value.Lookup("KJV", "Jude 1:20-99", out _);

        Assert.Equal(new[] { 20, 21, 22, 23, 24, 25 }, passage!.Verses.Select(v => v.Number).ToArray());
    }

    [Theory]
    [InlineData("John 22")]
    [InlineData("Jude 2:1")]
    [InlineData("John 3:99")]
    public void Explains_invalid_numbers(string input)
    {
        var passage = Library.Value.Lookup("KJV", input, out var error);

        Assert.Null(passage);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Passage_slides_group_verses_and_carry_a_footer()
    {
        var passage = Library.Value.Lookup("KJV", "Psalm 23:1-5", out _)!;
        var slides = SlideBuilder.FromPassage(passage, versesPerSlide: 2);

        Assert.Equal(3, slides.Count);
        Assert.Equal("23:1-2", slides[0].Label);
        Assert.Equal("Psalms 23:5 (KJV)", slides[2].Footer);
        Assert.StartsWith("1 ", slides[0].Text);
        Assert.Contains("is my shepherd", slides[0].Text);
    }

    [Theory]
    [InlineData("Ju 1", 7)]         // a short name still means Judges...
    [InlineData("Jude 1", 65)]
    [InlineData("Judith 2", 67)]    // ...the deuterocanonical books need their own name
    [InlineData("Jdt 2", 67)]
    [InlineData("Wis 1", 68)]
    [InlineData("Tob 1", 69)]
    [InlineData("Sir 3", 70)]
    [InlineData("Ecclus 3", 70)]
    [InlineData("Eccl 3", 21)]      // Ecclesiastes, not Ecclesiasticus
    [InlineData("Bar 1", 71)]
    [InlineData("1 Macc 2", 72)]
    [InlineData("II Maccabees 7", 73)]
    public void Understands_the_names_of_the_deuterocanonical_books(string typed, int book)
    {
        Assert.True(ScriptureReference.TryParse(typed, null, out var reference, out _));
        Assert.Equal(book, reference!.BookNumber);
    }

    [Theory]
    [InlineData(1, 16, 0)]
    [InlineData(1, 18, 2)]
    [InlineData(2, 16, 0)] // slides "3:16-17" and "3:18"
    [InlineData(2, 17, 0)]
    [InlineData(2, 18, 1)]
    [InlineData(3, 18, 0)]
    [InlineData(1, 99, 0)] // not in the passage: start at the beginning
    public void Double_clicking_a_verse_finds_its_slide(int versesPerSlide, int verse, int expectedSlide)
    {
        var passage = Library.Value.Lookup("KJV", "John 3:16-18", out _)!;

        var index = SlideBuilder.SlideOfVerse(passage, versesPerSlide, verse);

        Assert.Equal(expectedSlide, index);
        if (verse is >= 16 and <= 18)
            Assert.Contains($"{verse} ", SlideBuilder.FromPassage(passage, versesPerSlide)[index].Text);
    }

    [Fact]
    public void A_verse_in_parts_is_found_at_its_first_part()
    {
        var book = new BibleBook
        {
            Number = 17, Name = "Esther",
            Chapters = new[] { new[] { "First.", "Second.\n\n(1) Part one.\n\n(2) Part two.", "Third.", "Fourth." } },
        };
        var bible = new BibleTranslation { Abbreviation = "TST", Name = "Test", Books = new[] { book } };
        var passage = new Passage(bible, book, new ScriptureReference(17, 1, 1, 4),
            book.Chapters[0].Select((t, i) => new Verse(i + 1, t)).ToList());

        // Slides with two verses each: "1:1", then verse 2 in three parts, then "1:3-4".
        Assert.Equal(0, SlideBuilder.SlideOfVerse(passage, 2, 1));
        Assert.Equal(1, SlideBuilder.SlideOfVerse(passage, 2, 2));
        Assert.Equal(4, SlideBuilder.SlideOfVerse(passage, 2, 3));
        Assert.Equal(4, SlideBuilder.SlideOfVerse(passage, 2, 4));
    }

    [Fact]
    public void A_verse_in_several_paragraphs_gets_a_slide_for_each()
    {
        var book = new BibleBook
        {
            Number = 17, Name = "Esther",
            Chapters = new[] { new[] { "First.", "Second.\n\n(1) Part one.\n\n(2) Part two.", "Third.", "Fourth." } },
        };
        var bible = new BibleTranslation { Abbreviation = "TST", Name = "Test", Books = new[] { book } };
        var passage = new Passage(bible, book, new ScriptureReference(17, 1, 1, 4),
            book.Chapters[0].Select((t, i) => new Verse(i + 1, t)).ToList());

        var slides = SlideBuilder.FromPassage(passage, versesPerSlide: 2);

        Assert.Equal(new[] { "1:1", "1:2", "1:2 (2)", "1:2 (3)", "1:3-4" }, slides.Select(s => s.Label));
        Assert.Equal(new[] { "1 First.", "2 Second.", "(1) Part one.", "(2) Part two.", "3 Third. 4 Fourth." }, slides.Select(s => s.Text));
    }

    [Fact]
    public void Loads_zefania_xml()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <XMLBIBLE biblename="Bibeli Mimọ">
              <INFORMATION><identifier>YOR</identifier></INFORMATION>
              <BIBLEBOOK bnumber="43" bname="Johanu">
                <CHAPTER cnumber="3">
                  <VERS vnumber="16">Nitori Ọlọrun fẹ araiye <NOTE>a note</NOTE>tobẹ̃.</VERS>
                </CHAPTER>
              </BIBLEBOOK>
            </XMLBIBLE>
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        var bible = BibleLoader.LoadZefania(stream, "TEST");

        Assert.Equal("YOR", bible.Abbreviation);
        var book = bible.GetBook(43)!;
        Assert.Equal("Johanu", book.Name);
        Assert.Equal(3, book.ChapterCount);
        Assert.Equal("Nitori Ọlọrun fẹ araiye tobẹ̃.", book.Chapters[2][15]);

        // Book names in the translation's own language work too.
        Assert.True(ScriptureReference.TryParse("Johanu 3:16", bible, out var r, out _));
        Assert.Equal(43, r!.BookNumber);
    }
}
