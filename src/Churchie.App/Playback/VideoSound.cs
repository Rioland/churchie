using Churchie.Core.Services;

namespace Churchie.App.Playback;

/// <summary>
/// How loud videos play on the Live screens, and whether they are muted: one setting for the
/// whole app, like the volume knob on a sound desk. (The Live panel and the projector share
/// one player, and the Preview never makes sound, so one setting is all that's needed.)
///
/// The volume bar and Mute button under each screen (Controls/VideoControls.cs) and the
/// M key change it; every playing video with sound follows it straight away. The main view
/// model saves <see cref="Volume"/> in the settings. Only use this from the window's thread.
/// </summary>
public static class VideoSound
{
    private static int _volume = VideoSoundLevel.Default;
    private static bool _isMuted;

    /// <summary>Raised whenever the volume or mute changes.</summary>
    public static event Action? Changed;

    /// <summary>0 (silent) to 100 (as loud as the video itself).</summary>
    public static int Volume
    {
        get => _volume;
        set
        {
            var level = VideoSoundLevel.Clamp(value);
            if (level == _volume) return;
            _volume = level;
            Changed?.Invoke();
        }
    }

    public static bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (value == _isMuted) return;
            _isMuted = value;
            Changed?.Invoke();
        }
    }

    /// <summary>The level to give the video player right now (0 while muted).</summary>
    public static int Effective => VideoSoundLevel.Effective(_volume, _isMuted);

    public static void ToggleMute() => IsMuted = !IsMuted;
}
