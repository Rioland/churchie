using System.Runtime.InteropServices;
using Churchie.Core.Audio;
using PortAudioSharp;
using PaStream = PortAudioSharp.Stream; // "Stream" alone would be confused with System.IO.Stream

namespace Churchie.App.Services;

/// <summary>A microphone (or other sound input) the computer offers.</summary>
public sealed record AudioInputDevice(int Index, string Name, int SampleRate, bool IsDefault)
{
    // Drop-down lists show whatever ToString() returns.
    public override string ToString() => IsDefault ? Name + " (default)" : Name;
}

/// <summary>
/// Records sound from a microphone into a file in the format chosen on the Record tab:
/// MP3 (small; encoded by LAME as the sound comes in), FLAC or WAV (see <see cref="RecordingFormat"/>).
/// While it records, it also fills a <see cref="Core.Audio.Waveform"/>, which the Record tab draws.
///
/// It uses PortAudio, a small free library that talks to the sound system on
/// Windows, macOS and Linux, so this one class works on all three.
///
/// How it works: once a microphone is opened, PortAudio calls <see cref="OnAudio"/>
/// many times a second on its own thread, each time with a small block of sound.
/// We measure how loud the block is (for the level meter) and, if a recording is
/// running and not paused, add it to the file.
/// </summary>
public sealed class AudioRecorder : IDisposable
{
    /// <summary>How often the file is pushed out to disk, so a power cut loses at most this much.</summary>
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(5);

    private static readonly object LibraryGate = new();
    private static bool _libraryReady;

    // _gate protects everything below: the sound thread and the window's thread both use it.
    private readonly object _gate = new();
    private PaStream? _stream;
    private PaStream.Callback? _callback; // kept in a field so it stays alive while PortAudio uses it
    private IRecordingWriter? _writer;
    private Waveform? _waveform;
    private float[] _block = new float[4096];
    private float _peak;          // loudest sample since TakePeaks, after the Recording level
    private float _rawPeak;       // the same, as the microphone gave it (before the Recording level)
    private bool _paused;
    private TimeSpan _flushedAt;
    private string? _error;
    private int _sampleRate;

    /// <summary>True while a microphone is open (checking the level, or recording).</summary>
    public bool IsOpen => _stream is not null;

    public bool IsRecording { get { lock (_gate) return _writer is not null; } }
    public bool IsPaused { get { lock (_gate) return _paused; } }

    /// <summary>The file being recorded, or null.</summary>
    public string? FilePath { get; private set; }

    /// <summary>Length of the recording so far (pauses not counted).</summary>
    public TimeSpan Duration { get { lock (_gate) return _writer?.Duration ?? TimeSpan.Zero; } }

    public long FileSize { get { lock (_gate) return _writer?.FileSize ?? 0; } }

    /// <summary>
    /// The shape of the current (or last) recording, growing as it records. It is kept after
    /// the recording stops, so the Record tab can go on showing it without reading the file.
    /// </summary>
    public Waveform? Waveform { get { lock (_gate) return _waveform; } }

    /// <summary>Samples per second of the open microphone (0 when none is open).</summary>
    public int SampleRate => _sampleRate;

    // Set by the window's thread, read by the sound thread: "volatile" makes sure the sound
    // thread always sees the newest value.
    private volatile float _multiplier = 1f;

    /// <summary>
    /// The Recording level in decibels (see <see cref="RecordingGain"/>): 0 keeps the sound as
    /// the microphone gives it, below 0 turns it down. It can change at any time, also while
    /// recording, like moving a fader on a sound desk.
    /// </summary>
    public double LevelDecibels
    {
        set => _multiplier = RecordingGain.ToMultiplier(value);
    }

    // ------------------------------------------------------------------
    // Finding microphones
    // ------------------------------------------------------------------

    /// <summary>
    /// Lists the microphones. PortAudio only looks for devices when it starts, so
    /// <paramref name="rescan"/> restarts it to notice a microphone that was just plugged in.
    /// Don't rescan while a microphone is open.
    /// </summary>
    public static List<AudioInputDevice> ListDevices(bool rescan = false)
    {
        lock (LibraryGate)
        {
            if (rescan && _libraryReady)
            {
                PortAudio.Terminate();
                _libraryReady = false;
            }
            EnsureLibrary();

            var devices = new List<AudioInputDevice>();
            var defaultIndex = PortAudio.DefaultInputDevice;
            if (defaultIndex == PortAudio.NoDevice) return devices;

            // Windows offers every microphone several times, once per sound system
            // (MME, DirectSound, WASAPI...). Showing only the default system's list
            // gives each microphone once.
            var system = PortAudio.GetDeviceInfo(defaultIndex).hostApi;

            for (var i = 0; i < PortAudio.DeviceCount; i++)
            {
                var info = PortAudio.GetDeviceInfo(i);
                if (info.maxInputChannels < 1 || info.hostApi != system) continue;
                var name = string.IsNullOrWhiteSpace(info.name) ? $"Microphone {i + 1}" : info.name.Trim();
                devices.Add(new AudioInputDevice(i, name, (int)Math.Round(info.defaultSampleRate), i == defaultIndex));
            }

            // Default microphone first.
            return devices.OrderByDescending(d => d.IsDefault).ToList();
        }
    }

    private static void EnsureLibrary()
    {
        if (_libraryReady) return;
        PortAudio.Initialize();
        _libraryReady = true;
    }

    /// <summary>Call once when the app closes, after every recorder is disposed.</summary>
    public static void Shutdown()
    {
        lock (LibraryGate)
        {
            if (!_libraryReady) return;
            try { PortAudio.Terminate(); } catch (PortAudioException) { /* closing anyway */ }
            _libraryReady = false;
        }
    }

