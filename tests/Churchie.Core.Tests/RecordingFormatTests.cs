using Churchie.Core.Audio;
using Churchie.Core.Models;

namespace Churchie.Core.Tests;

/// <summary>Choosing MP3, FLAC or WAV for new recordings, and the writer for each.</summary>
public class RecordingFormatTests
{
    [Fact]
    public void New_recordings_are_mp3_unless_the_user_picks_another_format()
    {
        Assert.Equal(RecordingFormat.Mp3, RecordingFormats.Default);
        Assert.Equal(RecordingFormat.Mp3, new AppSettings().RecordingFormat);
        Assert.Equal(new[] { RecordingFormat.Mp3, RecordingFormat.Flac, RecordingFormat.Wav }, RecordingFormats.All);
    }

    [Theory]
    [InlineData(RecordingFormat.Mp3, ".mp3", "MP3")]
    [InlineData(RecordingFormat.Flac, ".flac", "FLAC")]
    [InlineData(RecordingFormat.Wav, ".wav", "WAV")]
    public void Each_format_has_its_file_ending_and_name(RecordingFormat format, string extension, string name)
    {
        Assert.Equal(extension, RecordingFormats.Extension(format));
        Assert.Equal(name, RecordingFormats.Name(format));
        Assert.False(string.IsNullOrWhiteSpace(RecordingFormats.Description(format)));
        // Whatever is recorded shows up in the recordings list.
        Assert.True(RecordingFiles.IsRecording("x" + extension));
    }

    [Fact]
    public void Mp3_is_by_far_the_smallest()
    {
        // An hour of mono speech from a 44.1 kHz microphone.
        var mp3 = RecordingFormats.BytesPerHour(RecordingFormat.Mp3, 44100);
        var flac = RecordingFormats.BytesPerHour(RecordingFormat.Flac, 44100);
        var wav = RecordingFormats.BytesPerHour(RecordingFormat.Wav, 44100);

        Assert.Equal(57_600_000, mp3);       // 128 kbps
        Assert.Equal(317_520_000, wav);      // 44 100 × 2 bytes × 3600
        Assert.Equal(wav / 2, flac);
        Assert.True(mp3 < flac && flac < wav);
    }

    [Fact]
    public void The_settings_file_keeps_the_choice()
    {
        var folder = Directory.CreateTempSubdirectory("churchie-format").FullName;
        try
        {
            var path = Path.Combine(folder, "settings.json");
            Services.SettingsStore.Save(path, new AppSettings { RecordingFormat = RecordingFormat.Wav });

            Assert.Contains("\"Wav\"", File.ReadAllText(path)); // stored as a word, not a number
            Assert.Equal(RecordingFormat.Wav, Services.SettingsStore.Load(path).RecordingFormat);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(RecordingFormat.Flac)]
    [InlineData(RecordingFormat.Wav)]
    public void Lossless_writers_make_files_the_recordings_list_can_read(RecordingFormat format)
    {
        var folder = Directory.CreateTempSubdirectory("churchie-format").FullName;
        try
        {
            var path = RecordingFiles.NewFilePath(folder, new DateTime(2026, 12, 20, 10, 0, 0), format);
            using (var writer = RecordingFormats.CreateWriter(format, path, 48000, (_, _, _) => throw new InvalidOperationException("No MP3 maker needed")))
            {
                writer.Write(Tone(48000 * 2, 0.5f)); // two seconds
                writer.Flush();
                Assert.Equal(2.0, writer.Duration.TotalSeconds, 3);
                Assert.True(writer.FileSize > 0);
            }

            Assert.EndsWith(RecordingFormats.Extension(format), path);
            Assert.Equal(2.0, RecordingFiles.ReadDuration(path)!.Value.TotalSeconds, 2);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_mp3_writer_sends_all_the_sound_to_the_encoder_and_finishes_the_file()
    {
        FakeMp3Encoder? encoder = null;
        var file = new MemoryStream();
        var writer = new Mp3Writer(file, 48000, 1, (rate, channels, kbps) => encoder = new FakeMp3Encoder(rate, channels, kbps));

        var sound = Tone(48000 * 3, 0.25f); // three seconds
        writer.Write(sound[..10_000]);
        writer.Write(sound[10_000..]);      // in two pieces, like the microphone sends it
        writer.Flush();

        Assert.Equal(128, encoder!.KilobitsPerSecond); // the same quality as "Make smaller"
        Assert.Equal(3.0, writer.Duration.TotalSeconds, 3);
        Assert.Equal(sound.Length, encoder.Received.Count);
        Assert.Equal(Pcm.ToInt16(sound[12_345]), encoder.Received[12_345]);
        Assert.True(writer.FileSize > 0);

        writer.Dispose();
        Assert.True(encoder.Finished);
        Assert.True(encoder.Disposed);
        // The result is a proper MP3 of the right length.
        var details = Mp3Info.Check(new MemoryStream(file.ToArray()));
        Assert.Equal(3.0, details.Duration.TotalSeconds, 1);
    }

    [Fact]
    public void A_missing_mp3_maker_leaves_no_empty_file_behind()
    {
        var folder = Directory.CreateTempSubdirectory("churchie-format").FullName;
        try
        {
            var path = Path.Combine(folder, "Recording.mp3");
            Assert.Throws<InvalidOperationException>(() =>
                RecordingFormats.CreateWriter(RecordingFormat.Mp3, path, 48000, (_, _, _) => throw new InvalidOperationException("The MP3 maker isn't installed.")));
            Assert.False(File.Exists(path));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>A steady tone at the given loudness (0..1), as a microphone would send it.</summary>
    internal static float[] Tone(int samples, float loudness, int sampleRate = 48000) =>
        Enumerable.Range(0, samples).Select(i => loudness * MathF.Sin(2 * MathF.PI * 440 * i / sampleRate)).ToArray();
}
