using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Churchie.App.Playback;

namespace Churchie.App.ViewModels;

// The volume and mute for videos. The buttons themselves are in Controls/VideoControls.cs and
// change Playback/VideoSound directly; this part remembers the volume between services and
// mentions muting in the status bar.
public partial class MainWindowViewModel
{
    // Saving waits until the volume bar has stopped moving for a moment, so dragging it
    // doesn't write the settings file dozens of times a second.
    private DispatcherTimer? _volumeSaveTimer;
    private bool _wasMuted;

    /// <summary>Sets the saved volume and starts listening for changes. Called once, at startup.</summary>
    private void StartVideoSound()
    {
        VideoSound.Volume = _settings.VideoVolume;
        VideoSound.IsMuted = false; // mute isn't remembered: a service should never start silent by surprise
        VideoSound.Changed += OnVideoSoundChanged;
    }

    private void OnVideoSoundChanged()
    {
        if (VideoSound.IsMuted != _wasMuted)
        {
            _wasMuted = VideoSound.IsMuted;
            StatusMessage = _wasMuted ? "Video sound muted (press M to turn it back on)" : "Video sound on";
        }

        if (VideoSound.Volume == _settings.VideoVolume) return;
        _settings.VideoVolume = VideoSound.Volume;
        if (_volumeSaveTimer is null)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                SaveSettings();
            };
            _volumeSaveTimer = timer;
        }
        _volumeSaveTimer.Stop(); // start the wait again
        _volumeSaveTimer.Start();
    }

    /// <summary>The M key: turn the video sound off or on.</summary>
    [RelayCommand]
    private void ToggleVideoMute() => VideoSound.ToggleMute();
}
