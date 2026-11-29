namespace Churchie.Core.Audio;

/// <summary>
/// Makes an old .wav recording smaller by turning it into a .flac with exactly the same sound.
///
/// Safety first, because a sermon recording can't be made again:
///   1. the .flac is written under a temporary name ("….flac.part");
///   2. it is read back and compared with the .wav, sample by sample;
///   3. only if every sample matches is it given its real name and the .wav removed.
/// If anything goes wrong, the .wav is left exactly as it was.
/// </summary>
public static class RecordingShrinker
{
    private const int PieceSize = 1 << 16; // samples handled at a time

    /// <summary>True for recordings that can be made smaller (.wav files).</summary>
    public static bool CanShrink(string path) =>
        string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase);

    /// <summary>Converts a .wav recording to .flac and removes the .wav. Returns the new file's path.</summary>
    /// <param name="progress">Told how far along it is, from 0 to 1.</param>
    /// <exception cref="IOException">A .flac with that name already exists, or the disk is full.</exception>
    /// <exception cref="InvalidDataException">The .wav can't be read, or the check found a difference.</exception>
    public static string Shrink(string wavPath, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var flacPath = Path.ChangeExtension(wavPath, ".flac");
        if (File.Exists(flacPath))
            throw new IOException($"There is already a recording called \"{Path.GetFileName(flacPath)}\".");

        var temporary = flacPath + ".part";
        var originalTime = File.GetLastWriteTime(wavPath);
        progress = progress is null ? null : new EveryPercent(progress);
        try
        {
            // 1. Write the .flac (the first half of the progress bar)
            using (var wav = new WavReader(wavPath))
            using (var flac = new FlacWriter(temporary, wav.SampleRate, wav.Channels))
            {
                var piece = new short[PieceSize * wav.Channels];
                long done = 0;
                int count;
                while ((count = wav.Read(piece)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    flac.Write(piece.AsSpan(0, count));
                    done += count / wav.Channels;
                    progress?.Report(0.5 * done / Math.Max(1, wav.TotalSamples));
                }
            }

            // 2. Read it back and compare (the second half)
            CheckSameSound(wavPath, temporary, progress, cancel);

            // 3. Swap them over. The .flac keeps the recording's date, so the list order doesn't change.
            File.Move(temporary, flacPath);
            File.SetLastWriteTime(flacPath, originalTime);
            File.Delete(wavPath);
            progress?.Report(1);
            return flacPath;
        }
        catch
        {
            try { File.Delete(temporary); } catch (IOException) { /* nothing more we can do */ }
            throw;
        }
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

    /// <summary>Throws unless the two files hold exactly the same samples.</summary>
    private static void CheckSameSound(string wavPath, string flacPath, IProgress<double>? progress, CancellationToken cancel)
    {
        using var wav = new WavReader(wavPath);
        using var flac = new FlacReader(flacPath);
        if (flac.Info.SampleRate != wav.SampleRate || flac.Info.Channels != wav.Channels || flac.Info.TotalSamples != wav.TotalSamples)
            throw new InvalidDataException("The new file doesn't match the recording.");

        var block = Array.Empty<int>();
        var expected = new short[FlacWriter.BlockSize * wav.Channels];
        long done = 0;
        int frames;
        while ((frames = flac.ReadBlock(ref block)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var count = frames * wav.Channels;
            if (wav.Read(expected.AsSpan(0, count)) != count)
                throw new InvalidDataException("The new file is longer than the recording.");
            for (var i = 0; i < count; i++)
                if (block[i] != expected[i])
                    throw new InvalidDataException("The new file doesn't sound exactly like the recording.");
            done += frames;
            progress?.Report(0.5 + 0.5 * done / Math.Max(1, wav.TotalSamples));
        }
        if (flac.WasCutOff || done != wav.TotalSamples)
            throw new InvalidDataException("The new file is shorter than the recording.");
    }
}
