using System.Numerics;

namespace Churchie.Core.Audio;

// Small helpers for the FLAC writer and reader. FLAC packs numbers into the file bit by
// bit, not byte by byte (a sample might take 5 bits, the next one 9), so we need a way to
// write and read individual bits. Both work "most significant bit first", as FLAC does.

/// <summary>Collects bits into bytes, most significant bit first.</summary>
internal sealed class BitWriter
{
    private byte[] _bytes = new byte[16384];
    private int _count;      // whole bytes written so far
    private ulong _pending;  // bits not yet making up a whole byte, kept at the low end
    private int _pendingBits;

    /// <summary>Whole bytes written so far (call <see cref="AlignToByte"/> first to include the last few bits).</summary>
    public int ByteCount => _count;

    public ReadOnlySpan<byte> Bytes => _bytes.AsSpan(0, _count);

    public void Clear()
    {
        _count = 0;
        _pending = 0;
        _pendingBits = 0;
    }

    /// <summary>Writes the lowest <paramref name="bits"/> bits of <paramref name="value"/> (up to 32).</summary>
    public void Write(uint value, int bits)
    {
        if (bits == 0) return;
        var mask = bits == 32 ? uint.MaxValue : (1u << bits) - 1;
        _pending = (_pending << bits) | (value & mask);
        _pendingBits += bits;
        while (_pendingBits >= 8)
        {
            _pendingBits -= 8;
            AddByte((byte)(_pending >> _pendingBits));
        }
        _pending &= (1UL << _pendingBits) - 1; // forget the bits already turned into bytes
    }

    /// <summary>Writes a whole number that may be negative, in two's complement (how computers store them).</summary>
    public void WriteSigned(int value, int bits) => Write((uint)value, bits);

    /// <summary>Writes <paramref name="count"/> zero bits followed by a single 1 bit ("unary": the count is the number of zeros).</summary>
    public void WriteUnary(uint count)
    {
        while (count >= 32)
        {
            Write(0, 32);
            count -= 32;
        }
        Write(1, (int)count + 1); // count zeros, then the 1
    }

    /// <summary>Fills the rest of the current byte with zero bits.</summary>
    public void AlignToByte()
    {
        if (_pendingBits > 0) Write(0, 8 - _pendingBits);
    }

    private void AddByte(byte b)
    {
        if (_count == _bytes.Length) Array.Resize(ref _bytes, _bytes.Length * 2);
        _bytes[_count++] = b;
    }
}

/// <summary>
/// Reads bits from a stream, most significant bit first. It remembers where the current
/// FLAC frame started, so the frame's checksum can be calculated over its bytes at the end.
/// </summary>
internal sealed class BitReader
{
    private readonly Stream _stream;
    private byte[] _buffer = new byte[1 << 16];
    private int _length;     // bytes in _buffer
    private int _position;   // next byte of _buffer to move into _cache
    private int _mark;       // start of the current frame; bytes before it may be thrown away
    private ulong _cache;    // bits waiting to be read, at the top end
    private int _cacheBits;
    private bool _streamEnded;

    public BitReader(Stream stream) => _stream = stream;

    /// <summary>Reads <paramref name="bits"/> bits (up to 32) as a positive number.</summary>
    public uint Read(int bits)
    {
        if (bits == 0) return 0;
        Fill(bits);
        var value = (uint)(_cache >> (64 - bits));
        _cache <<= bits;
        _cacheBits -= bits;
        return value;
    }

    /// <summary>Reads <paramref name="bits"/> bits as a number that may be negative (two's complement).</summary>
    public int ReadSigned(int bits)
    {
        if (bits == 0) return 0;
        var value = Read(bits);
        var shift = 32 - bits;
        return (int)(value << shift) >> shift; // copies the sign bit into the unused high bits
    }

