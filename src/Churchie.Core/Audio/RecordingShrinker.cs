namespace Churchie.Core.Audio;

/// <summary>
/// "Make smaller": turns a recording (.wav or .flac) into an MP3.
///
/// Why MP3: an hour of one microphone takes about 58 MB as MP3, against about 345 MB as .wav
/// and 150–200 MB as .flac, and MP3s play on every phone and computer and in WhatsApp.
/// MP3 saves space by leaving out details of the sound that people can't hear. At the
/// bitrates used here (see <see cref="BitrateFor"/>) listeners can't tell it from the original.
///
/// Safety first, because a sermon recording can't be made again:
///   1. the MP3 is written under a temporary name ("….mp3.part");
///   2. it is checked: it must be a complete MP3 that lasts as long as the recording;
///   3. only then is it given its real name and the original removed.
/// If anything goes wrong, the original is left exactly as it was.
/// </summary>
public static class RecordingShrinker
{
    private const int PieceSize = 1 << 16; // samples per channel handled at a time

    /// <summary>The kinds of recording that can be made smaller.</summary>
    private static readonly string[] ShrinkableExtensions = { ".wav", ".flac" };

    /// <summary>
    /// Kilobits per second for the MP3. 128 for a single channel (Churchie records one
    /// microphone), 192 for stereo. Both are well above what speech and music need to sound
    /// the same as the original, while still being a fraction of the size.
    /// </summary>
    public static int BitrateFor(int channels) => channels == 1 ? 128 : 192;

    /// <summary>True for recordings that can be made smaller (.wav and .flac; an .mp3 already is).</summary>
    public static bool CanShrink(string path) =>
        ShrinkableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Roughly how many bytes the MP3 of a single-microphone recording this long will take.</summary>
    public static long EstimateSize(TimeSpan duration) =>
        (long)(duration.TotalSeconds * BitrateFor(1) * 1000 / 8);

    /// <summary>Turns a recording into an .mp3 and removes the original. Returns the new file's path.</summary>
    /// <param name="makeEncoder">Makes the MP3 encoder (the app passes LAME; tests pass a pretend one).</param>
    /// <param name="progress">Told how far along it is, from 0 to 1.</param>
    /// <exception cref="IOException">An .mp3 with that name already exists, or the disk is full.</exception>
    /// <exception cref="InvalidDataException">The recording can't be read, or the new MP3 failed the check.</exception>
    public static string Shrink(string path, Mp3EncoderMaker makeEncoder, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var mp3Path = Path.ChangeExtension(path, ".mp3");
        if (File.Exists(mp3Path))
            throw new IOException($"There is already a recording called \"{Path.GetFileName(mp3Path)}\".");

        var temporary = mp3Path + ".part";
        var originalTime = File.GetLastWriteTime(path);
        progress = progress is null ? null : new EveryPercent(progress);
        try
        {
            // 1. Write the MP3
            long samplesRead;
            int sampleRate;
            using (var sound = new RecordingSoundReader(path))
            {
                if (sound.Channels > 2)
                    throw new InvalidDataException($"An MP3 can hold one or two channels, but this recording has {sound.Channels}.");
                sampleRate = sound.SampleRate;

                using var encoder = makeEncoder(sound.SampleRate, sound.Channels, BitrateFor(sound.Channels));
                using var output = File.Create(temporary);
                samplesRead = Encode(sound, encoder, output, progress, cancel);
                encoder.Finish(output);
            }
            if (samplesRead == 0)
                throw new InvalidDataException("The recording is empty, so there is nothing to make smaller.");

            // 2. Check it
            CheckMp3(temporary, (double)samplesRead / sampleRate);

            // 3. Swap them over. The MP3 keeps the recording's date, so the list order doesn't change.
            File.Move(temporary, mp3Path);
            File.SetLastWriteTime(mp3Path, originalTime);
            File.Delete(path);
            progress?.Report(1);
            return mp3Path;
        }
        catch
        {
            try { File.Delete(temporary); } catch (IOException) { /* nothing more we can do */ }
            throw;
        }
    }

    /// <summary>Feeds all of the recording's sound to the encoder. Returns how many samples (per channel) it read.</summary>
    private static long Encode(RecordingSoundReader sound, IMp3Encoder encoder, Stream output, IProgress<double>? progress, CancellationToken cancel)
    {
        var piece = new short[PieceSize * sound.Channels];
        long done = 0;
        int count;
        while ((count = sound.Read(piece)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            encoder.Encode(piece.AsSpan(0, count), output);
            done += count / sound.Channels;
            // The length is unknown for a .flac cut off by a power failure: then no percentage.
            if (sound.TotalSamples > 0)
                progress?.Report(0.95 * Math.Min(1, (double)done / sound.TotalSamples));
        }
        return done;
    }

    /// <summary>Throws unless the file is a complete MP3 about as long as the recording.</summary>
    private static void CheckMp3(string mp3Path, double expectedSeconds)
    {
        var mp3 = Mp3Info.Check(mp3Path)
                  ?? throw new InvalidDataException("The new MP3 file came out incomplete.");

        // An MP3 is never shorter than its sound, but the encoder adds a little silence at the
        // start and end to fill whole frames (well under a quarter of a second).
        var seconds = mp3.Duration.TotalSeconds;
        if (seconds < expectedSeconds - 0.01 || seconds > expectedSeconds + 0.25)
            throw new InvalidDataException(
                $"The new MP3 lasts {seconds:0.00} seconds but the recording lasts {expectedSeconds:0.00}.");
    }

    /// <summary>Passes on progress only when it has grown by a whole percent, so the window isn't flooded.</summary>
    private sealed class EveryPercent(IProgress<double> inner) : IProgress<double>
    {
        private int _lastPercent = -1;

        public void Report(double value)
        {
            var percent = (int)(value * 100);
            if (percent == _lastPercent) return;
            _lastPercent = percent;
            inner.Report(value);
        }
    }
}
