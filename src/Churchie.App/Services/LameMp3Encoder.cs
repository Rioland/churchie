using System.Reflection;
using System.Runtime.InteropServices;
using Churchie.Core.Audio;

namespace Churchie.App.Services;

/// <summary>
/// Makes MP3s with LAME, the free MP3 encoder (also used by Audacity and many others).
///
/// LAME is written in C, so it isn't part of the .NET program; it is a separate library file:
///   Windows: libmp3lame.dll next to Churchie.exe
///   macOS:   libmp3lame.dylib inside Churchie.app
///   Linux:   the system's copy (package "libmp3lame0", which comes with VLC)
/// The Windows and Mac files are built from LAME's source by build/build-lame.sh.
///
/// "DllImport" lines below tell .NET which C functions to call in that library.
/// </summary>
public sealed class LameMp3Encoder : IMp3Encoder
{
    // The name the DllImport lines use. Resolve() below turns it into the real file for each system.
    private const string Library = "mp3lame";

    // Values from LAME's lame.h.
    private const int ModeJointStereo = 1;
    private const int ModeMono = 3;
    private const int VbrOff = 0;      // constant bitrate: every second of sound takes the same space
    private const int HighQuality = 2; // LAME's scale goes from 0 (slowest) to 9 (fastest); 2 is "near best"

    private readonly int _channels;
    private IntPtr _lame;              // LAME's own settings and state, which it keeps for us
    private byte[] _mp3 = new byte[16 * 1024]; // where LAME puts the MP3 data; grows if needed

    static LameMp3Encoder()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LameMp3Encoder).Assembly, Resolve);
        }
        catch (InvalidOperationException)
        {
            // Another part of the program already set one for this assembly; .NET's normal search is used.
        }
    }

    /// <summary>
    /// Makes an encoder (this matches Core's <see cref="Mp3EncoderMaker"/>). If the LAME library
    /// can't be found, says how to fix that in words the operator can act on.
    /// </summary>
    public static IMp3Encoder Create(int sampleRate, int channels, int kilobitsPerSecond)
    {
        try
        {
            return new LameMp3Encoder(sampleRate, channels, kilobitsPerSecond);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new InvalidOperationException(OperatingSystem.IsLinux()
                ? "The MP3 maker isn't installed. Open a Terminal and type: sudo apt install libmp3lame0"
                : "The MP3 maker (libmp3lame) is missing from this copy of Churchie. Please download and install Churchie again.");
        }
    }

    private LameMp3Encoder(int sampleRate, int channels, int kilobitsPerSecond)
    {
        _channels = channels;
        _lame = lame_init(); // the first call into the library: this is where a missing library shows up
        if (_lame == IntPtr.Zero) throw new InvalidOperationException("The MP3 maker couldn't start.");

        try
        {
            Check(lame_set_in_samplerate(_lame, sampleRate));
            Check(lame_set_num_channels(_lame, channels));
            Check(lame_set_mode(_lame, channels == 1 ? ModeMono : ModeJointStereo));
            Check(lame_set_VBR(_lame, VbrOff));
            Check(lame_set_brate(_lame, kilobitsPerSecond));
            Check(lame_set_quality(_lame, HighQuality));
            // No summary frame at the start: it's only useful for files whose bitrate changes.
            Check(lame_set_bWriteVbrTag(_lame, 0));
            Check(lame_init_params(_lame));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public unsafe void Encode(ReadOnlySpan<short> samples, Stream output)
    {
        var perChannel = samples.Length / _channels;
        if (perChannel == 0) return;
        // LAME's own rule for the most MP3 data a call can produce: 1.25 × samples + 7200 bytes.
        MakeRoom(perChannel * 5 / 4 + 7200);

        int written;
        // "fixed" holds the arrays still in memory while C code reads and writes them.
        fixed (short* pcm = samples)
        fixed (byte* mp3 = _mp3)
        {
            written = _channels == 1
                ? lame_encode_buffer(_lame, pcm, pcm, perChannel, mp3, _mp3.Length)
                : lame_encode_buffer_interleaved(_lame, pcm, perChannel, mp3, _mp3.Length);
        }
        if (written < 0) throw new InvalidOperationException($"The MP3 maker stopped (LAME error {written}).");
        output.Write(_mp3, 0, written);
    }

    public unsafe void Finish(Stream output)
    {
        MakeRoom(7200);
        int written;
        fixed (byte* mp3 = _mp3)
            written = lame_encode_flush(_lame, mp3, _mp3.Length);
        if (written < 0) throw new InvalidOperationException($"The MP3 maker stopped (LAME error {written}).");
        output.Write(_mp3, 0, written);
    }

    public void Dispose()
    {
        if (_lame == IntPtr.Zero) return;
        lame_close(_lame);
        _lame = IntPtr.Zero;
    }

    private void MakeRoom(int bytes)
    {
        if (_mp3.Length < bytes) _mp3 = new byte[bytes];
    }

    /// <summary>LAME's settings functions return a negative number when a value isn't allowed.</summary>
    private static void Check(int result)
    {
        if (result < 0) throw new InvalidOperationException($"The MP3 maker didn't accept its settings (LAME error {result}).");
    }

    /// <summary>Finds the LAME library file: the copy that ships with Churchie first, then the system's.</summary>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library) return IntPtr.Zero; // not ours: let .NET look as usual

        var here = AppContext.BaseDirectory;
        string[] candidates;
        if (OperatingSystem.IsWindows())
            candidates = new[] { Path.Combine(here, "libmp3lame.dll"), "libmp3lame.dll" };
        else if (OperatingSystem.IsMacOS())
            candidates = new[] { Path.Combine(here, "libmp3lame.dylib"), "/opt/homebrew/lib/libmp3lame.dylib", "/usr/local/lib/libmp3lame.dylib" };
        else
            candidates = new[] { "libmp3lame.so.0", "libmp3lame.so" };

        foreach (var candidate in candidates)
            if (NativeLibrary.TryLoad(candidate, out var handle))
                return handle;
        return IntPtr.Zero; // .NET then throws DllNotFoundException, which Create() explains
    }

    // ---- The C functions in LAME that Churchie uses (see lame.h in LAME's source) ----

    [DllImport(Library)] private static extern IntPtr lame_init();
    [DllImport(Library)] private static extern int lame_set_in_samplerate(IntPtr lame, int samplesPerSecond);
    [DllImport(Library)] private static extern int lame_set_num_channels(IntPtr lame, int channels);
    [DllImport(Library)] private static extern int lame_set_mode(IntPtr lame, int mode);
    [DllImport(Library)] private static extern int lame_set_VBR(IntPtr lame, int vbrMode);
    [DllImport(Library)] private static extern int lame_set_brate(IntPtr lame, int kilobitsPerSecond);
    [DllImport(Library)] private static extern int lame_set_quality(IntPtr lame, int quality);
    [DllImport(Library)] private static extern int lame_set_bWriteVbrTag(IntPtr lame, int write);
    [DllImport(Library)] private static extern int lame_init_params(IntPtr lame);
    [DllImport(Library)] private static extern unsafe int lame_encode_buffer(IntPtr lame, short* left, short* right, int samplesPerChannel, byte* mp3, int mp3Size);
    [DllImport(Library)] private static extern unsafe int lame_encode_buffer_interleaved(IntPtr lame, short* leftAndRight, int samplesPerChannel, byte* mp3, int mp3Size);
    [DllImport(Library)] private static extern unsafe int lame_encode_flush(IntPtr lame, byte* mp3, int mp3Size);
    [DllImport(Library)] private static extern int lame_close(IntPtr lame);
}
