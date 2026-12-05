using System.Buffers.Binary;

namespace Churchie.Core.Audio;

/// <summary>What an MP3 file holds, found by walking through all of its frames.</summary>
/// <param name="Samples">Samples per channel, so Samples / SampleRate is the length in seconds.</param>
public sealed record Mp3Details(int SampleRate, int Channels, int KilobitsPerSecond, long Frames, long Samples)
{
    public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples / SampleRate);
}

/// <summary>
/// Reads MP3 files without playing them: how long they are, and whether they are complete.
///
/// An MP3 is a long row of small "frames", each about 1/40 of a second of sound. Every frame
/// starts with a 4-byte header that says how long the frame is, so we can hop from header to
/// header without decoding any sound. Optional ID3 tags (title, artist...) may come before the
/// first frame and after the last one.
/// </summary>
public static class Mp3Info
{
    // Kilobits per second for each "bitrate index" in a frame header (index 0 = "free", 15 = invalid).
    private static readonly int[] Mpeg1Bitrates = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
    private static readonly int[] Mpeg2Bitrates = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };

    // Samples per second for each "sample rate index" (index 3 is invalid), per MPEG version.
    private static readonly int[] Mpeg1Rates = { 44100, 48000, 32000 };
    private static readonly int[] Mpeg2Rates = { 22050, 24000, 16000 };
    private static readonly int[] Mpeg25Rates = { 11025, 12000, 8000 };

    /// <summary>One frame header, decoded.</summary>
    /// <param name="Length">The whole frame's size in bytes, header included.</param>
    /// <param name="SideInfoOffset">Where a "Xing"/"Info" summary would start inside the first frame.</param>
    internal readonly record struct FrameHeader(
        bool IsMpeg1, int SampleRate, int KilobitsPerSecond, int Channels, int Length, int SamplesPerFrame, int SideInfoOffset);

    /// <summary>
    /// Walks through every frame of an MP3 file. Returns null unless the file is a clean MP3:
    /// only whole frames, all at the same sample rate, with nothing cut off at the end.
    /// Used to check a newly made MP3 before the original recording is removed.
    /// </summary>
    public static Mp3Details? Check(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1 << 16);
        return Check(file);
    }

    /// <inheritdoc cref="Check(string)"/>
    public static Mp3Details? Check(Stream stream)
    {
        var length = stream.Length;
        stream.Position = SkipId3v2(stream);

        Span<byte> bytes = stackalloc byte[4];
        FrameHeader? first = null;
        long frames = 0, samples = 0, audioBytes = 0;
        while (true)
        {
            var start = stream.Position;
            var remaining = length - start;
            if (remaining == 0) break; // reached the end exactly: good
            if (remaining < 4) return null; // a few stray bytes: cut off

            stream.ReadExactly(bytes);
            // An old-style ID3v1 tag is exactly 128 bytes at the very end, starting with "TAG".
            if (remaining == 128 && bytes[0] == 'T' && bytes[1] == 'A' && bytes[2] == 'G') break;

            if (ParseHeader(bytes) is not { } header) return null;
            if (first is { } f && header.SampleRate != f.SampleRate) return null;
            if (header.Length > remaining) return null; // the last frame was cut off

            first ??= header;
            frames++;
            samples += header.SamplesPerFrame;
            audioBytes += header.Length;
            stream.Position = start + header.Length;
        }

        if (first is not { } format) return null; // no frames at all: not an MP3
        // The average bitrate (the same as every frame's for a constant-bitrate file like ours).
        var seconds = (double)samples / format.SampleRate;
        var kbps = (int)Math.Round(audioBytes * 8 / seconds / 1000);
        return new Mp3Details(format.SampleRate, format.Channels, kbps, frames, samples);
    }

    /// <summary>
    /// How long an MP3 is, worked out quickly from its first frame and the file size (exact for
    /// constant-bitrate files like the ones Churchie makes). Null if it isn't an MP3.
    /// Used by the recordings list, which mustn't read every file from start to end.
    /// </summary>
    public static TimeSpan? ReadDuration(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var start = SkipId3v2(file);
            file.Position = start;

            var firstFrame = new byte[256];
            var got = file.ReadAtLeast(firstFrame, firstFrame.Length, throwOnEndOfStream: false);
            if (got < 4 || ParseHeader(firstFrame) is not { } header) return null;

            // Files with a changing bitrate (from other programs) carry a "Xing" or "Info"
            // summary inside the first frame that says how many frames there are.
            var at = header.SideInfoOffset;
            if (got >= at + 12 && IsXing(firstFrame.AsSpan(at, 4)))
            {
                var flags = BinaryPrimitives.ReadInt32BigEndian(firstFrame.AsSpan(at + 4));
                if ((flags & 1) != 0)
                {
                    var frameCount = BinaryPrimitives.ReadInt32BigEndian(firstFrame.AsSpan(at + 8));
                    return TimeSpan.FromSeconds((double)frameCount * header.SamplesPerFrame / header.SampleRate);
                }
            }

            // Constant bitrate: the sound's size in bits divided by the bits per second.
            var audioBytes = file.Length - start - (EndsWithId3v1(file) ? 128 : 0);
            return TimeSpan.FromSeconds(audioBytes * 8.0 / (header.KilobitsPerSecond * 1000.0));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Decodes a 4-byte MP3 frame header, or returns null if these bytes aren't one.</summary>
    internal static FrameHeader? ParseHeader(ReadOnlySpan<byte> b)
    {
        // Every header starts with 11 bits set to 1 (the "sync" pattern).
        if (b.Length < 4 || b[0] != 0xFF || (b[1] & 0xE0) != 0xE0) return null;

        var version = (b[1] >> 3) & 3;      // 0 = MPEG 2.5, 1 = not used, 2 = MPEG 2, 3 = MPEG 1
        var layer = (b[1] >> 1) & 3;        // 1 = Layer III, which is what "MP3" means
        var noCrc = (b[1] & 1) == 1;        // 0 means a 2-byte checksum follows the header
        var bitrateIndex = (b[2] >> 4) & 15;
        var rateIndex = (b[2] >> 2) & 3;
        var padding = (b[2] >> 1) & 1;      // 1 = this frame has one extra byte
        var mono = ((b[3] >> 6) & 3) == 3;  // channel mode 3 = a single channel

        if (version == 1 || layer != 1 || bitrateIndex == 0 || bitrateIndex == 15 || rateIndex == 3) return null;

        var isMpeg1 = version == 3;
        var kbps = isMpeg1 ? Mpeg1Bitrates[bitrateIndex] : Mpeg2Bitrates[bitrateIndex];
        var rate = version switch { 3 => Mpeg1Rates[rateIndex], 2 => Mpeg2Rates[rateIndex], _ => Mpeg25Rates[rateIndex] };

        // MPEG-1 frames hold 1152 samples; MPEG-2 and 2.5 (for low sample rates) hold half that.
        var samplesPerFrame = isMpeg1 ? 1152 : 576;
        // Frame size in bytes = (samples per frame / 8 bits) × bits per second / samples per second.
        var length = samplesPerFrame / 8 * kbps * 1000 / rate + padding;

        // After the header (and checksum) comes the "side information", whose size depends
        // on the version and channels. A Xing/Info summary would come right after it.
        var sideInfo = isMpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17);
        return new FrameHeader(isMpeg1, rate, kbps, mono ? 1 : 2, length, samplesPerFrame, 4 + (noCrc ? 0 : 2) + sideInfo);
    }

    /// <summary>Where the sound starts: just after an ID3v2 tag if the file begins with one, else 0.</summary>
    private static long SkipId3v2(Stream stream)
    {
        Span<byte> tag = stackalloc byte[10];
        stream.Position = 0;
        if (stream.ReadAtLeast(tag, 10, throwOnEndOfStream: false) < 10) return 0;
        if (tag[0] != 'I' || tag[1] != 'D' || tag[2] != '3') return 0;

        // The tag's size is stored in 4 bytes of 7 bits each (so it can never look like a frame header).
        var size = (tag[6] & 0x7F) << 21 | (tag[7] & 0x7F) << 14 | (tag[8] & 0x7F) << 7 | (tag[9] & 0x7F);
        var hasFooter = (tag[5] & 0x10) != 0;
        return Math.Min(stream.Length, 10L + size + (hasFooter ? 10 : 0));
    }

    private static bool EndsWithId3v1(Stream stream)
    {
        if (stream.Length < 128) return false;
        Span<byte> start = stackalloc byte[3];
        stream.Position = stream.Length - 128;
        stream.ReadExactly(start);
        return start[0] == 'T' && start[1] == 'A' && start[2] == 'G';
    }

    private static bool IsXing(ReadOnlySpan<byte> four) =>
        four.SequenceEqual("Xing"u8) || four.SequenceEqual("Info"u8);
}
