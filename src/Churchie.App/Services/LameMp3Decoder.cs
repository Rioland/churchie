using System.Runtime.InteropServices;
using Churchie.Core.Audio;

namespace Churchie.App.Services;

/// <summary>
/// Reads an MP3 back into sound with LAME's decoder ("hip"), which is part of the same
/// library as the encoder. Only used to draw an MP3 recording's waveform on the Record tab;
/// VLC does the playing.
///
/// LAME is fed the file a kilobyte at a time and gives back one MP3 frame of sound
/// (1152 samples) per call, keeping what it hasn't used yet for the next call.
/// </summary>
public sealed class LameMp3Decoder : IMp3Decoder
{
    private const string Library = LameLibrary.Name;

    private readonly FileStream _file;
    private readonly byte[] _input = new byte[1024];
    private readonly byte[] _frameInfo = new byte[128]; // LAME's mp3data_struct; see FrameInfo below
    private IntPtr _hip;     // LAME's decoder state, which it keeps for us
    private bool _ended;

    static LameMp3Decoder() => LameLibrary.Register();

    /// <summary>Opens an MP3 for decoding (this matches Core's <see cref="Mp3DecoderMaker"/>).</summary>
    public static IMp3Decoder Open(string path)
    {
        try
        {
            return new LameMp3Decoder(path);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new InvalidOperationException(LameLibrary.MissingMessage);
        }
    }

    private LameMp3Decoder(string path)
    {
        _file = File.OpenRead(path);
        try
        {
            SkipId3Tag();
            _hip = hip_decode_init(); // the first call into the library: this is where a missing library shows up
            if (_hip == IntPtr.Zero) throw new InvalidOperationException("The MP3 reader couldn't start.");
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public int SampleRate { get; private set; }
    public int Channels { get; private set; }

    public int Decode(short[] left, short[] right)
    {
        if (_ended) return 0;
        if (left.Length < 1152 || right.Length < 1152)
            throw new ArgumentException("Give the decoder room for at least one MP3 frame (1152 samples).");

        // First, sound LAME can still make from what it was given before; then feed it more.
        var got = Call(0, left, right);
        while (got == 0)
        {
            var read = _file.Read(_input, 0, _input.Length);
            got = Call(read, left, right);
            if (read == 0) break; // the end of the file: that was LAME's last chance to give something back
        }

        if (got <= 0) // 0: nothing left; -1: the rest of the file isn't readable MP3
        {
            _ended = true;
            return 0;
        }
        return got;
    }

    private unsafe int Call(int length, short[] left, short[] right)
    {
        int got;
        fixed (byte* input = _input)
        fixed (short* l = left)
        fixed (short* r = right)
        fixed (byte* info = _frameInfo)
        {
            got = hip_decode1_headers(_hip, input, (nuint)length, l, r, info);
        }

        // The frame's details. The first three numbers of mp3data_struct are header_parsed,
        // stereo (the number of channels) and samplerate; each is a 4-byte int on every system.
        if (got > 0 && BitConverter.ToInt32(_frameInfo, 0) == 1)
        {
            Channels = BitConverter.ToInt32(_frameInfo, 4);
            SampleRate = BitConverter.ToInt32(_frameInfo, 8);
        }
        return got;
    }

    /// <summary>
    /// MP3s from other programs often start with an "ID3" tag (title, artist, cover picture).
    /// It isn't sound, and a cover picture can confuse the decoder, so jump over it.
    /// </summary>
    private void SkipId3Tag()
    {
        Span<byte> header = stackalloc byte[10];
        if (_file.Read(header) == 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3')
        {
            // The tag's size is stored 7 bits per byte (so it never looks like the start of an MP3 frame).
            var size = (header[6] & 0x7F) << 21 | (header[7] & 0x7F) << 14 | (header[8] & 0x7F) << 7 | header[9] & 0x7F;
            var footer = (header[5] & 0x10) != 0 ? 10 : 0;
            _file.Position = 10 + size + footer;
        }
        else
        {
            _file.Position = 0;
        }
    }

    public void Dispose()
    {
        if (_hip != IntPtr.Zero)
        {
            hip_decode_exit(_hip);
            _hip = IntPtr.Zero;
        }
        _file.Dispose();
    }

    // ---- The C functions in LAME that this uses (see lame.h in LAME's source) ----

    [DllImport(Library)] private static extern IntPtr hip_decode_init();
    [DllImport(Library)] private static extern int hip_decode_exit(IntPtr hip);
    [DllImport(Library)] private static extern unsafe int hip_decode1_headers(IntPtr hip, byte* mp3, nuint length, short* left, short* right, byte* frameInfo);
}
