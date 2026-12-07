using Churchie.Core.Bible;
using Churchie.Core.Models;

namespace Churchie.Core.Services;

/// <summary>Turns songs, passages, text, pictures and videos into slides.</summary>
public static class SlideBuilder
{
    /// <param name="maxLinesPerSlide">Split long sections into several slides. 0 = never split.</param>
    public static List<Slide> FromSong(Song song, int maxLinesPerSlide = 0)
    {
        var slides = new List<Slide>();
        foreach (var section in song.Sections)
        {
            var lines = section.Text.Split('\n');
            if (maxLinesPerSlide <= 0 || lines.Length <= maxLinesPerSlide)
            {
                slides.Add(new Slide(SlideKind.Song, section.Label, section.Text));
                continue;
            }

            var parts = Chunk(lines, maxLinesPerSlide);
            for (var i = 0; i < parts.Count; i++)
                slides.Add(new Slide(SlideKind.Song, $"{section.Label} ({i + 1}/{parts.Count})", string.Join("\n", parts[i])));
        }
        return slides;
    }

    public static List<Slide> FromPassage(Passage passage, int versesPerSlide = 1, bool showVerseNumbers = true)
    {
        var slides = new List<Slide>();
        var size = Math.Max(1, versesPerSlide);
        var chapter = passage.Reference.Chapter;
        var group = new List<Verse>();

        void AddGroup()
        {
            if (group.Count == 0) return;
            var first = group[0].Number;
            var last = group[^1].Number;
            var range = first == last ? $"{chapter}:{first}" : $"{chapter}:{first}-{last}";
            var text = string.Join(" ", group.Select(v => showVerseNumbers ? $"{v.Number} {v.Text}" : v.Text));
            slides.Add(new Slide(SlideKind.Scripture, range, text, Footer(range)));
            group.Clear();
        }

        string Footer(string range) => $"{passage.Book.Name} {range} ({passage.Bible.Abbreviation})";

        foreach (var verse in passage.Verses)
        {
            // A few verses are made of several paragraphs, separated by a blank line: the long
            // Greek additions to Esther in a Catholic Bible, for instance. Each paragraph gets its
            // own slide ("4:17", "4:17 (2)", ...) so the text stays big enough to read.
            var paragraphs = verse.Text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (paragraphs.Length > 1)
            {
                AddGroup();
                var range = $"{chapter}:{verse.Number}";
                for (var i = 0; i < paragraphs.Length; i++)
                {
                    var label = i == 0 ? range : $"{range} ({i + 1})";
                    var text = showVerseNumbers && i == 0 ? $"{verse.Number} {paragraphs[i]}" : paragraphs[i];
                    slides.Add(new Slide(SlideKind.Scripture, label, text, Footer(range)));
                }
                continue;
            }

            group.Add(verse);
            if (group.Count == size) AddGroup();
        }
        AddGroup();
        return slides;
    }

    /// <summary>Plain text: each blank-line separated block becomes a slide.</summary>
    public static List<Slide> FromText(string? text)
    {
        var blocks = (text ?? "").Replace("\r\n", "\n")
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(b => b.Trim('\n', ' '))
            .Where(b => b.Length > 0)
            .ToList();

        return blocks.Select((b, i) => new Slide(SlideKind.Text, $"Slide {i + 1}", b)).ToList();
    }

    /// <summary>
    /// A slide that shows one media file. Videos get <see cref="SlideKind.Video"/> so the
    /// app knows to play them; pictures (animated GIFs included) get <see cref="SlideKind.Image"/>.
    /// </summary>
    /// <param name="fit">How the picture or video is sized to the screen. The default shows all of it.</param>
    /// <param name="loopVideo">For a video: play it again and again instead of once.</param>
    /// <param name="muteVideo">For a video: play it without sound.</param>
    /// <param name="name">The name shown under the thumbnail, e.g. one the user gave it with Rename.
    /// Left out (or still the plain file name), the file name without ".mp4"/".jpg" is used.</param>
    public static Slide FromMedia(string path, ImageFit fit = ImageFit.Fit, bool loopVideo = false, bool muteVideo = false, string? name = null)
    {
        var label = string.IsNullOrWhiteSpace(name) || name == Path.GetFileName(path)
            ? Path.GetFileNameWithoutExtension(path)
            : name;
        return MediaFiles.IsVideo(path)
            ? new Slide(SlideKind.Video, label, "", null, path, fit, loopVideo, muteVideo)
            : new Slide(SlideKind.Image, label, "", null, path, fit);
    }

    private static List<T[]> Chunk<T>(IReadOnlyList<T> items, int size)
    {
        var result = new List<T[]>();
        for (var i = 0; i < items.Count; i += size)
            result.Add(items.Skip(i).Take(size).ToArray());
        return result;
    }
}
