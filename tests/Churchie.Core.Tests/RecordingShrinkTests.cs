using System.Buffers.Binary;
using Churchie.Core.Audio;

namespace Churchie.Core.Tests;

/// <summary>Reading old .wav recordings, and "Make smaller" (turning .wav and .flac into .mp3).</summary>
public class RecordingShrinkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("churchie-shrink").FullName;

    // The encoders "Make smaller" made, so tests can look at what they were given.
    private readonly List<FakeMp3Encoder> _encoders = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>For Shrink: makes a pretend encoder (with an optional fault) and remembers it.</summary>
    private Mp3EncoderMaker Encoder(FakeMp3Encoder.Fault fault = FakeMp3Encoder.Fault.None) =>
        (rate, channels, kbps) =>
        {
            var encoder = new FakeMp3Encoder(rate, channels, kbps, fault);
            _encoders.Add(encoder);
            return encoder;
        };

    private static short[] Hum(int count) =>
        Enumerable.Range(0, count).Select(i => (short)(10000 * Math.Sin(i / 40.0))).ToArray();

    private string MakeWav(string name, double seconds, int sampleRate = 48000)
    {
        var path = Path.Combine(_folder, name);
        using var wav = new WavWriter(path, sampleRate);
        var samples = new float[(int)(sampleRate * seconds)];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)(0.3 * Math.Sin(i / 40.0)); // a smooth hum
        wav.Write(samples);
        return path;
    }

    private string MakeFlac(string name, short[] samples, int channels = 1)
    {
        var path = Path.Combine(_folder, name);
        using var flac = new FlacWriter(path, 48000, channels);
        flac.Write(samples);
        return path;
    }

    private static List<short> AllSamples(WavReader reader)
    {
        var all = new List<short>();
        var piece = new short[1000];
        int count;
        while ((count = reader.Read(piece)) > 0) all.AddRange(piece.Take(count));
        return all;
    }

    [Fact]
    public void Wav_reader_reads_back_what_the_wav_writer_wrote()
    {
        var path = MakeWav("Sermon.wav", seconds: 2, sampleRate: 8000);

        using var reader = new WavReader(path);

        Assert.Equal(8000, reader.SampleRate);
        Assert.Equal(1, reader.Channels);
        Assert.Equal(16000, reader.TotalSamples);
        Assert.Equal(16000, AllSamples(reader).Count);
    }

    [Fact]
    public void Wav_reader_copes_with_a_recording_cut_off_before_its_header_was_corrected()
    {
        var path = MakeWav("Cut.wav", seconds: 1, sampleRate: 8000);
        var bytes = File.ReadAllBytes(path);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 0); // "0 bytes of sound", as after a power cut
        File.WriteAllBytes(path, bytes);

        using var reader = new WavReader(path);
        Assert.Equal(8000, reader.TotalSamples);
    }

    [Fact]
    public void Make_smaller_turns_a_wav_into_an_mp3_with_its_date_and_removes_the_wav()
    {
        var wav = MakeWav("Sunday sermon.wav", seconds: 3);
        var date = new DateTime(2026, 11, 22, 10, 30, 0);
        File.SetLastWriteTime(wav, date);
        List<short> original;
        using (var reader = new WavReader(wav)) original = AllSamples(reader);
        var steps = new List<double>();

        var mp3 = RecordingShrinker.Shrink(wav, Encoder(), new SyncProgress(steps.Add));

        Assert.Equal(Path.Combine(_folder, "Sunday sermon.mp3"), mp3);
        Assert.False(File.Exists(wav));
        Assert.False(File.Exists(mp3 + ".part"));
        Assert.Equal(date, File.GetLastWriteTime(mp3));
        Assert.Equal(1.0, steps.Last());

        // The encoder got the whole recording, in order, as one channel at 128 kbps...
        var encoder = Assert.Single(_encoders);
        Assert.Equal((48000, 1, 128), (encoder.SampleRate, encoder.Channels, encoder.KilobitsPerSecond));
        Assert.Equal(original, encoder.Received);
        Assert.True(encoder.Finished);
        Assert.True(encoder.Disposed);
        // ...and what it made is a complete MP3 of the right length.
        var details = Mp3Info.Check(mp3);
        Assert.NotNull(details);
        Assert.InRange(details.Duration.TotalSeconds, 3.0, 3.25);
    }

    [Fact]
    public void Make_smaller_turns_a_flac_into_an_mp3_too()
    {
        var sound = Hum(48000 * 2);
        var flac = MakeFlac("Recording 2026-11-29 09.30.05.flac", sound);

        var mp3 = RecordingShrinker.Shrink(flac, Encoder());

        Assert.Equal(Path.ChangeExtension(flac, ".mp3"), mp3);
        Assert.False(File.Exists(flac));
        Assert.Equal(sound, Assert.Single(_encoders).Received);
    }

    [Fact]
    public void A_stereo_recording_becomes_a_192_kbps_stereo_mp3()
    {
        var sound = Hum(48000 * 2); // one second of left, right, left, right...
        var flac = MakeFlac("Stereo.flac", sound, channels: 2);

        RecordingShrinker.Shrink(flac, Encoder());

        var encoder = Assert.Single(_encoders);
        Assert.Equal((2, 192), (encoder.Channels, encoder.KilobitsPerSecond));
        Assert.Equal(sound, encoder.Received);
    }

    [Fact]
    public void Make_smaller_never_overwrites_an_existing_mp3()
    {
        var wav = MakeWav("Twice.wav", seconds: 1);
        File.WriteAllText(Path.Combine(_folder, "Twice.mp3"), "already here");

        Assert.Throws<IOException>(() => RecordingShrinker.Shrink(wav, Encoder()));
        Assert.True(File.Exists(wav));
        Assert.Equal("already here", File.ReadAllText(Path.Combine(_folder, "Twice.mp3")));
    }

    [Fact]
    public void Make_smaller_leaves_a_file_it_cannot_read_alone()
    {
        var path = Path.Combine(_folder, "Strange.wav");
        File.WriteAllText(path, "this is not really a wav file");

        Assert.Throws<InvalidDataException>(() => RecordingShrinker.Shrink(path, Encoder()));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(Path.Combine(_folder, "Strange.mp3")));
        Assert.False(File.Exists(Path.Combine(_folder, "Strange.mp3.part")));
    }

    [Theory]
    [InlineData(FakeMp3Encoder.Fault.Garbage)]  // not an MP3 at all
    [InlineData(FakeMp3Encoder.Fault.TooShort)] // a real MP3, but sound is missing
    public void A_bad_mp3_is_caught_and_the_original_is_kept(FakeMp3Encoder.Fault fault)
    {
        var wav = MakeWav("Precious.wav", seconds: 2);
        var before = File.ReadAllBytes(wav);

        Assert.Throws<InvalidDataException>(() => RecordingShrinker.Shrink(wav, Encoder(fault)));

        Assert.Equal(before, File.ReadAllBytes(wav));
        Assert.False(File.Exists(Path.Combine(_folder, "Precious.mp3")));
        Assert.False(File.Exists(Path.Combine(_folder, "Precious.mp3.part")));
    }

    [Fact]
    public void When_the_encoder_is_missing_the_original_is_kept()
    {
        var flac = MakeFlac("Sermon.flac", Hum(48000));
        Mp3EncoderMaker missing = (_, _, _) => throw new DllNotFoundException("libmp3lame");

        Assert.Throws<DllNotFoundException>(() => RecordingShrinker.Shrink(flac, missing));

        Assert.True(File.Exists(flac));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Cancelling_keeps_the_original()
    {
        var wav = MakeWav("Long.wav", seconds: 3);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => RecordingShrinker.Shrink(wav, Encoder(), cancel: cancel.Token));

        Assert.True(File.Exists(wav));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void An_empty_recording_is_left_alone()
    {
        var flac = MakeFlac("Nothing.flac", Array.Empty<short>());

        Assert.Throws<InvalidDataException>(() => RecordingShrinker.Shrink(flac, Encoder()));
        Assert.True(File.Exists(flac));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("Sermon.wav", true)]
    [InlineData("Sermon.WAV", true)]
    [InlineData("Sermon.flac", true)]
    [InlineData("Sermon.mp3", false)] // already as small as it gets
    public void Wav_and_flac_recordings_can_be_made_smaller(string name, bool expected)
    {
        Assert.Equal(expected, RecordingShrinker.CanShrink(name));
    }

    [Fact]
    public void The_size_estimate_is_about_58_MB_an_hour()
    {
        Assert.Equal(57_600_000, RecordingShrinker.EstimateSize(TimeSpan.FromHours(1)));
    }

    [Fact]
    public void The_list_shows_flac_mp3_and_wav_recordings_with_their_length_and_format()
    {
        var wav = MakeWav("Old.wav", seconds: 2, sampleRate: 8000);
        var flacPath = MakeFlac("New.flac", new short[48000 * 3]);
        var mp3Path = Path.Combine(_folder, "Shared.mp3");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestFiles", "one-second-48k-mono-128k.mp3"), mp3Path);
        File.SetLastWriteTime(wav, new DateTime(2026, 11, 1));
        File.SetLastWriteTime(mp3Path, new DateTime(2026, 11, 15));
        File.SetLastWriteTime(flacPath, new DateTime(2026, 11, 29));
        File.WriteAllText(Path.Combine(_folder, "Half done.mp3.part"), "not finished");

        var list = RecordingFiles.List(_folder);

        Assert.Equal(new[] { "New", "Shared", "Old" }, list.Select(r => r.Name));
        Assert.Equal(new[] { "FLAC", "MP3", "WAV" }, list.Select(r => r.Format));
        Assert.Equal(TimeSpan.FromSeconds(3), list[0].Duration);
        Assert.InRange(list[1].Duration!.Value.TotalSeconds, 0.95, 1.1);
        Assert.Equal(TimeSpan.FromSeconds(2), list[2].Duration);
        Assert.Equal(new[] { true, false, true }, list.Select(r => r.CanShrink));
    }

    [Theory]
    [InlineData(".flac")]
    [InlineData(".mp3")]
    public void Renaming_a_recording_keeps_its_kind(string extension)
    {
        var path = Path.Combine(_folder, "Recording 2026-11-29 09.30.05" + extension);
        File.WriteAllBytes(path, new byte[100]);

        var renamed = RecordingFiles.Rename(path, "Sunday sermon");

        Assert.Equal(Path.Combine(_folder, "Sunday sermon" + extension), renamed);
        Assert.True(File.Exists(renamed));
    }

    /// <summary>Progress&lt;T&gt; reports later on another thread; this one reports straight away.</summary>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
