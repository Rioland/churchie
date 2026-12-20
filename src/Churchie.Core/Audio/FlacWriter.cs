using System.Numerics;
using System.Security.Cryptography;

namespace Churchie.Core.Audio;

/// <summary>
/// Writes sound to a .flac file: "lossless" compression, like a zip file for sound.
/// Playing it gives back exactly the same samples a .wav would hold, so the quality is
/// identical, but a spoken recording takes roughly half the space.
///
/// How the compression works, in short. Sound changes smoothly, so each sample can be
/// guessed quite well from the few before it (for example "it will carry on in the same
/// direction"). We store only the small "miss" between the guess and the real sample, and
/// small numbers take few bits. The sound is cut into blocks of 4096 samples; for each block
/// we try a few guessing rules and keep whichever gives the smallest file. The format is
/// FLAC's own, so every player that knows .flac (Windows 10+, macOS, phones, VLC) plays it.
///
/// Like <see cref="WavWriter"/>, blocks go to disk as they are made, and <see cref="Flush"/>
/// pushes them out every few seconds: if the power fails mid-sermon, the file still plays
/// up to that point. The total length in the file's header is only filled in by
/// <see cref="Dispose"/>; until then it says "unknown", which players handle fine.
/// </summary>
public sealed class FlacWriter : IRecordingWriter
{
    /// <summary>Samples per block (per channel). 4096 is what the flac program itself uses.</summary>
    public const int BlockSize = 4096;

    private const int BitsPerSample = 16;
    private const int MaxFixedOrder = 4;   // the "guessing rules" FLAC offers (see Residual below)
    private const int MaxPartitionOrder = 8;
    private const int MaxRiceParameter = 14;
    private const int StreamInfoHeaderPosition = 4; // straight after "fLaC"

    private readonly Stream _stream;
    private readonly short[] _pending;    // samples waiting to fill the next block (channels interleaved)
    private int _pendingFrames;           // how many sample frames (one sample per channel) are waiting
    private long _framesWritten;          // sample frames already encoded into blocks
    private uint _blockNumber;
    private int _minBlockBytes = int.MaxValue;
    private int _maxBlockBytes;
    private readonly IncrementalHash? _md5;
    private bool _disposed;

    // Reused for every block, so recording doesn't keep asking for new memory.
    private readonly BitWriter _bits = new();
    private readonly int[] _channelSamples = new int[BlockSize];
    private readonly int[] _residual = new int[BlockSize];
    private readonly uint[] _folded = new uint[BlockSize];
    private readonly int[] _riceParameters = new int[1 << MaxPartitionOrder];
    private readonly int[] _bestRiceParameters = new int[1 << MaxPartitionOrder];
    private readonly byte[] _md5Bytes = new byte[BlockSize * 2 * 8];

    // How this file's sample rate is written in every block header (see SampleRateCode).
    private readonly uint _rateCode;
    private readonly uint _rateExtra;
    private readonly int _rateExtraBits;

    public int SampleRate { get; }
    public int Channels { get; }

    /// <summary>How much sound has been written so far.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)(_framesWritten + _pendingFrames) / SampleRate);

    /// <summary>Size of the file so far, in bytes.</summary>
    public long FileSize => _stream.Position;

