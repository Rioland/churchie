namespace Churchie.Core.Models;

/// <summary>Everything the user can configure. Saved as settings.json.</summary>
public sealed class AppSettings
{
    public SlideTheme SongTheme { get; set; } = SlideTheme.DefaultSongs();
    public SlideTheme ScriptureTheme { get; set; } = SlideTheme.DefaultScripture();

    /// <summary>
    /// The screen the user picked for the projector window, or null for automatic (the first
    /// screen that isn't the main one; see <see cref="Services.ProjectorScreens"/>). Up to
    /// version 0.8.0 this was a place in the list of screens ("outputScreenIndex"), which old
    /// settings files still contain and which is now ignored.
    /// </summary>
    public SavedScreen? ProjectorScreen { get; set; }

    /// <summary>The screen picked for the minister's timer (Timer tab), or null for automatic.</summary>
    public SavedScreen? MinisterScreen { get; set; }

    /// <summary>The Timer tab's last choices, so it is ready the same way next time.</summary>
    public Services.TimerKind TimerKind { get; set; } = Services.TimerKind.CountDown;
    public TimeSpan TimerLength { get; set; } = TimeSpan.FromMinutes(30);
    public TimeSpan TimerClockTime { get; set; } = new(9, 0, 0);
    public string TimerLabel { get; set; } = "";

    /// <summary>Which corner of the projector the small timer sits in.</summary>
    public TimerCorner TimerCorner { get; set; } = TimerCorner.TopRight;

    /// <summary>Split song sections longer than this into several slides. 0 = never split.</summary>
    public int MaxLinesPerSlide { get; set; }

    /// <summary>How long the live screen fades between slides, in seconds. 0 = cut.</summary>
    public double TransitionSeconds { get; set; } = 0.5;

    public int VersesPerSlide { get; set; } = 1;
    public bool ShowVerseNumbers { get; set; } = true;
    public string DefaultBible { get; set; } = "KJV";

    /// <summary>Image shown when the operator presses "Logo".</summary>
    public string? LogoPath { get; set; }

    /// <summary>How picture slides (Media tab) are sized to the screen. Fit = show the whole picture.</summary>
    public ImageFit PictureFit { get; set; } = ImageFit.Fit;

    /// <summary>
    /// Video slides (Media tab) start again when they end. Off = play once and stay on the last frame.
    /// Background videos and a video logo always loop, because they have no natural end.
    /// </summary>
    public bool LoopVideos { get; set; }

    /// <summary>
    /// How loud videos play on the Live screens, 0–100 (the volume bar under the video).
    /// Remembered between services; "mute" is not, so a service never starts silent by surprise.
    /// </summary>
    public int VideoVolume { get; set; } = Services.VideoSoundLevel.Default;

    /// <summary>
    /// Names the user gave to media files ("Rename" on the Media tab), by file path.
    /// Only the name shown in Churchie changes; the file itself keeps its name.
    /// </summary>
    public Dictionary<string, string> MediaNames { get; set; } = new();

    /// <summary>Which bottom tab was open last time (0 = Songs), so the app reopens where you left it.</summary>
    public int SelectedTab { get; set; }

    /// <summary>Name of the microphone last used for recording. Null = the computer's default microphone.</summary>
    public string? RecordingDevice { get; set; }

    /// <summary>The kind of file new recordings are saved as (MP3, FLAC or WAV). MP3 unless the user picks another.</summary>
    public Audio.RecordingFormat RecordingFormat { get; set; } = Audio.RecordingFormats.Default;

    /// <summary>
    /// The Recording level on the Record tab, in decibels: 0 keeps the microphone as it is,
    /// below 0 turns it down (for a loud microphone), above 0 turns it up a little.
    /// </summary>
    public double RecordingLevelDecibels { get; set; } = Audio.RecordingGain.DefaultDecibels;

    public List<string> MediaFiles { get; set; } = new();
}

/// <summary>
/// How a picked projector screen is remembered: by the name the computer gives it and its
/// place on the desktop, since its place in the list of screens can change.
/// </summary>
public sealed class SavedScreen
{
    public string Name { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
}

/// <summary>The corners of the projector screen, for the small timer.</summary>
public enum TimerCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}
