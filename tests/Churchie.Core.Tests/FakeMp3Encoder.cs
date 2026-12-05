using Churchie.Core.Audio;

namespace Churchie.Core.Tests;

/// <summary>
/// A pretend MP3 encoder for tests. It keeps every sample it is given (so tests can check
/// the whole recording went in) and writes real MP3 frame headers with silent, empty frames,
/// one frame per 1152 samples, so the result passes the same checks as a real MP3.
/// Works for 48 000 samples a second: 128 kbps mono or 192 kbps stereo, like the app uses.
/// </summary>
public sealed class FakeMp3Encoder : IMp3Encoder
{
    public enum Fault { None, Garbage, TooShort }

    private const int SamplesPerFrame = 1152;
    private readonly byte[] _frame;
    private readonly Fault _fault;
    private long _pending; // samples per channel not yet "encoded" into a frame
    private long _frames;  // frames made so far

    public int SampleRate { get; }
    public int Channels { get; }
    public int KilobitsPerSecond { get; }
    public List<short> Received { get; } = new();
    public bool Finished { get; private set; }
    public bool Disposed { get; private set; }

    public FakeMp3Encoder(int sampleRate, int channels, int kbps, Fault fault = Fault.None)
    {
        SampleRate = sampleRate;
        Channels = channels;
        KilobitsPerSecond = kbps;
        _fault = fault;
        if (sampleRate != 48000) throw new ArgumentException("The pretend encoder only does 48 kHz.");

        // MPEG-1 Layer III at 48 kHz: a frame is 144 × bitrate / sample rate bytes.
        _frame = new byte[144 * kbps * 1000 / sampleRate];
        _frame[0] = 0xFF;
        _frame[1] = 0xFB; // sync, MPEG-1, Layer III, no checksum
        _frame[2] = (byte)((kbps == 128 ? 9 : 11) << 4 | 1 << 2); // bitrate index, 48 kHz
        _frame[3] = channels == 1 ? (byte)0xC0 : (byte)0x40;   // mono, or joint stereo
    }

    public void Encode(ReadOnlySpan<short> samples, Stream output)
    {
        if (_fault == Fault.Garbage)
        {
            output.Write("this is not an mp3"u8);
            return;
        }
        Received.AddRange(samples.ToArray());
        _pending += samples.Length / Channels;
        while (_pending >= SamplesPerFrame)
        {
            // A faulty encoder that "loses" every other frame makes an MP3 half as long.
            if (_fault != Fault.TooShort || _frames % 2 == 0) output.Write(_frame);
            _frames++;
            _pending -= SamplesPerFrame;
        }
    }

    public void Finish(Stream output)
    {
        Finished = true;
        // Like a real encoder: one more frame for what's left, and one of padding.
        if (_pending > 0) output.Write(_frame);
        output.Write(_frame);
    }

    public void Dispose() => Disposed = true;
}