    public FlacWriter(string path, int sampleRate, int channels = 1)
        : this(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 65536), sampleRate, channels)
    {
    }

    /// <param name="stream">Must allow seeking, so the header can be completed at the end.</param>
    public FlacWriter(Stream stream, int sampleRate, int channels = 1)
    {
        if (!stream.CanSeek) throw new ArgumentException("The stream must support seeking.", nameof(stream));
        if (sampleRate is <= 0 or > 655350) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(channels), "FLAC allows 1 to 8 channels.");

        _stream = stream;
        SampleRate = sampleRate;
        Channels = channels;
        _pending = new short[BlockSize * channels];
        (_rateCode, _rateExtra, _rateExtraBits) = SampleRateCode(sampleRate);

        // A checksum of all the sound, stored in the header so tools can check the file is intact.
        // (Some locked-down computers forbid MD5; the file is just as good without it.)
        try { _md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5); }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException) { _md5 = null; }

        _stream.Write("fLaC"u8);
        WriteStreamInfo(finished: false);
    }

    /// <summary>Adds sound from a microphone (numbers from -1.0 to +1.0, channels interleaved).</summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Converted in small pieces; each piece holds whole sample frames (one sample per channel).
        Span<short> converted = stackalloc short[512 - 512 % Channels];
        while (!samples.IsEmpty)
        {
            var count = Math.Min(samples.Length, converted.Length);
            for (var i = 0; i < count; i++) converted[i] = Pcm.ToInt16(samples[i]);
            Write(converted[..count]);
            samples = samples[count..];
        }
    }

    /// <summary>Adds 16-bit samples (channels interleaved: left, right, left, right…).</summary>
    public void Write(ReadOnlySpan<short> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (samples.Length % Channels != 0)
            throw new ArgumentException("The number of samples must be a multiple of the number of channels.", nameof(samples));

        while (!samples.IsEmpty)
        {
            var room = (BlockSize - _pendingFrames) * Channels;
            var count = Math.Min(room, samples.Length);
            samples[..count].CopyTo(_pending.AsSpan(_pendingFrames * Channels));
            _pendingFrames += count / Channels;
            samples = samples[count..];

            if (_pendingFrames == BlockSize) EncodePendingBlock();
        }
    }

    /// <summary>Saves everything encoded so far to disk (call every few seconds while recording).</summary>
    public void Flush()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _stream.Flush();
    }

    /// <summary>Encodes the last, shorter block, completes the header and closes the file.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            if (_pendingFrames > 0) EncodePendingBlock();
            _stream.Position = StreamInfoHeaderPosition; // rewrite the header block in place
            WriteStreamInfo(finished: true);
            _stream.Seek(0, SeekOrigin.End);
            _stream.Flush();
        }
        finally
        {
            _disposed = true;
            _md5?.Dispose();
            _stream.Dispose();
        }
    }

    // ------------------------------------------------------------------
    // The header ("STREAMINFO"): sample rate, channels, total length, checksum
    // ------------------------------------------------------------------

    private void WriteStreamInfo(bool finished)
    {
        var w = new BitWriter();
        w.Write(1, 1);                       // this is the last header block
        w.Write(0, 7);                       // block type 0 = STREAMINFO
        w.Write(34, 24);                     // its length in bytes
        w.Write(BlockSize, 16);              // smallest block (the last one may be shorter)
        w.Write(BlockSize, 16);              // largest block
        var blocks = finished && _maxBlockBytes > 0;
        w.Write(blocks ? (uint)_minBlockBytes : 0, 24); // 0 = unknown
        w.Write(blocks ? (uint)_maxBlockBytes : 0, 24);
        w.Write((uint)SampleRate, 20);
        w.Write((uint)(Channels - 1), 3);
        w.Write(BitsPerSample - 1, 5);
        var total = finished ? (ulong)_framesWritten : 0; // 0 = unknown, until the recording is finished
        w.Write((uint)(total >> 32), 4);
        w.Write((uint)total, 32);
        var md5 = finished && _md5 is not null ? _md5.GetHashAndReset() : new byte[16]; // all zeros = no checksum
        foreach (var b in md5) w.Write(b, 8);
        _stream.Write(w.Bytes);
    }

    // ------------------------------------------------------------------
    // Blocks ("frames")
    // ------------------------------------------------------------------

    private void EncodePendingBlock()
    {
        var blockSize = _pendingFrames;
        AddToChecksum(blockSize);

        var w = _bits;
        w.Clear();

        // Block header
        w.Write(0b11111111111110, 14);       // sync code: "a block starts here"
        w.Write(0, 1);
        w.Write(0, 1);                       // every block has the same size (except the last)
        var (sizeCode, sizeExtraBits) = BlockSizeCode(blockSize);
        w.Write(sizeCode, 4);
        w.Write(_rateCode, 4);
        w.Write((uint)(Channels - 1), 4);    // channels stored separately
        w.Write(0b100, 3);                   // 16 bits per sample
        w.Write(0, 1);
        WriteBlockNumber(w, _blockNumber);
        if (sizeExtraBits > 0) w.Write((uint)(blockSize - 1), sizeExtraBits);
        if (_rateExtraBits > 0) w.Write(_rateExtra, _rateExtraBits);
        w.Write(FlacCrc.Crc8(w.Bytes), 8);

        // One "subframe" per channel
        for (var channel = 0; channel < Channels; channel++)
        {
            for (var i = 0; i < blockSize; i++) _channelSamples[i] = _pending[i * Channels + channel];
            EncodeSubframe(w, _channelSamples.AsSpan(0, blockSize));
        }

        w.AlignToByte();
        w.Write(FlacCrc.Crc16(w.Bytes), 16);

        _stream.Write(w.Bytes);
        _minBlockBytes = Math.Min(_minBlockBytes, w.ByteCount);
        _maxBlockBytes = Math.Max(_maxBlockBytes, w.ByteCount);
        _framesWritten += blockSize;
        _blockNumber++;
        _pendingFrames = 0;
    }

    /// <summary>Stores one channel of one block in whichever of FLAC's three ways is smallest.</summary>
    private void EncodeSubframe(BitWriter w, ReadOnlySpan<int> x)
    {
        var n = x.Length;

        // 1. Silence (or any steady value): store the value once.
        if (AllSame(x))
        {
            w.Write(0, 1);
            w.Write(0b000000, 6);            // CONSTANT
            w.Write(0, 1);
            w.WriteSigned(x[0], BitsPerSample);
            return;
        }

        // 2. A guessing rule plus the small misses ("FIXED" prediction, see Residual).
        var order = BestFixedOrder(x);
        var residual = _residual.AsSpan(0, n - order);
        Residual(x, order, residual);
        var (partitionOrder, riceBits) = BestRiceCoding(residual, n, order);
        long fixedBits = 8 + order * BitsPerSample + 2 + 4 + riceBits;

        // 3. The samples as they are ("VERBATIM"), for sound too noisy to guess.
        long verbatimBits = 8 + (long)n * BitsPerSample;

        if (verbatimBits <= fixedBits)
        {
            w.Write(0, 1);
            w.Write(0b000001, 6);            // VERBATIM
            w.Write(0, 1);
            foreach (var sample in x) w.WriteSigned(sample, BitsPerSample);
            return;
        }

        w.Write(0, 1);
        w.Write((uint)(0b001000 | order), 6); // FIXED, with the rule's number
        w.Write(0, 1);
        for (var i = 0; i < order; i++) w.WriteSigned(x[i], BitsPerSample); // the first samples, as they are
        WriteResidual(w, residual, n, order, partitionOrder);
    }

    private static bool AllSame(ReadOnlySpan<int> x)
    {
        for (var i = 1; i < x.Length; i++)
            if (x[i] != x[0]) return false;
        return true;
    }

    /// <summary>
    /// The guessing rules FLAC calls "fixed predictors". Rule 0 guesses 0; rule 1 guesses the
    /// previous sample again; rule 2 guesses the sound carries on in the same direction; rules
    /// 3 and 4 also follow how fast the direction is changing. The "residual" is what's left
    /// after the guess: sample minus guess.
    /// </summary>
    private static int ResidualAt(ReadOnlySpan<int> x, int i, int order) => order switch
    {
        0 => x[i],
        1 => x[i] - x[i - 1],
        2 => x[i] - 2 * x[i - 1] + x[i - 2],
        3 => x[i] - 3 * x[i - 1] + 3 * x[i - 2] - x[i - 3],
        _ => x[i] - 4 * x[i - 1] + 6 * x[i - 2] - 4 * x[i - 3] + x[i - 4],
    };

    private static void Residual(ReadOnlySpan<int> x, int order, Span<int> residual)
    {
        for (var i = order; i < x.Length; i++) residual[i - order] = ResidualAt(x, i, order);
    }

    /// <summary>The rule whose misses add up to the least (a good sign it will take the fewest bits).</summary>
    private static int BestFixedOrder(ReadOnlySpan<int> x)
    {
        var maxOrder = Math.Min(MaxFixedOrder, x.Length - 1);
        var best = 0;
        var bestTotal = long.MaxValue;
        for (var order = 0; order <= maxOrder; order++)
        {
            long total = 0;
            for (var i = maxOrder; i < x.Length; i++) total += Math.Abs(ResidualAt(x, i, order)); // same samples for every rule
            if (total < bestTotal)
            {
                bestTotal = total;
                best = order;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------
    // Rice coding: a compact way to write lots of small numbers
    // ------------------------------------------------------------------
    //
    // Each number is first "folded" to a positive one (0, -1, 1, -2, 2… become 0, 1, 2, 3, 4…).
    // Then, with a parameter k, its low k bits are written as they are and the rest is written
    // as that many zeros followed by a 1. Small numbers with a well-chosen k take very few bits.
    // The misses are split into 2^p equal "partitions", each with its own best k, because
    // loudness changes within a block; we try every p and keep the smallest result.

    private static uint Fold(int value) => (uint)((value << 1) ^ (value >> 31));

    /// <summary>Picks the partition count; returns it and how many bits the misses will take.</summary>
    private (int PartitionOrder, long Bits) BestRiceCoding(ReadOnlySpan<int> residual, int blockSize, int order)
    {
        for (var i = 0; i < residual.Length; i++) _folded[i] = Fold(residual[i]);
        var folded = _folded.AsSpan(0, residual.Length);

        // Partitions must divide the block evenly, and the first one also holds the warm-up samples.
        var maxP = 0;
        while (maxP < MaxPartitionOrder && blockSize % (1 << (maxP + 1)) == 0 && (blockSize >> (maxP + 1)) > order)
            maxP++;

        var bestP = 0;
        var bestBits = long.MaxValue;
        for (var p = 0; p <= maxP; p++)
        {
            long bits = 0;
            var partitions = 1 << p;
            var partitionSize = blockSize >> p;
            var start = 0;
            for (var j = 0; j < partitions; j++)
            {
                var count = j == 0 ? partitionSize - order : partitionSize;
                var (k, partBits) = BestRiceParameter(folded.Slice(start, count));
                _riceParameters[j] = k;
                bits += 4 + partBits;
                start += count;
            }

            if (bits < bestBits)
            {
                bestBits = bits;
                bestP = p;
                _riceParameters.AsSpan(0, partitions).CopyTo(_bestRiceParameters);
            }
        }
        return (bestP, bestBits);
    }

    /// <summary>The k that writes these numbers in the fewest bits, and that number of bits.</summary>
    private static (int K, long Bits) BestRiceParameter(ReadOnlySpan<uint> values)
    {
        if (values.IsEmpty) return (0, 0);

        long sum = 0;
        foreach (var v in values) sum += v;
        var mean = (ulong)(sum / values.Length);
        var guess = mean == 0 ? 0 : BitOperations.Log2(mean);

        // Try the guess and its neighbours, counting the bits exactly.
        var bestK = 0;
        var bestBits = long.MaxValue;
        var lowest = Math.Clamp(guess - 1, 0, MaxRiceParameter);
        var highest = Math.Clamp(guess + 1, 0, MaxRiceParameter);
        for (var k = lowest; k <= highest; k++)
        {
            long bits = (long)values.Length * (k + 1);
            foreach (var v in values) bits += v >> k;
            if (bits < bestBits)
            {
                bestBits = bits;
                bestK = k;
            }
        }
        return (bestK, bestBits);
    }

    private void WriteResidual(BitWriter w, ReadOnlySpan<int> residual, int blockSize, int order, int partitionOrder)
    {
        w.Write(0b00, 2);                    // Rice coding with 4-bit parameters
        w.Write((uint)partitionOrder, 4);
        var partitions = 1 << partitionOrder;
        var partitionSize = blockSize >> partitionOrder;
        var index = 0;
        for (var j = 0; j < partitions; j++)
        {
            var k = _bestRiceParameters[j];
            w.Write((uint)k, 4);
            var count = j == 0 ? partitionSize - order : partitionSize;
            for (var i = 0; i < count; i++)
            {
                var folded = Fold(residual[index++]);
                w.WriteUnary(folded >> k);
                w.Write(folded, k);
            }
        }
    }

    // ------------------------------------------------------------------
    // Small pieces of the block header
    // ------------------------------------------------------------------

    /// <summary>How the block size is written: a 4-bit code, plus 8 or 16 more bits for unusual sizes.</summary>
    private static (uint Code, int ExtraBits) BlockSizeCode(int size) => size switch
    {
        256 => (0b1000, 0),
        512 => (0b1001, 0),
        1024 => (0b1010, 0),
        2048 => (0b1011, 0),
        4096 => (0b1100, 0),
        _ when size <= 256 => (0b0110, 8),
        _ => (0b0111, 16),
    };

    /// <summary>How the sample rate is written in each block header, so any block can be played on its own.</summary>
    private static (uint Code, uint Extra, int ExtraBits) SampleRateCode(int rate) => rate switch
    {
        88200 => (0b0001, 0, 0),
        176400 => (0b0010, 0, 0),
        192000 => (0b0011, 0, 0),
        8000 => (0b0100, 0, 0),
        16000 => (0b0101, 0, 0),
        22050 => (0b0110, 0, 0),
        24000 => (0b0111, 0, 0),
        32000 => (0b1000, 0, 0),
        44100 => (0b1001, 0, 0),
        48000 => (0b1010, 0, 0),
        96000 => (0b1011, 0, 0),
        _ when rate % 1000 == 0 && rate / 1000 <= 255 => (0b1100, (uint)(rate / 1000), 8),
        _ when rate <= 65535 => (0b1101, (uint)rate, 16),
        _ when rate % 10 == 0 && rate / 10 <= 65535 => (0b1110, (uint)(rate / 10), 16),
        _ => (0b0000, 0, 0), // "see the header"
    };

    /// <summary>
    /// The block's number, in the same variable-length way UTF-8 stores letters:
    /// small numbers take 1 byte, bigger ones up to 6.
    /// </summary>
    private static void WriteBlockNumber(BitWriter w, uint number)
    {
        if (number < 0x80)
        {
            w.Write(number, 8);
            return;
        }

        var extraBytes = number switch
        {
            < 0x800 => 1,
            < 0x10000 => 2,
            < 0x200000 => 3,
            < 0x4000000 => 4,
            _ => 5,
        };
        var firstBits = 6 - extraBytes;                  // value bits in the first byte
        var marker = (0xFF00u >> (extraBytes + 1)) & 0xFF; // e.g. 110xxxxx for one extra byte
        w.Write(marker | ((number >> (6 * extraBytes)) & ((1u << firstBits) - 1)), 8);
        for (var i = extraBytes - 1; i >= 0; i--)
            w.Write(0x80 | ((number >> (6 * i)) & 0x3F), 8);
    }

    private void AddToChecksum(int frames)
    {
        if (_md5 is null) return;
        var count = frames * Channels;
        for (var i = 0; i < count; i++)
        {
            _md5Bytes[2 * i] = (byte)_pending[i];
            _md5Bytes[2 * i + 1] = (byte)(_pending[i] >> 8);
        }
        _md5.AppendData(_md5Bytes, 0, count * 2);
    }
}
