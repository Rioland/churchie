using Churchie.Core.Models;

namespace Churchie.Core.Services;

/// <summary>
/// Where a video starts when it goes live.
///
/// The operator can get a video ready in the Preview first: drag the position bar under the
/// Preview to the right moment (or press Play and pause there). Go Live then plays the video
/// from that moment on the projector, instead of from the beginning.
/// </summary>
public static class VideoStartPoint
{
    /// <summary>
    /// Less than this far in counts as "the beginning". The Preview stops on a picture a
    /// moment into the video, and a tiny nudge of the bar shouldn't skip the opening.
    /// </summary>
    public static readonly TimeSpan Beginning = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The slide to send live: <paramref name="slide"/> as it is, or, when it is the video that
    /// the Preview shows part-way through, a copy that starts where the Preview is.
    /// </summary>
    /// <param name="slide">The slide about to go live.</param>
    /// <param name="previewVideo">The video file showing in the Preview, or null if none.</param>
    /// <param name="previewTime">How far into that video the Preview is.</param>
    /// <param name="previewEnded">
    /// True when the Preview has played it to the very end: then it starts from the beginning,
    /// as a video that started at its last picture would end straight away.
    /// </param>
    public static Slide Apply(Slide slide, string? previewVideo, TimeSpan previewTime, bool previewEnded)
    {
        // Only a video slide, and only the same file as the one in the Preview.
        if (slide.Kind != SlideKind.Video || slide.MediaPath is null || previewVideo is null) return slide;
        if (!string.Equals(slide.MediaPath, previewVideo, StringComparison.Ordinal)) return slide;

        var start = previewEnded || previewTime < Beginning ? TimeSpan.Zero : previewTime;
        return slide with { StartAt = start };
    }
}