    /// <summary>Counts zero bits up to the next 1 bit (and skips the 1).</summary>
    public uint ReadUnary()
    {
        uint zeros = 0;
        while (true)
        {
            Fill(1);
            var leading = BitOperations.LeadingZeroCount(_cache);
            if (leading < _cacheBits)
            {
                zeros += (uint)leading;
                // (C# ignores a shift by 64, so a 1 in the very last bit needs clearing by hand.)
                _cache = leading == 63 ? 0 : _cache << (leading + 1);
                _cacheBits -= leading + 1;
                return zeros;
            }
            zeros += (uint)_cacheBits; // every bit we have is a zero: take them all and read more
            _cache = 0;
            _cacheBits = 0;
        }
    }

    /// <summary>Skips the bits left in the current byte (FLAC frames end on a whole byte).</summary>
    public void AlignToByte()
    {
        var extra = _cacheBits % 8;
        _cache <<= extra;
        _cacheBits -= extra;
    }

    /// <summary>True when every byte has been read. Only meaningful on a byte boundary.</summary>
    public bool AtEnd
    {
        get
        {
            if (_cacheBits > 0 || _position < _length) return false;
            LoadMore();
            return _position >= _length;
        }
    }

    /// <summary>Remembers the current (byte-aligned) position as the start of a frame.</summary>
    public void MarkFrameStart() => _mark = BytePosition;

    /// <summary>The CRC-8 checksum of the bytes from the frame start to here.</summary>
    public byte Crc8SinceMark() => FlacCrc.Crc8(_buffer.AsSpan(_mark, BytePosition - _mark));

    /// <summary>The CRC-16 checksum of the bytes from the frame start to here.</summary>
    public ushort Crc16SinceMark() => FlacCrc.Crc16(_buffer.AsSpan(_mark, BytePosition - _mark));

    // Position in _buffer of the next unread byte (whole bytes still in the cache are unread).
    private int BytePosition => _position - _cacheBits / 8;

    /// <summary>Makes sure at least <paramref name="bits"/> bits are in the cache.</summary>
    private void Fill(int bits)
    {
        while (_cacheBits < bits)
        {
            if (_position >= _length) LoadMore();
            if (_position >= _length) throw new EndOfStreamException("The FLAC file ends in the middle of a frame.");
            // Top up the cache a whole byte at a time while there is room.
            while (_cacheBits <= 56 && _position < _length)
            {
                _cache |= (ulong)_buffer[_position++] << (56 - _cacheBits);
                _cacheBits += 8;
            }
        }
    }

    /// <summary>Reads more of the stream into the buffer, keeping the current frame's bytes for its checksum.</summary>
    private void LoadMore()
    {
        if (_streamEnded) return;

        // Throw away what's before the current frame, then fill up the rest.
        if (_mark > 0)
        {
            Buffer.BlockCopy(_buffer, _mark, _buffer, 0, _length - _mark);
            _length -= _mark;
            _position -= _mark;
            _mark = 0;
        }
        if (_length == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2); // an unusually big frame

        var read = _stream.Read(_buffer, _length, _buffer.Length - _length);
        if (read == 0) _streamEnded = true;
        _length += read;
    }
}

/// <summary>The two checksums FLAC uses to spot damaged frames.</summary>
internal static class FlacCrc
{
    private static readonly byte[] Table8 = MakeTable8();
    private static readonly ushort[] Table16 = MakeTable16();

    /// <summary>CRC-8 with polynomial x^8 + x^2 + x + 1, as used for frame headers.</summary>
    public static byte Crc8(ReadOnlySpan<byte> bytes)
    {
        byte crc = 0;
        foreach (var b in bytes) crc = Table8[crc ^ b];
        return crc;
    }

    /// <summary>CRC-16 with polynomial x^16 + x^15 + x^2 + 1, as used for whole frames.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0;
        foreach (var b in bytes) crc = (ushort)((crc << 8) ^ Table16[(crc >> 8) ^ b]);
        return crc;
    }

    private static byte[] MakeTable8()
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var crc = i;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1;
            table[i] = (byte)crc;
        }
        return table;
    }

    private static ushort[] MakeTable16()
    {
        var table = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            var crc = i << 8;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x8005 : crc << 1;
            table[i] = (ushort)crc;
        }
        return table;
    }
}