    // ------------------------------------------------------------------
    // Listening and recording
    // ------------------------------------------------------------------

    /// <summary>Opens the microphone and starts measuring its level. Nothing is saved yet.</summary>
    public void Open(AudioInputDevice device)
    {
        if (IsOpen) return;

        lock (LibraryGate) EnsureLibrary();
        var info = PortAudio.GetDeviceInfo(device.Index);

        var input = new StreamParameters
        {
            device = device.Index,
            channelCount = 1,                               // mono: right for speech, and half the file size
            sampleFormat = SampleFormat.Float32,            // samples arrive as numbers from -1 to +1
            suggestedLatency = info.defaultHighInputLatency, // bigger blocks: no need to be instant, and fewer glitches
            hostApiSpecificStreamInfo = IntPtr.Zero,
        };

        _sampleRate = device.SampleRate > 0 ? device.SampleRate : 44100;
        _callback = OnAudio;
        lock (_gate) { _peak = 0; _rawPeak = 0; _error = null; }

        var stream = new PaStream(
            inParams: input,
            outParams: null,
            sampleRate: _sampleRate,
            framesPerBuffer: PortAudio.FramesPerBufferUnspecified,
            streamFlags: StreamFlags.ClipOff,
            callback: _callback,
            userData: IntPtr.Zero);

        try
        {
            stream.Start();
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        _stream = stream;
    }

    /// <summary>Starts saving the sound to a new file in the chosen format. The microphone must be open.</summary>
    /// <exception cref="InvalidOperationException">For MP3: the MP3 maker (LAME) is missing.</exception>
    public void StartRecording(string path, RecordingFormat format)
    {
        if (!IsOpen) throw new InvalidOperationException("Open a microphone first.");

        var writer = RecordingFormats.CreateWriter(format, path, _sampleRate, LameMp3Encoder.Create);
        lock (_gate)
        {
            if (_writer is not null) { writer.Dispose(); throw new InvalidOperationException("Already recording."); }
            _writer = writer;
            _waveform = new Waveform(_sampleRate);
            _paused = false;
            _flushedAt = TimeSpan.Zero;
            _error = null;
        }
        FilePath = path;
    }

    public void Pause() { lock (_gate) _paused = true; }
    public void Resume() { lock (_gate) _paused = false; }

    /// <summary>Finishes the file (the microphone stays open). Returns the file's path, or null if nothing was recording.</summary>
    public string? StopRecording()
    {
        IRecordingWriter? writer;
        lock (_gate)
        {
            writer = _writer;
            _writer = null;
            _paused = false;
        }
        if (writer is null) return null;

        writer.Dispose(); // writes the last bit of sound, completes the header and closes the file
        var path = FilePath;
        FilePath = null;
        return path;
    }

    /// <summary>Stops recording (if any) and lets go of the microphone.</summary>
    public void Close()
    {
        var stream = _stream;
        _stream = null;
        if (stream is not null)
        {
            // Stop waits for the sound thread to finish its last block. If the microphone
            // was unplugged this can fail; we still want to close the file below.
            try { stream.Stop(); } catch (PortAudioException) { }
            try { stream.Dispose(); } catch (PortAudioException) { }
        }
        StopRecording();
        _callback = null;
    }

    /// <summary>
    /// The loudest moment since the last call (0..1), for the level meter: after the Recording
    /// level (what goes into the file), and as the microphone gave it (before).
    /// </summary>
    public (float Recorded, float Microphone) TakePeaks()
    {
        lock (_gate)
        {
            var peaks = (_peak, _rawPeak);
            _peak = 0;
            _rawPeak = 0;
            return peaks;
        }
    }

    /// <summary>A problem that happened on the sound thread (e.g. disk full), or null. Reading it clears it.</summary>
    public string? TakeError()
    {
        lock (_gate)
        {
            var error = _error;
            _error = null;
            return error;
        }
    }

    /// <summary>Called by PortAudio on its own thread with each new block of sound.</summary>
    private StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frameCount,
        ref StreamCallbackTimeInfo timeInfo, StreamCallbackFlags statusFlags, IntPtr userData)
    {
        // An exception must never escape into PortAudio (it would crash the app), so catch everything.
        try
        {
            if (input == IntPtr.Zero || frameCount == 0) return StreamCallbackResult.Continue;

            var count = (int)frameCount;
            if (_block.Length < count) _block = new float[count];
            Marshal.Copy(input, _block, 0, count);
            var samples = _block.AsSpan(0, count);

            // Measure the microphone as it is, then turn it down (or up) by the Recording level.
            // Everything after this (meter, waveform, file) gets the changed sound.
            var rawPeak = AudioLevel.Peak(samples);
            RecordingGain.Apply(samples, _multiplier);
            var peak = AudioLevel.Peak(samples);

            lock (_gate)
            {
                if (peak > _peak) _peak = peak;
                if (rawPeak > _rawPeak) _rawPeak = rawPeak;
                if (_writer is null || _paused) return StreamCallbackResult.Continue;

                _writer.Write(samples);
                _waveform?.Add(samples);
                if (_writer.Duration - _flushedAt >= FlushInterval)
                {
                    _writer.Flush();
                    _flushedAt = _writer.Duration;
                }
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _error = ex.Message;
                _paused = true; // don't keep hammering a full disk; the window will stop and report
            }
        }
        return StreamCallbackResult.Continue;
    }

    public void Dispose() => Close();
}
