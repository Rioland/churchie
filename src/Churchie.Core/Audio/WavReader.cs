using System.Buffers.Binary;

namespace Churchie.Core.Audio;

/// <summary>
/// Reads the samples of a 16-bit .wav file, such as the recordings Churchie made before it
/// switched to .flac. Used to convert them (see <see cref="RecordingShrinker"/>).
/// </summary>
public sealed class WavReader : IDisposable
{
    private readonly Stream _stream;
    private long _bytesLeft;
    private byte[] _buffer = new byte[65536];

    public int SampleRate { get; }
    public int Channels { get; }

    /// <summary>Samples per channel in the file.</summary>
    public long TotalSamples { get; }

    public WavReader(string path) : this(File.OpenRead(path)) { }

    /// <exception cref="InvalidDataException">Not a .wav file, or not plain 16-bit sound.</exception>
    public WavReader(Stream stream)
    {
        _stream = stream;
        try
        {
            (SampleRate, Channels, TotalSamples, _bytesLeft) = ReadHeader(stream);
        }
        catch
        {
            stream.Dispose(); // don't leave the file open (Windows wouldn't let it be deleted)
            throw;
        }
    }

    /// <summary>Reads the header and leaves the stream at the first sample.</summary>
    private static (int SampleRate, int Channels, long TotalSamples, long Bytes) ReadHeader(Stream stream)
    {
        var channels = 0;
        var sampleRate = 0;
        Span<byte> riff = stackalloc byte[12];
        if (stream.ReadAtLeast(riff, 12, throwOnEndOfStream: false) < 12 ||
            !riff[..4].SequenceEqual("RIFF"u8) || !riff[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("This isn't a .wav file.");

        // A .wav file is a list of "chunks": "fmt " says what the sound is like, "data" holds it.
        var haveFormat = false;
        Span<byte> chunkHeader = stackalloc byte[8];
        while (true)
        {
            if (stream.ReadAtLeast(chunkHeader, 8, throwOnEndOfStream: false) < 8)
                throw new InvalidDataException("This .wav file has no sound in it.");
            var id = chunkHeader[..4];
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);

            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16) throw new InvalidDataException("This .wav file is damaged (format information too short).");
                var format = new byte[size];
                stream.ReadExactly(format);
                var kind = BinaryPrimitives.ReadUInt16LittleEndian(format);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(format.AsSpan(2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(format.AsSpan(4));
                var bits = BinaryPrimitives.ReadUInt16LittleEndian(format.AsSpan(14));
                // 1 = plain PCM; 0xFFFE = "extensible", which for 16-bit is the same thing.
                if (kind is not (1 or 0xFFFE) || bits != 16 || channels is < 1 or > 8 || sampleRate <= 0)
                    throw new InvalidDataException("Only plain 16-bit .wav files can be made smaller.");
                haveFormat = true;
                if (size % 2 == 1) stream.ReadByte(); // chunks are padded to an even length
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!haveFormat) throw new InvalidDataException("This .wav file is damaged (no format information).");
                // A recording cut off by a power failure may still say "0 bytes": then trust the file's real size.
                var rest = stream.Length - stream.Position;
                var bytes = size == 0 || size > rest ? rest : size;
                bytes -= bytes % (2 * channels); // whole sample frames only
                return (sampleRate, channels, bytes / (2 * channels), bytes);
            }
            else
            {
                stream.Seek(size + size % 2, SeekOrigin.Current); // some other chunk: skip it
            }
        }
    }

    /// <summary>Reads up to <paramref name="samples"/>.Length samples (channels interleaved). Returns how many, 0 at the end.</summary>
    public int Read(Span<short> samples)
    {
        var wanted = (int)Math.Min(samples.Length - samples.Length % Channels, _bytesLeft / 2);
        if (wanted <= 0) return 0;
        if (_buffer.Length < wanted * 2) _buffer = new byte[wanted * 2];

        var read = _stream.ReadAtLeast(_buffer.AsSpan(0, wanted * 2), wanted * 2, throwOnEndOfStream: false);
        var count = read / 2;
        count -= count % Channels;
        for (var i = 0; i < count; i++) samples[i] = BinaryPrimitives.ReadInt16LittleEndian(_buffer.AsSpan(2 * i));
        _bytesLeft -= count * 2;
        if (count == 0) _bytesLeft = 0;
        return count;
    }

    public void Dispose() => _stream.Dispose();
}
