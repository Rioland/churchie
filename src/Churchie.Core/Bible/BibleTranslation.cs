namespace Churchie.Core.Bible;

/// <summary>A whole Bible translation (KJV, a Yoruba Bible, ...).</summary>
public sealed class BibleTranslation
{
    public required string Abbreviation { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<BibleBook> Books { get; init; }

    /// <summary>Language code such as "en" or "yo". Empty if the file didn't say.</summary>
    public string Language { get; init; } = "";

    /// <summary>Copyright / licence line to show users (some licences require it).</summary>
    public string Copyright { get; init; } = "";

    /// <summary>Finds a book by its number (1 = Genesis ... 66 = Revelation; 67-73 see <see cref="BookNames.Deuterocanonical"/>).</summary>
    public BibleBook? GetBook(int number) => Books.FirstOrDefault(b => b.Number == number);

    public override string ToString() => $"{Abbreviation} — {Name}";
}

public sealed class BibleBook
{
    /// <summary>Book number: 1 = Genesis ... 66 = Revelation; 67-73 are the deuterocanonical books.</summary>
    public required int Number { get; init; }

    /// <summary>Display name in the translation's own language.</summary>
    public required string Name { get; init; }

    /// <summary>Chapters[chapter - 1][verse - 1] = verse text ("" if the translation omits that verse).</summary>
    public required IReadOnlyList<IReadOnlyList<string>> Chapters { get; init; }

    public int ChapterCount => Chapters.Count;

    public int VerseCount(int chapter) =>
        chapter >= 1 && chapter <= Chapters.Count ? Chapters[chapter - 1].Count : 0;

    public override string ToString() => Name;
}

/// <summary>A single verse with its number.</summary>
public readonly record struct Verse(int Number, string Text);

/// <summary>The verses found for a reference, plus everything needed to label them.</summary>
public sealed record Passage(
    BibleTranslation Bible,
    BibleBook Book,
    ScriptureReference Reference,
    IReadOnlyList<Verse> Verses)
{
    /// <summary>e.g. "John 3:16-18"</summary>
    public string Title => Reference.Format(Book.Name);
}
