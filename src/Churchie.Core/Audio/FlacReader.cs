namespace Churchie.Core.Audio;

/// <summary>The facts in a .flac file's header.</summary>
/// <param name="TotalSamples">Samples per channel; 0 when the file doesn't say (e.g. a recording cut off by a power failure).</param>
public sealed record FlacStreamInfo(int SampleRate, int Channels, int BitsPerSample, long TotalSamples)
{
    /// <summary>How long the sound is, or null when the header doesn't say.</summary>
    public TimeSpan? Duration => TotalSamples > 0 ? TimeSpan.FromSeconds((double)TotalSamples / SampleRate) : null;
}

/// <summary>
/// Reads .flac files back into samples. Churchie uses it to check, sample by sample, that a
/// recording converted to .flac sounds exactly like the original before the original is removed.
/// It understands the whole FLAC format (not just the files <see cref="FlacWriter"/> makes),
/// and checks every block's checksums, so a damaged file is reported instead of played wrongly.
/// </summary>
public sealed class FlacReader : IDisposable
{
    private readonly Stream _stream;
    private readonly BitReader _bits;
    private int[][] _channels = Array.Empty<int[]>();

    public FlacStreamInfo Info { get; }

    /// <summary>True if the file ended in the middle of a block (the rest of that block is lost).</summary>
    public bool WasCutOff { get; private set; }

    public FlacReader(string path) : this(File.OpenRead(path)) { }

    public FlacReader(Stream stream)
    {
        _stream = stream;
        try
        {
            Info = ReadHeader(stream) ?? throw new InvalidDataException("This isn't a FLAC file.");
        }
        catch
        {
            stream.Dispose(); // don't leave the file open (Windows wouldn't let it be deleted)
            throw;
        }
        _bits = new BitReader(stream);
    }

