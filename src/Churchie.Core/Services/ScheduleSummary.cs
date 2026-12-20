using Churchie.Core.Models;

namespace Churchie.Core.Services;

/// <summary>
/// What the schedule list shows for each item, besides its name: a small picture of its
/// first slide (the picture itself, a still from the video, or the first verse of a song or
/// Bible passage on its theme) and the first line of its words.
/// </summary>
public static class ScheduleSummary
{
    /// <summary>The slide drawn as the item's small picture: its first slide, or null if it has none.</summary>
    public static Slide? FirstSlide(IReadOnlyList<Slide> slides) => slides.Count > 0 ? slides[0] : null;

    /// <summary>
    /// The first line of words on the first slide, tidied up to fit on one line of the list,
    /// e.g. "Amazing grace! How sweet the sound". Pictures and videos have no words, so they get "".
    /// </summary>
    public static string FirstLine(IReadOnlyList<Slide> slides)
    {
        var text = FirstSlide(slides)?.Text ?? "";

        // The first line that isn't blank. (\r is removed too, for text typed on Windows.)
        var line = text.Replace("\r", "")
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0) ?? "";

        // Tabs and runs of spaces become one space, so the line reads cleanly.
        return string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
