using System.Buffers.Binary;
using Churchie.Core.Audio;

namespace Churchie.Core.Tests;

/// <summary>Old .wav recordings: reading them, and "Make smaller" (turning them into .flac).</summary>
public class RecordingShrinkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("churchie-shrink").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string MakeWav(string name, int seconds, int sampleRate = 8000)
    {
        var path = Path.Combine(_folder, name);
        using var wav = new WavWriter(path, sampleRate);
        var samples = new float[sampleRate * seconds];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)(0.3 * Math.Sin(i / 40.0)); // a smooth hum
        wav.Write(samples);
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
        var path = MakeWav("Sermon.wav", seconds: 2);

        using var reader = new WavReader(path);

        Assert.Equal(8000, reader.SampleRate);
        Assert.Equal(1, reader.Channels);
        Assert.Equal(16000, reader.TotalSamples);
        Assert.Equal(16000, AllSamples(reader).Count);
    }

    [Fact]
    public void Wav_reader_copes_with_a_recording_cut_off_before_its_header_was_corrected()
    {
        var path = MakeWav("Cut.wav", seconds: 1);
        var bytes = File.ReadAllBytes(path);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 0); // "0 bytes of sound", as after a power cut
        File.WriteAllBytes(path, bytes);

        using var reader = new WavReader(path);
        Assert.Equal(8000, reader.TotalSamples);
    }

    [Fact]
    public void Make_smaller_keeps_exactly_the_same_sound_and_date_and_removes_the_wav()
    {
        var wav = MakeWav("Sunday sermon.wav", seconds: 3);
        var date = new DateTime(2026, 11, 22, 10, 30, 0);
        File.SetLastWriteTime(wav, date);
        List<short> original;
        using (var reader = new WavReader(wav)) original = AllSamples(reader);
        var wavSize = new FileInfo(wav).Length;
        var steps = new List<double>();

        var flac = RecordingShrinker.Shrink(wav, new SyncProgress(steps.Add));

        Assert.Equal(Path.Combine(_folder, "Sunday sermon.flac"), flac);
        Assert.False(File.Exists(wav));
        Assert.False(File.Exists(flac + ".part"));
        Assert.Equal(date, File.GetLastWriteTime(flac));
        Assert.True(new FileInfo(flac).Length < wavSize / 2);
        Assert.Equal(1.0, steps.Last());

        using var check = new FlacReader(flac);
        var decoded = new List<int>();
        var block = Array.Empty<int>();
        int frames;
        while ((frames = check.ReadBlock(ref block)) > 0) decoded.AddRange(block.Take(frames));
        Assert.Equal(original.Select(s => (int)s), decoded);
    }

    [Fact]
    public void Make_smaller_never_overwrites_an_existing_flac()
    {
        var wav = MakeWav("Twice.wav", seconds: 1);
        File.WriteAllText(Path.Combine(_folder, "Twice.flac"), "already here");

        Assert.Throws<IOException>(() => RecordingShrinker.Shrink(wav));
        Assert.True(File.Exists(wav));
        Assert.Equal("already here", File.ReadAllText(Path.Combine(_folder, "Twice.flac")));
    }

    [Fact]
    public void Make_smaller_leaves_a_file_it_cannot_read_alone()
    {
        var path = Path.Combine(_folder, "Strange.wav");
        File.WriteAllText(path, "this is not really a wav file");

        Assert.Throws<InvalidDataException>(() => RecordingShrinker.Shrink(path));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(Path.Combine(_folder, "Strange.flac")));
        Assert.False(File.Exists(Path.Combine(_folder, "Strange.flac.part")));
    }

    [Fact]
    public void The_list_shows_flac_and_wav_recordings_with_their_length_and_format()
    {
        var wav = MakeWav("Old.wav", seconds: 2);
        var flacPath = Path.Combine(_folder, "New.flac");
        using (var flac = new FlacWriter(flacPath, 8000)) flac.Write(new short[8000 * 3]);
        File.SetLastWriteTime(wav, new DateTime(2026, 11, 1));
        File.SetLastWriteTime(flacPath, new DateTime(2026, 11, 29));
        File.WriteAllText(Path.Combine(_folder, "Half done.flac.part"), "not finished");

        var list = RecordingFiles.List(_folder);

        Assert.Equal(new[] { "New", "Old" }, list.Select(r => r.Name));
        Assert.Equal(new[] { "FLAC", "WAV" }, list.Select(r => r.Format));
        Assert.Equal(TimeSpan.FromSeconds(3), list[0].Duration);
        Assert.Equal(TimeSpan.FromSeconds(2), list[1].Duration);
        Assert.False(list[0].CanShrink);
        Assert.True(list[1].CanShrink);
    }

    [Fact]
    public void Renaming_a_flac_recording_keeps_it_a_flac()
    {
        var path = Path.Combine(_folder, "Recording 2026-11-29 09.30.05.flac");
        using (var flac = new FlacWriter(path, 8000)) flac.Write(new short[800]);

        var renamed = RecordingFiles.Rename(path, "Sunday sermon");

        Assert.Equal(Path.Combine(_folder, "Sunday sermon.flac"), renamed);
        Assert.True(File.Exists(renamed));
    }

    /// <summary>Progress&lt;T&gt; reports later on another thread; this one reports straight away.</summary>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