    /// <summary>The header of a .flac file, or null if it isn't one we can read.</summary>
    public static FlacStreamInfo? ReadInfo(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return ReadHeader(stream);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Reads the "fLaC" marker and the header blocks, leaving the stream at the first block of sound.
    /// Returns null if the stream isn't FLAC.
    /// </summary>
    private static FlacStreamInfo? ReadHeader(Stream stream)
    {
        Span<byte> marker = stackalloc byte[4];
        if (stream.ReadAtLeast(marker, 4, throwOnEndOfStream: false) < 4 || !marker.SequenceEqual("fLaC"u8)) return null;

        FlacStreamInfo? info = null;
        Span<byte> blockHeader = stackalloc byte[4];
        while (true)
        {
            if (stream.ReadAtLeast(blockHeader, 4, throwOnEndOfStream: false) < 4) return null;
            var isLast = (blockHeader[0] & 0x80) != 0;
            var type = blockHeader[0] & 0x7F;
            var length = (blockHeader[1] << 16) | (blockHeader[2] << 8) | blockHeader[3];
            var block = new byte[length];
            if (stream.ReadAtLeast(block, length, throwOnEndOfStream: false) < length) return null;

            if (type == 0 && length >= 18) // STREAMINFO
            {
                var b = block;
                var sampleRate = (b[10] << 12) | (b[11] << 4) | (b[12] >> 4);
                var channels = ((b[12] >> 1) & 0x07) + 1;
                var bitsPerSample = (((b[12] & 0x01) << 4) | (b[13] >> 4)) + 1;
                var total = ((long)(b[13] & 0x0F) << 32) | ((long)b[14] << 24) | ((long)b[15] << 16) | ((long)b[16] << 8) | b[17];
                if (sampleRate == 0) return null;
                info = new FlacStreamInfo(sampleRate, channels, bitsPerSample, total);
            }
            if (isLast) return info;
        }
    }

    /// <summary>
    /// Reads the next block of sound into <paramref name="samples"/>, channels interleaved
    /// (left, right, left, right…). Returns the number of samples per channel, or 0 at the end.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is damaged (a checksum doesn't match).</exception>
    public int ReadBlock(ref int[] samples)
    {
        if (WasCutOff || _bits.AtEnd) return 0;
        try
        {
            var count = DecodeFrame();
            var channels = _channels.Length;
            if (samples.Length < count * channels) samples = new int[count * channels];
            for (var i = 0; i < count; i++)
                for (var c = 0; c < channels; c++)
                    samples[i * channels + c] = _channels[c][i];
            return count;
        }
        catch (EndOfStreamException)
        {
            WasCutOff = true;
            return 0;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or OverflowException)
        {
            // Numbers that make no sense can only come from a damaged file.
            throw new InvalidDataException("A FLAC block is damaged.", ex);
        }
    }

    public void Dispose() => _stream.Dispose();

    // ------------------------------------------------------------------
    // One block ("frame")
    // ------------------------------------------------------------------

    private int DecodeFrame()
    {
        var r = _bits;
        r.MarkFrameStart();

        if (r.Read(14) != 0b11111111111110) throw new InvalidDataException("A FLAC block is damaged (no start marker).");
        r.Read(1);                       // reserved
        r.Read(1);                       // fixed or varying block sizes: doesn't matter for reading
        var sizeCode = (int)r.Read(4);
        var rateCode = (int)r.Read(4);
        var channelCode = (int)r.Read(4);
        var depthCode = (int)r.Read(3);
        r.Read(1);                       // reserved
        SkipBlockNumber(r);

        var blockSize = sizeCode switch
        {
            1 => 192,
            >= 2 and <= 5 => 576 << (sizeCode - 2),
            6 => (int)r.Read(8) + 1,
            7 => (int)r.Read(16) + 1,
            >= 8 => 256 << (sizeCode - 8),
            _ => throw new InvalidDataException("A FLAC block has an unknown size."),
        };
        if (rateCode == 12) r.Read(8);   // the sample rate written out; we use the header's
        else if (rateCode is 13 or 14) r.Read(16);

        var expectedCrc8 = r.Crc8SinceMark();
        if (r.Read(8) != expectedCrc8) throw new InvalidDataException("A FLAC block header is damaged.");

        var depth = depthCode switch
        {
            0 => Info.BitsPerSample,
            1 => 8,
            2 => 12,
            4 => 16,
            5 => 20,
            6 => 24,
            7 => 32,
            _ => throw new InvalidDataException("A FLAC block has an unknown sample size."),
        };

        var channels = channelCode < 8 ? channelCode + 1 : 2;
        if (_channels.Length != channels || _channels[0].Length < blockSize)
        {
            _channels = new int[channels][];
            for (var c = 0; c < channels; c++) _channels[c] = new int[Math.Max(blockSize, FlacWriter.BlockSize)];
        }

        // Stereo files may store left/right as left+difference etc.; the difference needs one extra bit.
        for (var c = 0; c < channels; c++)
        {
            var isSide = (channelCode == 8 && c == 1) || (channelCode == 9 && c == 0) || (channelCode == 10 && c == 1);
            DecodeSubframe(r, _channels[c].AsSpan(0, blockSize), depth + (isSide ? 1 : 0));
        }
        RestoreStereo(channelCode, blockSize);

        r.AlignToByte();
        var expectedCrc16 = r.Crc16SinceMark();
        if (r.Read(16) != expectedCrc16) throw new InvalidDataException("A FLAC block is damaged (checksum mismatch).");
        return blockSize;
    }

    /// <summary>Skips the block number (stored like a UTF-8 letter: 1 to 7 bytes).</summary>
    private static void SkipBlockNumber(BitReader r)
    {
        var first = r.Read(8);
        var extra = 0;
        while (extra < 7 && (first & (0x80u >> extra)) != 0) extra++;
        // 0xxxxxxx = one byte; 110xxxxx = two; 1110xxxx = three; and so on.
        for (var i = 1; i < extra; i++) r.Read(8);
    }

    private void RestoreStereo(int channelCode, int blockSize)
    {
        if (channelCode < 8) return;
        var a = _channels[0];
        var b = _channels[1];
        for (var i = 0; i < blockSize; i++)
        {
            switch (channelCode)
            {
                case 8: // left, side (= left - right)
                    b[i] = a[i] - b[i];
                    break;
                case 9: // side, right
                    a[i] = a[i] + b[i];
                    break;
                case 10: // mid, side
                    var mid = (a[i] << 1) | (b[i] & 1);
                    var side = b[i];
                    a[i] = (mid + side) >> 1;
                    b[i] = (mid - side) >> 1;
                    break;
            }
        }
    }

    // ------------------------------------------------------------------
    // One channel of one block ("subframe")
    // ------------------------------------------------------------------

    private static void DecodeSubframe(BitReader r, Span<int> x, int depth)
    {
        if (r.Read(1) != 0) throw new InvalidDataException("A FLAC block is damaged (bad channel header).");
        var type = (int)r.Read(6);
        var wasted = 0;
        if (r.Read(1) == 1) wasted = (int)r.ReadUnary() + 1; // low bits that are always zero, left out
        depth -= wasted;

        if (type == 0) // CONSTANT
        {
            x.Fill(r.ReadSigned(depth));
        }
        else if (type == 1) // VERBATIM
        {
            for (var i = 0; i < x.Length; i++) x[i] = r.ReadSigned(depth);
        }
        else if (type is >= 8 and <= 12) // FIXED
        {
            var order = type - 8;
            for (var i = 0; i < order; i++) x[i] = r.ReadSigned(depth);
            ReadResidual(r, x, order);
            for (var i = order; i < x.Length; i++)
            {
                x[i] += order switch
                {
                    0 => 0,
                    1 => x[i - 1],
                    2 => 2 * x[i - 1] - x[i - 2],
                    3 => 3 * x[i - 1] - 3 * x[i - 2] + x[i - 3],
                    _ => 4 * x[i - 1] - 6 * x[i - 2] + 4 * x[i - 3] - x[i - 4],
                };
            }
        }
        else if (type >= 32) // LPC: a guess made from a weighted sum of earlier samples
        {
            var order = (type & 31) + 1;
            for (var i = 0; i < order; i++) x[i] = r.ReadSigned(depth);
            var precision = (int)r.Read(4) + 1;
            if (precision == 16) throw new InvalidDataException("A FLAC block is damaged (bad precision).");
            var shift = r.ReadSigned(5);
            if (shift < 0) throw new InvalidDataException("A FLAC block is damaged (bad shift).");
            Span<int> coefficients = stackalloc int[32];
            for (var j = 0; j < order; j++) coefficients[j] = r.ReadSigned(precision);
            ReadResidual(r, x, order);
            for (var i = order; i < x.Length; i++)
            {
                long sum = 0;
                for (var j = 0; j < order; j++) sum += (long)coefficients[j] * x[i - 1 - j];
                x[i] += (int)(sum >> shift);
            }
        }
        else
        {
            throw new InvalidDataException("A FLAC block uses an unknown kind of channel.");
        }

        if (wasted > 0)
            for (var i = 0; i < x.Length; i++) x[i] <<= wasted;
    }

    /// <summary>Reads the Rice-coded "misses" (see <see cref="FlacWriter"/>) into x[order..].</summary>
    private static void ReadResidual(BitReader r, Span<int> x, int order)
    {
        var method = r.Read(2);
        if (method > 1) throw new InvalidDataException("A FLAC block uses an unknown coding.");
        var parameterBits = method == 0 ? 4 : 5;
        var escape = (1u << parameterBits) - 1;
        var partitionOrder = (int)r.Read(4);
        var partitions = 1 << partitionOrder;
        var partitionSize = x.Length >> partitionOrder;
        if (x.Length % partitions != 0 || partitionSize < order)
            throw new InvalidDataException("A FLAC block is damaged (bad partitions).");

        var index = order;
        for (var j = 0; j < partitions; j++)
        {
            var count = j == 0 ? partitionSize - order : partitionSize;
            var k = r.Read(parameterBits);
            if (k == escape)
            {
                var rawBits = (int)r.Read(5);
                for (var i = 0; i < count; i++) x[index++] = r.ReadSigned(rawBits);
                continue;
            }
            for (var i = 0; i < count; i++)
            {
                var folded = (r.ReadUnary() << (int)k) | r.Read((int)k);
                x[index++] = (int)(folded >> 1) ^ -(int)(folded & 1); // unfold: 0, 1, 2, 3… → 0, -1, 1, -2…
            }
        }
    }
}
