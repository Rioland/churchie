namespace Churchie.Core.Audio;

/// <summary>
/// Reads the sound of a recording as 16-bit samples, whether it is a .wav (Churchie before
/// version 0.5) or a .flac (version 0.5 onwards). For stereo, samples come interleaved:
/// left, right, left, right...
/// </summary>
internal sealed class RecordingSoundReader : IDisposable
{
    private readonly WavReader? _wav;
    private readonly FlacReader? _flac;

    // A .flac is decoded a block at a time; these remember the block being handed out.
    private int[] _block = Array.Empty<int>();
    private int _blockCount; // samples (all channels together) in the current block
    private int _blockUsed;  // how many of them have been handed out already

    public int SampleRate { get; }
    public int Channels { get; }

    /// <summary>Samples per channel, as the file's header says. 0 if unknown (a .flac cut off by a power failure).</summary>
    public long TotalSamples { get; }

    /// <exception cref="InvalidDataException">The file isn't a recording this can read.</exception>
    public RecordingSoundReader(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".flac", StringComparison.OrdinalIgnoreCase))
        {
            _flac = new FlacReader(path);
            SampleRate = _flac.Info.SampleRate;
            Channels = _flac.Info.Channels;
            TotalSamples = _flac.Info.TotalSamples;
        }
        else
        {
            _wav = new WavReader(path);
            SampleRate = _wav.SampleRate;
            Channels = _wav.Channels;
            TotalSamples = _wav.TotalSamples;
        }
    }

    /// <summary>
    /// Fills <paramref name="samples"/> with the next samples. Returns how many were written;
    /// 0 means the end. Give it room for a whole number of samples per channel.
    /// </summary>
    public int Read(Span<short> samples)
    {
        if (_wav is not null) return _wav.Read(samples);

        var written = 0;
        while (written < samples.Length)
        {
            if (_blockUsed == _blockCount)
            {
                var frames = _flac!.ReadBlock(ref _block);
                if (frames == 0) break; // the end (or where a power failure cut the file off)
                _blockCount = frames * Channels;
                _blockUsed = 0;
            }

            var take = Math.Min(samples.Length - written, _blockCount - _blockUsed);
            for (var i = 0; i < take; i++)
                samples[written + i] = To16Bit(_block[_blockUsed + i]);
            written += take;
            _blockUsed += take;
        }
        return written;
    }

    /// <summary>
    /// Churchie's own .flac files are 16-bit already. A .flac from another program might use
    /// 24 bits (or 8): move the value up or down so it fits 16 bits, keeping its loudness.
    /// </summary>
    private short To16Bit(int sample)
    {
        var bits = _flac!.Info.BitsPerSample;
        if (bits > 16) return (short)(sample >> (bits - 16));
        if (bits < 16) return (short)(sample << (16 - bits));
        return (short)sample;
    }

    public void Dispose()
    {
        _wav?.Dispose();
        _flac?.Dispose();
    }
}
