using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Churchie.App.Playback;
using Churchie.App.Services;
using Churchie.Core.Audio;

namespace Churchie.App.ViewModels;

/// <summary>One saved recording in the list on the Record tab.</summary>
public sealed class RecordingItemViewModel
{
    public RecordingItemViewModel(RecordingFile file)
    {
        FilePath = file.Path;
        Name = file.Name;
        Size = file.Size;
        CanShrink = file.CanShrink;
        Format = file.Format;
        Duration = file.Duration;
        var length = file.Duration is { } d ? RecordingFiles.FormatDuration(d) : "unknown length";
        Details = $"{length}  ·  {RecordingFiles.FormatSize(file.Size)}  ·  {file.Format}  ·  {file.Modified:d MMM yyyy, HH:mm}";
    }

    public string FilePath { get; }
    public string Name { get; }
    public long Size { get; }

    /// <summary>True for a .wav or .flac recording that "Make smaller" can turn into an MP3.</summary>
    public bool CanShrink { get; }

    /// <summary>"FLAC", "MP3" or "WAV".</summary>
    public string Format { get; }

    public TimeSpan? Duration { get; }

    public string Details { get; }
}

// The Record tab, laid out like a sound editor: the "transport" buttons (Pause, Play, Stop,
// Skip to start, Skip to end, Record) and a big clock along the top, the microphone level
// meter beside them, the track with the waveform in the middle, the saved recordings beside
// it, and the microphone and format choices underneath.
//
// The sound work is elsewhere: Services/AudioRecorder.cs records, Playback/RecordingPlayer.cs
// plays (with VLC), and Core's Waveform works out the shape that Controls/WaveformView draws.
// This file is the buttons and labels.
public partial class MainWindowViewModel
{
    private readonly AudioRecorder _recorder = new();
    private readonly RecordingPlayer _player = new();

    // Updates the level meter, the clock and the growing waveform about 12 times a second while a microphone is open.
    private DispatcherTimer? _recordingTimer;
    private int _clipHold; // keeps the red "too loud" warning visible for a moment
    private int _overloadHold; // keeps the "the microphone itself is too loud" tip up for a moment

    // Moves the playing line along while a recording plays.
    private DispatcherTimer? _playbackTimer;

    // Where Play starts: set by clicking on the track, or by Skip to start / Skip to end.
    private TimeSpan _cursor;

    // Waveforms already worked out, so going back to a recording shows it at once. Reading a
    // long recording takes a few seconds; one just recorded never needs reading at all.
    private readonly Dictionary<string, Waveform> _waveforms = new();
    private CancellationTokenSource? _waveformLoading;

    private const string IdleTrackMessage = "Press the red Record button to start, or pick a recording on the right to play it.";

