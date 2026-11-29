namespace Churchie.Core.Services;

/// <summary>
/// How loud videos play, as a percentage: 0 is silent, 100 is as loud as the video itself.
/// (Louder than 100 would only distort; turn the sound desk up instead.)
/// </summary>
public static class VideoSoundLevel
{
    public const int Default = 100;
    public const int Max = 100;

    /// <summary>Keeps a level between 0 and 100 (a settings file edited by hand could hold anything).</summary>
    public static int Clamp(int percent) => Math.Clamp(percent, 0, Max);

    /// <summary>The level the video player should use: 0 while muted, otherwise the chosen level.</summary>
    public static int Effective(int percent, bool muted) => muted ? 0 : Clamp(percent);

    /// <summary>What to show next to the volume bar: "Muted" or "70%".</summary>
    public static string Describe(int percent, bool muted) => muted ? "Muted" : $"{Clamp(percent)}%";
}
