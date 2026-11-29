using System.Security.Cryptography;
using Churchie.Core.Audio;

namespace Churchie.Core.Tests;

/// <summary>
/// The .flac writer and reader. The most important promise: what goes in comes out exactly
/// the same ("lossless"). These tests check it sample by sample. (While building this, the files
/// were also checked with the official flac program: "flac -t" passed and decoding gave identical sound.)
/// </summary>
public class FlacTests
{
    /// <summary>Sound that changes smoothly, with a little hiss, like a voice through a microphone.</summary>
    private static short[] VoiceLike(int frames, int channels = 1, int seed = 1)
    {
        var random = new Random(seed);
        var samples = new short[frames * channels];
        for (var i = 0; i < frames; i++)
            for (var c = 0; c < channels; c++)
            {
                var value = 9000 * Math.Sin(2 * Math.PI * (220 + 60 * c) * i / 48000.0)
                            + 3000 * Math.Sin(2 * Math.PI * 3 * i / 48000.0)
                            + random.Next(-80, 80);
                samples[i * channels + c] = (short)Math.Round(value);
            }
        return samples;
    }

    private static byte[] WriteFlac(short[] samples, int sampleRate = 48000, int channels = 1)
    {
        var stream = new MemoryStream();
        using (var flac = new FlacWriter(new KeepOpenStream(stream), sampleRate, channels)) flac.Write(samples);
        return stream.ToArray();
    }

    private static (FlacStreamInfo Info, List<int> Samples, bool CutOff) ReadFlac(byte[] file)
    {
        using var reader = new FlacReader(new MemoryStream(file));
        var all = new List<int>();
        var block = Array.Empty<int>();
        int frames;
        while ((frames = reader.ReadBlock(ref block)) > 0) all.AddRange(block.Take(frames * reader.Info.Channels));
        return (reader.Info, all, reader.WasCutOff);
    }

    [Theory]
    [InlineData(1, 48000, 1)]          // one sample
    [InlineData(4095, 48000, 1)]       // just under a block
    [InlineData(4096, 44100, 1)]       // exactly one block
    [InlineData(4097, 22050, 1)]       // a block and one sample
    [InlineData(50_000, 48000, 1)]     // many blocks and a short last one
    [InlineData(10_000, 44100, 2)]     // stereo
    [InlineData(9_000, 12345, 3)]      // odd sample rate, three channels
    [InlineData(70_000, 96000, 1)]     // enough blocks for multi-byte block numbers
    public void Sound_comes_back_exactly_the_same(int frames, int sampleRate, int channels)
    {
        var samples = VoiceLike(frames, channels);

        var (info, decoded, cutOff) = ReadFlac(WriteFlac(samples, sampleRate, channels));

        Assert.Equal(sampleRate, info.SampleRate);
        Assert.Equal(channels, info.Channels);
        Assert.Equal(16, info.BitsPerSample);
        Assert.Equal(frames, info.TotalSamples);
        Assert.False(cutOff);
        Assert.Equal(samples.Select(s => (int)s), decoded);
    }

    [Fact]
    public void Loudest_quietest_and_jumpy_sound_also_comes_back_exactly()
    {
        // Full-scale back-and-forth and pure noise are the hardest cases (they get stored as they are).
        var random = new Random(7);
        var samples = Enumerable.Range(0, 20_000)
            .Select(i => i < 10_000 ? (short)(i % 2 == 0 ? short.MaxValue : short.MinValue) : (short)random.Next(short.MinValue, short.MaxValue + 1))
            .ToArray();

        Assert.Equal(samples.Select(s => (int)s), ReadFlac(WriteFlac(samples)).Samples);
    }

    [Fact]
    public void Microphone_samples_are_turned_into_the_same_numbers_as_in_a_wav()
    {
        var microphone = new[] { 0f, 1f, -1f, 0.5f, -0.25f, 1.5f, -2f, 0.00001f };
        var stream = new MemoryStream();
        using (var flac = new FlacWriter(new KeepOpenStream(stream), 48000)) flac.Write(microphone);

        Assert.Equal(microphone.Select(s => (int)Pcm.ToInt16(s)), ReadFlac(stream.ToArray()).Samples);
        Assert.Equal(new[] { 0, 32767, -32767, 16384 }, ReadFlac(stream.ToArray()).Samples.Take(4));
    }

    [Fact]
    public void A_voice_takes_much_less_space_than_a_wav_and_silence_almost_none()
    {
        var voice = VoiceLike(48000 * 5);
        var wavSize = WavWriter.HeaderSize + voice.Length * 2;

        Assert.True(WriteFlac(voice).Length < wavSize * 0.6, "a voice should take well under 60% of the .wav size");
        Assert.True(WriteFlac(new short[48000 * 5]).Length < 2000, "five seconds of silence should take almost nothing");
    }

    [Fact]
    public void Length_is_unknown_while_recording_and_filled_in_at_the_end()
    {
        var stream = new MemoryStream();
        var flac = new FlacWriter(new KeepOpenStream(stream), 8000);
        flac.Write(new short[8000 * 2]);
        flac.Flush();
        Assert.Equal(TimeSpan.FromSeconds(2), flac.Duration);

        // A power cut now would leave a file whose header doesn't know the length yet, but plays.
        var cutHere = stream.ToArray();
        Assert.Null(new FlacReader(new MemoryStream(cutHere)).Info.Duration);
        Assert.Equal(12288, ReadFlac(cutHere).Samples.Count); // 3 whole blocks of 4096 were on disk

        flac.Dispose();
        var finished = new FlacReader(new MemoryStream(stream.ToArray())).Info;
        Assert.Equal(TimeSpan.FromSeconds(2), finished.Duration);
    }

    [Fact]
    public void A_file_cut_off_mid_block_gives_back_everything_before_the_cut()
    {
        var samples = VoiceLike(40_000);
        var file = WriteFlac(samples);

        var (_, decoded, cutOff) = ReadFlac(file[..(file.Length * 2 / 3)]);

        Assert.True(cutOff);
        Assert.True(decoded.Count > 20_000);
        Assert.Equal(samples.Take(decoded.Count).Select(s => (int)s), decoded);
    }

    [Fact]
    public void A_damaged_file_is_reported_instead_of_played_wrongly()
    {
        var file = WriteFlac(VoiceLike(40_000));
        file[file.Length / 2] ^= 0x55;

        Assert.Throws<InvalidDataException>(() => ReadFlac(file));
    }

    [Fact]
    public void The_header_holds_a_checksum_of_the_sound()
    {
        var samples = VoiceLike(10_000);
        var file = WriteFlac(samples);

        var pcm = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, pcm, 0, pcm.Length); // little-endian 16-bit, as FLAC checksums it
        Assert.Equal(MD5.HashData(pcm), file.AsSpan(26, 16).ToArray()); // after "fLaC", the block header and 18 bytes of facts
    }

    [Fact]
    public void Files_that_are_not_flac_are_recognised()
    {
        Assert.Throws<InvalidDataException>(() => new FlacReader(new MemoryStream("just some text, not sound"u8.ToArray())));
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not sound");
            Assert.Null(FlacReader.ReadInfo(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Stereo_sound_must_come_in_pairs()
    {
        using var flac = new FlacWriter(new MemoryStream(), 48000, channels: 2);
        Assert.Throws<ArgumentException>(() => flac.Write(new short[3]));
    }

    /// <summary>A MemoryStream that stays readable after the writer closes it.</summary>
    private sealed class KeepOpenStream(MemoryStream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
    }
}
