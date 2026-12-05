using Churchie.Core.Audio;

namespace Churchie.Core.Tests;

/// <summary>
/// Reading MP3 files without playing them. The test files are one second of a tone, made by
/// the real LAME encoder in three common shapes (see TestFiles).
/// </summary>
public class Mp3InfoTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("churchie-mp3").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string TestFile(string name) => Path.Combine(AppContext.BaseDirectory, "TestFiles", name);

    private const string Mono128 = "one-second-48k-mono-128k.mp3";      // like "Make smaller" makes
    private const string StereoVbr = "one-second-44k-stereo-vbr.mp3";  // changing bitrate, with a Xing summary
    private const string LowRate = "one-second-16k-mono-64k.mp3";      // MPEG-2, used for low sample rates

    /// <summary>Copies a test file with some bytes changed, added or removed.</summary>
    private string Changed(string name, Func<byte[], byte[]> change)
    {
        var path = Path.Combine(_folder, "changed.mp3");
        File.WriteAllBytes(path, change(File.ReadAllBytes(TestFile(name))));
        return path;
    }

    [Theory]
    [InlineData(Mono128, 48000, 1)]
    [InlineData(StereoVbr, 44100, 2)]
    [InlineData(LowRate, 16000, 1)]
    public void Check_reads_the_format_and_length(string name, int sampleRate, int channels)
    {
        var details = Mp3Info.Check(TestFile(name));

        Assert.NotNull(details);
        Assert.Equal(sampleRate, details.SampleRate);
        Assert.Equal(channels, details.Channels);
        // One second of sound, plus the encoder's few frames of padding (and LAME's summary frame).
        Assert.InRange(details.Duration.TotalSeconds, 1.0, 1.15);
    }

    [Fact]
    public void Check_reports_the_bitrate_of_a_constant_bitrate_file()
    {
        Assert.Equal(128, Mp3Info.Check(TestFile(Mono128))!.KilobitsPerSecond);
        Assert.Equal(64, Mp3Info.Check(TestFile(LowRate))!.KilobitsPerSecond);
    }

    [Theory]
    [InlineData(Mono128)]
    [InlineData(StereoVbr)]
    [InlineData(LowRate)]
    public void The_quick_length_for_the_list_is_about_one_second(string name)
    {
        var duration = Mp3Info.ReadDuration(TestFile(name));

        Assert.NotNull(duration);
        Assert.InRange(duration!.Value.TotalSeconds, 0.98, 1.15);
    }

    [Fact]
    public void Tags_before_and_after_the_sound_are_skipped()
    {
        // An ID3v2 tag of 20 bytes in front (its size is stored 7 bits per byte), and a 128-byte
        // ID3v1 tag at the end, as music programs add for the title and artist.
        var id3v2 = new byte[30];
        "ID3"u8.CopyTo(id3v2);
        id3v2[3] = 3;
        id3v2[9] = 20;
        var id3v1 = new byte[128];
        "TAG"u8.CopyTo(id3v1);
        var plain = Mp3Info.Check(TestFile(Mono128))!;

        var path = Changed(Mono128, bytes => id3v2.Concat(bytes).Concat(id3v1).ToArray());

        Assert.Equal(plain, Mp3Info.Check(path));
        Assert.InRange(Mp3Info.ReadDuration(path)!.Value.TotalSeconds, 0.98, 1.15);
    }

    [Fact]
    public void A_file_cut_off_in_the_last_frame_fails_the_check()
    {
        var path = Changed(Mono128, bytes => bytes[..^100]);

        Assert.Null(Mp3Info.Check(path));
    }

    [Fact]
    public void Rubbish_in_the_middle_fails_the_check()
    {
        var path = Changed(Mono128, bytes => bytes[..3000].Concat("oops"u8.ToArray()).Concat(bytes[3000..]).ToArray());

        Assert.Null(Mp3Info.Check(path));
    }

    [Fact]
    public void A_file_that_is_not_an_mp3_is_recognised()
    {
        var path = Path.Combine(_folder, "notes.mp3");
        File.WriteAllText(path, "These are my sermon notes, not a recording.");

        Assert.Null(Mp3Info.Check(path));
        Assert.Null(Mp3Info.ReadDuration(path));
        Assert.Null(Mp3Info.Check(Path.Combine(AppContext.BaseDirectory, "kjv.json.gz")));
    }

    [Fact]
    public void A_frame_header_is_decoded()
    {
        // MPEG-1 Layer III, 128 kbps, 48 000 samples a second, one channel.
        var header = Mp3Info.ParseHeader(new byte[] { 0xFF, 0xFB, 0x94, 0xC0 });

        Assert.NotNull(header);
        Assert.Equal(48000, header!.Value.SampleRate);
        Assert.Equal(128, header!.Value.KilobitsPerSecond);
        Assert.Equal(1, header!.Value.Channels);
        Assert.Equal(384, header!.Value.Length); // 144 × 128 000 / 48 000
        Assert.Equal(1152, header!.Value.SamplesPerFrame);
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0xFB, 0x94, 0xC0 })] // no sync pattern
    [InlineData(new byte[] { 0xFF, 0xFD, 0x94, 0xC0 })] // Layer II, not MP3
    [InlineData(new byte[] { 0xFF, 0xFB, 0xF4, 0xC0 })] // bitrate index 15 doesn't exist
    [InlineData(new byte[] { 0xFF, 0xFB, 0x9C, 0xC0 })] // sample rate index 3 doesn't exist
    public void Things_that_are_not_frame_headers_are_rejected(byte[] bytes)
    {
        Assert.Null(Mp3Info.ParseHeader(bytes));
    }
}
