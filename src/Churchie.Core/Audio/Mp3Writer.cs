namespace Churchie.Core.Audio;

/// <summary>
/// Records straight into an MP3, at the same quality "Make smaller" uses (128 kbps for mono).
/// The encoding itself is done by an <see cref="IMp3Encoder"/> (LAME in the app), handed in
/// as a maker so this class can be tested without it.
///
/// An MP3 is a row of small, separate frames, so if the power goes off in the middle of a
/// recording, everything up to the last few seconds still plays.
/// </summary>
public sealed class Mp3Writer : IRecordingWriter
{
    private readonly Stream _stream;
    private readonly IMp3Encoder _encoder;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly short[] _converted = new short[4096];
    private long _samplesPerChannel;
    private bool _disposed;

    public Mp3Writer(string path, int sampleRate, int channels, Mp3EncoderMaker makeEncoder)
    {
        // The encoder first: if the MP3 maker is missing, no empty file is left behind.
        _encoder = makeEncoder(sampleRate, channels, RecordingShrinker.BitrateFor(channels));
        try
        {
            _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 65536);
        }
        catch
        {
            _encoder.Dispose();
            throw;
        }
        _sampleRate = sampleRate;
        _channels = channels;
    }

    /// <summary>Writes to any stream (used by the tests).</summary>
    public Mp3Writer(Stream stream, int sampleRate, int channels, Mp3EncoderMaker makeEncoder)
    {
        _encoder = makeEncoder(sampleRate, channels, RecordingShrinker.BitrateFor(channels));
        _stream = stream;
        _sampleRate = sampleRate;
        _channels = channels;
    }

    public TimeSpan Duration => TimeSpan.FromSeconds((double)_samplesPerChannel / _sampleRate);

    public long FileSize => _stream.Position;

    public void Write(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (samples.Length % _channels != 0)
            throw new ArgumentException("The number of samples must be a multiple of the number of channels.", nameof(samples));

        // The encoder takes 16-bit whole numbers, like a WAV: convert a piece at a time.
        var piece = _converted.Length - _converted.Length % _channels;
        while (!samples.IsEmpty)
        {
            var count = Math.Min(samples.Length, piece);
            for (var i = 0; i < count; i++) _converted[i] = Pcm.ToInt16(samples[i]);
            _encoder.Encode(_converted.AsSpan(0, count), _stream);
            _samplesPerChannel += count / _channels;
            samples = samples[count..];
        }
    }

    public void Flush()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _stream.Flush();
    }

    /// <summary>Writes the last bit of sound the encoder was holding back, and closes the file.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _encoder.Finish(_stream);
        }
        finally
        {
            _encoder.Dispose();
            _stream.Dispose();
        }
    }
}
