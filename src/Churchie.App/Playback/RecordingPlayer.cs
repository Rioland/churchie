using System.Globalization;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace Churchie.App.Playback;

/// <summary>
/// Plays a saved recording on the Record tab (MP3, FLAC or WAV), through VLC, the same
/// engine that plays the videos. Used from the window's thread only.
///
/// Each Play starts a fresh VLC player at the chosen place, so "play from here" is simply
/// "start a player at this time". Stopping and freeing a player waits for VLC's threads,
/// so that happens in the background and the window never freezes.
/// </summary>
public sealed class RecordingPlayer : IDisposable
{
    private MediaPlayer? _player;
    private Media? _media;
    private TimeSpan _lastPlace; // where playing started or last jumped to, until VLC reports a time of its own

    /// <summary>The file being played (or paused), or null.</summary>
    public string? FilePath { get; private set; }

    /// <summary>True while sound is coming out (not while paused).</summary>
    public bool IsPlaying => _player is { IsPlaying: true };

    /// <summary>True when something is loaded: playing or paused.</summary>
    public bool IsActive => _player is not null;

    /// <summary>Where the playing has got to.</summary>
    public TimeSpan Position
    {
        get
        {
            // VLC says -1 (or 0) for a moment after starting; the place it was asked to start from is right meanwhile.
            var time = _player?.Time ?? -1;
            return time > 0 ? TimeSpan.FromMilliseconds(time) : _lastPlace;
        }
    }

    /// <summary>Raised on the window's thread when the recording plays to its end.</summary>
    public event Action? Ended;

    /// <summary>
    /// Starts playing <paramref name="path"/> at <paramref name="from"/>. Returns a problem to
    /// show the operator, or null when it is playing.
    /// </summary>
    public async Task<string?> PlayAsync(string path, TimeSpan from)
    {
        Stop();
        var vlc = await VideoEngine.StartAsync();
        if (vlc is null) return VideoEngine.Problem ?? "The sound player (VLC) didn't start.";

        var media = new Media(vlc, path, FromType.FromPath);
        if (from > TimeSpan.Zero)
            media.AddOption(":start-time=" + from.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        var player = new MediaPlayer(media);
        // VLC raises this on its own thread, and must not be called from there: hand it to the window's thread.
        player.EndReached += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(player, _player)) return; // an older player finishing
            Stop();
            Ended?.Invoke();
        });

        _media = media;
        _player = player;
        _lastPlace = from;
        FilePath = path;
        return player.Play() ? null : "VLC couldn't play this recording.";
    }

    /// <summary>Pauses, or carries on after a pause.</summary>
    public void TogglePause() => _player?.SetPause(_player.IsPlaying);

    /// <summary>Jumps to another place while playing or paused.</summary>
    public void Seek(TimeSpan to)
    {
        if (_player is not { IsSeekable: true } player) return;
        player.Time = (long)Math.Max(0, to.TotalMilliseconds);
        _lastPlace = to;
    }

    /// <summary>Stops playing and lets go of the file.</summary>
    public void Stop()
    {
        var player = _player;
        var media = _media;
        _player = null;
        _media = null;
        FilePath = null;
        if (player is null) return;

        Task.Run(() =>
        {
            try
            {
                player.Stop();
                player.Dispose();
                media?.Dispose();
            }
            catch
            {
                // Closing anyway; nothing useful to tell the operator.
            }
        });
    }

    public void Dispose()
    {
        Ended = null;
        Stop();
    }
}