    public ObservableCollection<AudioInputDevice> Microphones { get; } = new();
    public ObservableCollection<RecordingItemViewModel> Recordings { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartRecordingCommand), nameof(CheckLevelCommand))]
    private AudioInputDevice? _selectedMicrophone;

    /// <summary>True while a recording is being made (also while it is paused).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartRecordingCommand), nameof(CheckLevelCommand), nameof(TransportPauseCommand),
        nameof(TransportStopCommand), nameof(TransportPlayCommand), nameof(SkipToStartCommand), nameof(SkipToEndCommand),
        nameof(SeekRecordingCommand))]
    [NotifyPropertyChangedFor(nameof(CanChooseMicrophone), nameof(CanChooseFormat))]
    private bool _isRecording;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordingBadge), nameof(IsSomethingPaused))]
    private bool _isRecordingPaused;

    /// <summary>True while the microphone is open only to watch the level (nothing is saved).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckLevelText), nameof(CanChooseMicrophone))]
    private bool _isCheckingLevel;

    /// <summary>The level meter, from 0 (empty) to 1 (full).</summary>
    [ObservableProperty] private double _recordingLevel;

    /// <summary>True when the sound is so loud it is distorting.</summary>
    [ObservableProperty] private bool _isClipping;

    /// <summary>The recording's length, for the badge in the status bar ("● REC 12:34").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordingBadge))]
    private string _recordingTime = "0:00";

    /// <summary>The big clock beside the buttons: the recording's length, or where playing is.</summary>
    [ObservableProperty] private string _recordingClock = TimeRuler.Clock(TimeSpan.Zero);

    [ObservableProperty] private string _recordingStatus = "Looking for microphones…";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TransportPlayCommand), nameof(DeleteRecordingCommand), nameof(RenameRecordingCommand), nameof(ShrinkRecordingCommand))]
    private RecordingItemViewModel? _selectedRecording;

    /// <summary>True while "Make smaller" is converting a recording (renaming and deleting wait until it's done).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteRecordingCommand), nameof(RenameRecordingCommand), nameof(ShrinkRecordingCommand))]
    private bool _isShrinking;

    public bool CanChooseMicrophone => !IsRecording && !IsCheckingLevel;
    public bool CanChooseFormat => !IsRecording;
    public string CheckLevelText => IsCheckingLevel ? "Stop checking" : "Check level";

    /// <summary>Shown in the status bar on every tab, so the operator always knows a recording is running.</summary>
    public string RecordingBadge => (IsRecordingPaused ? "❚❚ PAUSED " : "● REC ") + RecordingTime;

    // ------------------------------------------------------------------
    // The format of new recordings: MP3, FLAC or WAV
    // ------------------------------------------------------------------

    /// <summary>The format list, e.g. "MP3 — smallest, plays on any phone".</summary>
    public string[] RecordingFormatChoices { get; } =
        RecordingFormats.All.Select(f => $"{RecordingFormats.Name(f)} — {RecordingFormats.Description(f)}").ToArray();

    /// <summary>The chosen format (its place in <see cref="RecordingFormatChoices"/>).</summary>
    [ObservableProperty] private int _recordingFormatIndex;

    private RecordingFormat ChosenFormat => RecordingFormats.All[Math.Clamp(RecordingFormatIndex, 0, RecordingFormats.All.Length - 1)];

    partial void OnRecordingFormatIndexChanged(int value)
    {
        if (_loading || value < 0) return;
        _settings.RecordingFormat = ChosenFormat;
        SaveSettings();
        RecordingStatus = "New recordings: " + FormatNote();
    }

    // ------------------------------------------------------------------
    // The Recording level: turn a loud microphone down (or a quiet one up)
    // ------------------------------------------------------------------

    // The slider's ends (instance properties, because compiled bindings can't use static ones).
    public double RecordingLevelMinimum => RecordingGain.MinDecibels;
    public double RecordingLevelMaximum => RecordingGain.MaxDecibels;

    /// <summary>
    /// The Recording level beside the meter, in decibels: 0 keeps the microphone as it is,
    /// left (below 0) turns it down. The meter, the waveform and the file all get the changed sound.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordingLevelText))]
    private double _recordingLevelDecibels = RecordingGain.DefaultDecibels;

    /// <summary>The setting as text: "0 dB", "−6 dB".</summary>
    public string RecordingLevelText => RecordingGain.Describe(RecordingLevelDecibels);

    partial void OnRecordingLevelDecibelsChanged(double value)
    {
        // At once, also in the middle of a recording, like moving a fader on a sound desk.
        _recorder.LevelDecibels = value;
        if (_loading) return;
        _settings.RecordingLevelDecibels = RecordingGain.Clamp(value);
        SaveSettings();
    }

    /// <summary>The button beside the slider: back to 0 dB, the microphone as it is.</summary>
    [RelayCommand]
    private void ResetRecordingLevel() => RecordingLevelDecibels = RecordingGain.DefaultDecibels;

    /// <summary>A tip for the status line when the sound is too loud, or "" when it's fine.</summary>
    private string LevelAdvice()
    {
        if (IsClipping)
            return "Too loud: move Recording level to the left until the box at the end of the meter stops lighting red.";

        // Turned down, the meter can look fine while the microphone itself is at its very
        // loudest: then the sound is already harsh when it reaches Churchie, and only turning
        // the microphone down at its source helps.
        if (_overloadHold > 0)
            return "The microphone itself is overloaded, so it may still sound harsh: turn it down on the mixer or microphone, or in the computer's sound settings.";

        return "";
    }

    /// <summary>E.g. "MP3 files, about 55 MB an hour".</summary>
    private string FormatNote()
    {
        var rate = SelectedMicrophone is { SampleRate: > 0 } microphone ? microphone.SampleRate : 44100;
        return $"{RecordingFormats.Name(ChosenFormat)} files, about {RecordingFiles.FormatSize(RecordingFormats.BytesPerHour(ChosenFormat, rate))} an hour";
    }

    // ------------------------------------------------------------------
    // The track: the waveform, the time ruler and the playing line
    // ------------------------------------------------------------------

    /// <summary>The sound drawn on the track: the recording being made, or the one picked in the list.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SkipToStartCommand), nameof(SkipToEndCommand))]
    private Waveform? _trackWaveform;

    /// <summary>How much time the width of the track shows.</summary>
    [ObservableProperty] private TimeSpan _trackLength = TimeSpan.FromMinutes(1);

    /// <summary>Where the line on the track is.</summary>
    [ObservableProperty] private TimeSpan _trackPosition;
    [ObservableProperty] private bool _showTrackPosition;

    /// <summary>Goes up while recording, so the growing waveform is drawn again.</summary>
    [ObservableProperty] private int _trackVersion;

    /// <summary>The file name shown on the track.</summary>
    [ObservableProperty] private string _trackTitle = "";

    /// <summary>A message in the middle of the track (e.g. "Drawing the waveform…"), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTrackMessage))]
    private string _trackMessage = IdleTrackMessage;

    public bool HasTrackMessage => TrackMessage.Length > 0;

    /// <summary>Shows a picked recording on the track, working out its waveform if it isn't known yet.</summary>
    private async Task ShowRecordingOnTrackAsync(RecordingItemViewModel? recording)
    {
        _waveformLoading?.Cancel();
        _cursor = TimeSpan.Zero;
        TrackPosition = TimeSpan.Zero;
        RecordingClock = TimeRuler.Clock(TimeSpan.Zero);

        if (recording is null)
        {
            TrackWaveform = null;
            TrackTitle = "";
            ShowTrackPosition = false;
            TrackMessage = IdleTrackMessage;
            return;
        }

        TrackTitle = Path.GetFileName(recording.FilePath);
        ShowTrackPosition = true;
        if (_waveforms.TryGetValue(recording.FilePath, out var known))
        {
            ShowWaveform(known);
            return;
        }

        TrackWaveform = null;
        TrackLength = TimeRuler.VisibleLength(recording.Duration ?? TimeSpan.Zero, growing: false);
        TrackMessage = "Drawing the waveform…";
        var cancel = new CancellationTokenSource();
        _waveformLoading = cancel;
        try
        {
            // In the background: an hour-long MP3 takes a few seconds to read.
            var waveform = await Task.Run(() => Waveform.FromFile(recording.FilePath, LameMp3Decoder.Open, cancel.Token));
            if (cancel.IsCancellationRequested) return; // another recording was picked meanwhile
            RememberWaveform(recording.FilePath, waveform);
            ShowWaveform(waveform);
        }
        catch (OperationCanceledException)
        {
            // Another recording was picked; it is being shown instead.
        }
        catch (Exception ex)
        {
            if (!cancel.IsCancellationRequested)
                TrackMessage = "Couldn't draw this recording's waveform (it can still be played): " + ex.Message;
        }
    }

    private void ShowWaveform(Waveform waveform)
    {
        TrackWaveform = waveform;
        TrackLength = TimeRuler.VisibleLength(waveform.Duration, growing: false);
        TrackMessage = "";
        TrackVersion++;
    }

    private void RememberWaveform(string path, Waveform waveform)
    {
        if (_waveforms.Count >= 8) _waveforms.Clear(); // keep memory use small; anything forgotten is simply read again
        _waveforms[path] = waveform;
    }

    partial void OnSelectedRecordingChanged(RecordingItemViewModel? value)
    {
        if (IsRecording) return; // the track keeps showing the recording being made
        if (_player.IsActive && _player.FilePath != value?.FilePath) StopPlayback();
        _ = ShowRecordingOnTrackAsync(value);
    }

    // ------------------------------------------------------------------
    // Microphones
    // ------------------------------------------------------------------

    /// <summary>Finds the microphones without holding up the window (it can take a second on Windows).</summary>
    private async Task LoadMicrophonesAsync(bool rescan = false)
    {
        try
        {
            var found = await Task.Run(() => AudioRecorder.ListDevices(rescan));

            Microphones.Clear();
            foreach (var device in found) Microphones.Add(device);

            // Prefer the microphone used last time, otherwise the computer's default (listed first).
            SelectedMicrophone = Microphones.FirstOrDefault(d => d.Name == _settings.RecordingDevice)
                                 ?? Microphones.FirstOrDefault();
            RecordingStatus = Microphones.Count == 0
                ? "No microphone found. Plug one in, then press Refresh."
                : $"Ready. Press Check level to test the microphone, or Record to start. New recordings: {FormatNote()}.";
        }
        catch (Exception ex)
        {
            // For example the sound library is missing from the install.
            RecordingStatus = "Recording isn't available on this computer: " + ex.Message;
        }
    }

    partial void OnSelectedMicrophoneChanged(AudioInputDevice? value)
    {
        if (value is null || _loading) return;
        // Remember the choice by name: the position in the list changes when devices are plugged in.
        if (_settings.RecordingDevice == value.Name) return;
        _settings.RecordingDevice = value.Name;
        SaveSettings();
    }

    [RelayCommand]
    private Task RefreshMicrophonesAsync()
    {
        if (!CanChooseMicrophone) return Task.CompletedTask; // can't rescan while a microphone is in use
        RecordingStatus = "Looking for microphones…";
        return LoadMicrophonesAsync(rescan: true);
    }

    // ------------------------------------------------------------------
    // Check level / Record
    // ------------------------------------------------------------------

    // True for the moment between pressing a button and the microphone being open.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartRecordingCommand), nameof(CheckLevelCommand))]
    private bool _isOpeningMicrophone;

    private bool CanUseMicrophone() => SelectedMicrophone is not null && !IsRecording && !IsOpeningMicrophone;

    /// <summary>Opens the microphone just to watch the meter, so the level can be set before the service.</summary>
    [RelayCommand(CanExecute = nameof(CanUseMicrophone))]
    private async Task CheckLevelAsync()
    {
        if (IsCheckingLevel)
        {
            CloseMicrophone();
            RecordingStatus = "Ready.";
            return;
        }

        if (!await OpenMicrophoneAsync()) return;
        IsCheckingLevel = true;
        RecordingStatus = ListeningStatus;
    }

    private const string ListeningStatus =
        "Listening (not recording). Speak: the bar should reach the yellow now and then, and the box at the end should never light up red.";

    [RelayCommand(CanExecute = nameof(CanUseMicrophone))]
    private async Task StartRecordingAsync()
    {
        if (_player.IsActive) StopPlayback(); // one thing at a time: the speakers shouldn't end up in the recording
        if (!await OpenMicrophoneAsync()) return; // does nothing if "Check level" already opened it

        string path;
        try
        {
            Directory.CreateDirectory(_paths.Recordings);
            path = RecordingFiles.NewFilePath(_paths.Recordings, DateTime.Now, ChosenFormat);
            _recorder.StartRecording(path, ChosenFormat);
        }
        catch (Exception ex)
        {
            CloseMicrophone();
            RecordingStatus = "Couldn't start recording: " + ex.Message +
                              (ChosenFormat == RecordingFormat.Mp3 ? " (You can also choose FLAC or WAV as the format.)" : "");
            return;
        }

        _waveformLoading?.Cancel();
        IsCheckingLevel = false;
        IsRecordingPaused = false;
        IsRecording = true;
        RecordingTime = "0:00";
        RecordingClock = TimeRuler.Clock(TimeSpan.Zero);
        RecordingStatus = $"Recording {RecordingFormats.Name(ChosenFormat)}…";
        StatusMessage = "Recording started";

        // The track now shows the new recording, growing as it records.
        TrackWaveform = _recorder.Waveform;
        TrackTitle = Path.GetFileName(path);
        TrackMessage = "";
        TrackLength = TimeRuler.VisibleLength(TimeSpan.Zero, growing: true);
        TrackPosition = TimeSpan.Zero;
        ShowTrackPosition = true;
    }

    /// <summary>Closes the file and the microphone, then shows the new recording in the list.</summary>
    private void FinishRecording(string? problem)
    {
        var length = _recorder.Duration;
        var path = _recorder.FilePath;
        var waveform = _recorder.Waveform;
        CloseMicrophone();

        IsRecording = false;
        IsRecordingPaused = false;
        // Its shape is already known: no need to read the file again to draw it.
        if (path is not null && waveform is not null) RememberWaveform(path, waveform);
        RefreshRecordings(select: path);

        var saved = path is null ? "" : $"Saved {Path.GetFileName(path)} ({RecordingFiles.FormatDuration(length)}).";
        RecordingStatus = problem is null ? saved : $"Recording stopped: {problem} {saved}";
        StatusMessage = problem is null ? "Recording saved" : "Recording stopped: " + problem;
    }

    /// <summary>
    /// Opens the microphone on a background thread. The first time, macOS and Windows may
    /// ask the user for permission, and that can take as long as the user takes to answer;
    /// doing it in the background keeps the window working meanwhile.
    /// </summary>
    private async Task<bool> OpenMicrophoneAsync()
    {
        if (SelectedMicrophone is not { } microphone) return false;
        if (_recorder.IsOpen) return true;

        IsOpeningMicrophone = true;
        RecordingStatus = "Opening the microphone… If the computer asks whether Churchie may use it, choose Allow.";
        try
        {
            await Task.Run(() => _recorder.Open(microphone));
        }
        catch (Exception ex)
        {
            RecordingStatus = "Couldn't open the microphone: " + ex.Message;
            return false;
        }
        finally
        {
            IsOpeningMicrophone = false;
        }

        _recordingTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) => OnRecordingTick());
        _recordingTimer.Start();
        return true;
    }

    private void CloseMicrophone()
    {
        _recordingTimer?.Stop();
        try { _recorder.Close(); }
        catch (Exception ex) { StatusMessage = "Problem closing the microphone: " + ex.Message; }
        IsCheckingLevel = false;
        RecordingLevel = 0;
        IsClipping = false;
        _clipHold = 0;
        _overloadHold = 0;
    }

    private void OnRecordingTick()
    {
        // The meter jumps up at once but falls back slowly, which is easier to read than a flickering bar.
        // The meter shows the sound after the Recording level: what goes into the file.
        var (peak, microphonePeak) = _recorder.TakePeaks();
        RecordingLevel = Math.Max(AudioLevel.ToMeter(peak), RecordingLevel - 0.04);

        if (AudioLevel.IsClipping(peak)) _clipHold = 12; // about one second
        else if (_clipHold > 0) _clipHold--;
        IsClipping = _clipHold > 0;

        if (microphonePeak >= RecordingGain.FullScale) _overloadHold = 36; // about three seconds
        else if (_overloadHold > 0) _overloadHold--;

        if (IsCheckingLevel)
        {
            var advice = LevelAdvice();
            RecordingStatus = advice.Length > 0 ? advice : ListeningStatus;
        }

        if (!IsRecording) return;

        var length = _recorder.Duration;
        RecordingTime = RecordingFiles.FormatDuration(length);
        RecordingClock = TimeRuler.Clock(length);
        TrackLength = TimeRuler.VisibleLength(length, growing: true);
        TrackPosition = length; // the red line follows the newest sound
        TrackVersion++;
        if (!IsRecordingPaused)
            RecordingStatus = $"Recording {RecordingFormats.Name(ChosenFormat)}…  {RecordingFiles.FormatSize(_recorder.FileSize)}   {LevelAdvice()}".TrimEnd();

        // Something went wrong on the sound thread (most likely the disk is full).
        if (_recorder.TakeError() is { } error) FinishRecording(error);
    }

    /// <summary>Called when the window closes, so a running recording is saved properly.</summary>
    public void ShutdownRecording()
    {
        if (IsRecording) FinishRecording(problem: null);
        else CloseMicrophone();
        _player.Dispose();
        AudioRecorder.Shutdown();
    }

    // ------------------------------------------------------------------
    // The transport buttons: Pause, Play, Stop, Skip to start, Skip to end
    // (Record is StartRecordingCommand above)
    // ------------------------------------------------------------------

    /// <summary>True while a picked recording is playing or paused.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TransportPauseCommand), nameof(TransportStopCommand), nameof(TransportPlayCommand))]
    [NotifyPropertyChangedFor(nameof(IsPlayingNow))]
    private bool _isPlaying;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TransportPlayCommand))]
    [NotifyPropertyChangedFor(nameof(IsPlayingNow), nameof(IsSomethingPaused))]
    private bool _isPlaybackPaused;

    /// <summary>Lights up the Play button while sound is coming out.</summary>
    public bool IsPlayingNow => IsPlaying && !IsPlaybackPaused;

    /// <summary>Lights up the Pause button while the recording or the playing is paused.</summary>
    public bool IsSomethingPaused => IsRecordingPaused || IsPlaybackPaused;

    private bool CanPlay() => SelectedRecording is not null && !IsRecording && (!IsPlaying || IsPlaybackPaused);
    private bool CanPauseOrStop() => IsRecording || IsPlaying;
    private bool CanMoveOnTrack() => !IsRecording && TrackWaveform is not null;
    private bool CanSeek() => !IsRecording;

    /// <summary>Plays the picked recording from the line on the track (or carries on after Pause).</summary>
    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task TransportPlayAsync()
    {
        if (IsPlaying && IsPlaybackPaused)
        {
            _player.TogglePause();
            IsPlaybackPaused = false;
            RecordingStatus = "Playing…";
            return;
        }
        if (SelectedRecording is not { } recording) return;

        // At the very end, Play starts again from the beginning.
        var end = TrackWaveform?.Duration ?? recording.Duration ?? TimeSpan.MaxValue;
        var from = _cursor >= end - TimeSpan.FromSeconds(0.2) ? TimeSpan.Zero : _cursor;

        _player.Ended -= OnPlaybackEnded; // (only ever listen once)
        _player.Ended += OnPlaybackEnded;
        var problem = await _player.PlayAsync(recording.FilePath, from);
        if (problem is not null)
        {
            RecordingStatus = "Couldn't play it: " + problem;
            return;
        }

        _cursor = from;
        IsPlaying = true;
        IsPlaybackPaused = false;
        ShowTrackPosition = true;
        TrackPosition = from;
        RecordingStatus = $"Playing {recording.Name}…";
        _playbackTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => OnPlaybackTick());
        _playbackTimer.Start();
    }

    /// <summary>Pauses the recording or the playing; pressing it again carries on.</summary>
    [RelayCommand(CanExecute = nameof(CanPauseOrStop))]
    private void TransportPause()
    {
        if (IsRecording)
        {
            if (IsRecordingPaused) _recorder.Resume(); else _recorder.Pause();
            IsRecordingPaused = !IsRecordingPaused;
            RecordingStatus = IsRecordingPaused ? "Paused. Press Pause again to carry on in the same file." : "Recording…";
        }
        else if (IsPlaying)
        {
            _player.TogglePause();
            IsPlaybackPaused = !IsPlaybackPaused;
            RecordingStatus = IsPlaybackPaused ? "Paused. Press Play or Pause to carry on." : "Playing…";
        }
    }

    /// <summary>Stops the recording (and saves it), or stops playing.</summary>
    [RelayCommand(CanExecute = nameof(CanPauseOrStop))]
    private void TransportStop()
    {
        if (IsRecording) FinishRecording(problem: null);
        else if (IsPlaying)
        {
            StopPlayback();
            RecordingStatus = "Stopped.";
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveOnTrack))]
    private void SkipToStart() => SeekRecording(TimeSpan.Zero);

    [RelayCommand(CanExecute = nameof(CanMoveOnTrack))]
    private void SkipToEnd()
    {
        if (IsPlaying) StopPlayback();
        SeekRecording(TrackWaveform?.Duration ?? TimeSpan.Zero);
    }

    /// <summary>Moves the line on the track (clicked or dragged there): playing jumps there, or starts there next time.</summary>
    [RelayCommand(CanExecute = nameof(CanSeek))]
    private void SeekRecording(TimeSpan time)
    {
        _cursor = time;
        TrackPosition = time;
        ShowTrackPosition = true;
        RecordingClock = TimeRuler.Clock(time);
        if (IsPlaying) _player.Seek(time);
    }

    private void OnPlaybackTick()
    {
        if (!IsPlaying) return;
        TrackPosition = _player.Position;
        RecordingClock = TimeRuler.Clock(TrackPosition);
    }

    private void OnPlaybackEnded()
    {
        StopPlayback();
        RecordingStatus = "Finished playing.";
    }

    /// <summary>Stops playing; the line goes back to where playing started, ready to play again.</summary>
    private void StopPlayback()
    {
        _player.Stop();
        _playbackTimer?.Stop();
        IsPlaying = false;
        IsPlaybackPaused = false;
        TrackPosition = _cursor;
        RecordingClock = TimeRuler.Clock(_cursor);
    }

    // ------------------------------------------------------------------
    // The list of saved recordings
    // ------------------------------------------------------------------

    private void RefreshRecordings(string? select = null)
    {
        Recordings.Clear();
        try
        {
            foreach (var file in RecordingFiles.List(_paths.Recordings))
                Recordings.Add(new RecordingItemViewModel(file));
        }
        catch (Exception ex)
        {
            RecordingStatus = "Couldn't read the recordings folder: " + ex.Message;
        }
        if (select is not null)
            SelectedRecording = Recordings.FirstOrDefault(r => r.FilePath == select);
    }

    private bool CanChangeSelectedRecording() => SelectedRecording is not null && !IsShrinking;
    private bool CanShrinkSelectedRecording() => SelectedRecording is { CanShrink: true } && !IsShrinking;

    /// <summary>Lets go of a recording's file (stops playing it) before it is renamed, replaced or deleted.</summary>
    private void ReleaseRecording(string path)
    {
        if (_player.FilePath == path) StopPlayback();
        _waveforms.Remove(path);
    }

    /// <summary>Renames the recording's file (it stays in the recordings folder).</summary>
    [RelayCommand(CanExecute = nameof(CanChangeSelectedRecording))]
    private async Task RenameRecordingAsync()
    {
        if (SelectedRecording is not { } recording || Dialogs is null) return;
        if (IsRecording && recording.FilePath == _recorder.FilePath)
        {
            RecordingStatus = "Stop the recording before renaming it.";
            return;
        }

        var typed = await Dialogs.AskTextAsync("Rename recording", "New name for this recording:", recording.Name);
        if (typed is null) return;

        try
        {
            ReleaseRecording(recording.FilePath);
            var renamed = RecordingFiles.Rename(recording.FilePath, typed);
            RefreshRecordings(select: renamed);
            RecordingStatus = $"Renamed to {Path.GetFileNameWithoutExtension(renamed)}.";
        }
        catch (Exception ex)
        {
            RecordingStatus = "Couldn't rename it: " + ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(CanChangeSelectedRecording))]
    private async Task DeleteRecordingAsync()
    {
        if (SelectedRecording is not { } recording || Dialogs is null) return;
        if (IsRecording && recording.FilePath == _recorder.FilePath)
        {
            RecordingStatus = "Stop the recording before deleting it.";
            return;
        }
        if (!await Dialogs.ConfirmAsync("Delete recording", $"Delete \"{recording.Name}\"? This can't be undone.", "Delete")) return;

        try
        {
            ReleaseRecording(recording.FilePath);
            File.Delete(recording.FilePath);
            RefreshRecordings();
            RecordingStatus = $"Deleted {recording.Name}.";
        }
        catch (Exception ex)
        {
            RecordingStatus = "Couldn't delete it: " + ex.Message;
        }
    }

    /// <summary>
    /// Turns a .wav or .flac recording into an MP3: about a sixth of a .wav's size, and it plays
    /// on any phone or computer. Asks first, because the original file is replaced. The work (and
    /// the check of the new file) happens in Core's RecordingShrinker, in the background so the
    /// window keeps working; LameMp3Encoder does the actual MP3 encoding.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanShrinkSelectedRecording))]
    private async Task ShrinkRecordingAsync()
    {
        if (SelectedRecording is not { CanShrink: true } recording || Dialogs is null) return;
        if (IsRecording && recording.FilePath == _recorder.FilePath)
        {
            RecordingStatus = "Stop the recording before making it smaller.";
            return;
        }

        var newSize = recording.Duration is { } length
            ? "about " + RecordingFiles.FormatSize(RecordingShrinker.EstimateSize(length))
            : "a fraction of the size";
        var question =
            $"\"{recording.Name}\" will become an MP3 of {newSize}, instead of {RecordingFiles.FormatSize(recording.Size)}. " +
            "It will sound the same, and MP3s play on any phone or computer and in WhatsApp.\n\n" +
            $"The {recording.Format} file is then replaced by the MP3.";
        if (!await Dialogs.ConfirmAsync("Make smaller", question, "Make smaller")) return;

        IsShrinking = true;
        ReleaseRecording(recording.FilePath);
        // Progress<T> passes each report back to the window's thread, so the label can be updated.
        var progress = new Progress<double>(done => RecordingStatus = $"Making \"{recording.Name}\" smaller… {done:P0}");
        RecordingStatus = $"Making \"{recording.Name}\" smaller…";
        try
        {
            var mp3 = await Task.Run(() => RecordingShrinker.Shrink(recording.FilePath, LameMp3Encoder.Create, progress));
            RefreshRecordings(select: mp3);
            var mp3Size = RecordingFiles.FormatSize(new FileInfo(mp3).Length);
            RecordingStatus = $"Done: \"{recording.Name}\" is now an MP3 of {mp3Size} instead of {RecordingFiles.FormatSize(recording.Size)}.";
        }
        catch (Exception ex)
        {
            RecordingStatus = "Couldn't make it smaller (the original is untouched): " + ex.Message;
        }
        finally
        {
            IsShrinking = false;
        }
    }

    [RelayCommand]
    private void OpenRecordingsFolder() => OpenFolder(_paths.Recordings);
}
