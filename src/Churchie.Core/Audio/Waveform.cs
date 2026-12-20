namespace Churchie.Core.Audio;

/// <summary>
/// The shape of a recording, as drawn on the Record tab. The sound is cut into short slices
/// (50 a second); for each slice it keeps how loud the loudest moment was (the peak, drawn
/// dark blue) and the average loudness (the RMS, drawn lighter inside it), both from 0 to 1.
///
/// It is filled as the microphone records, or read from a saved recording with
/// <see cref="FromFile"/>. The sound thread adds to it while the window draws it, so
/// everything goes through a lock.
/// </summary>
public sealed class Waveform
{
    /// <summary>How many slices a second of sound is cut into. 50 is fine enough for any width of track.</summary>
    public const int SlicesPerSecond = 50;

    private readonly object _gate = new();
    private readonly List<float> _peaks = new();
    private readonly List<float> _rms = new();
    private readonly int _samplesPerSlice;

    // The slice being filled.
    private int _count;
    private float _peak;
    private double _sumOfSquares;

    public Waveform(int sampleRate)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        SampleRate = sampleRate;
        _samplesPerSlice = Math.Max(1, sampleRate / SlicesPerSecond);
    }

    public int SampleRate { get; }

    /// <summary>How many finished slices there are.</summary>
    public int SliceCount
    {
        get { lock (_gate) return _peaks.Count; }
    }

    /// <summary>The length of the sound added so far.</summary>
    public TimeSpan Duration
    {
        get
        {
            lock (_gate)
                return TimeSpan.FromSeconds((double)(_peaks.Count * (long)_samplesPerSlice + _count) / SampleRate);
        }
    }

    /// <summary>Adds sound from a microphone: one channel, numbers from -1.0 to +1.0.</summary>
    public void Add(ReadOnlySpan<float> samples)
    {
        lock (_gate)
        {
            foreach (var sample in samples) AddOne(Math.Min(Math.Abs(sample), 1f));
        }
    }

    /// <summary>
    /// Adds 16-bit sound read from a file, channels interleaved (left, right, left, right…).
    /// For stereo, each moment counts as loud as its louder side.
    /// </summary>
    public void Add(ReadOnlySpan<short> samples, int channels)
    {
        if (channels < 1) throw new ArgumentOutOfRangeException(nameof(channels));
        lock (_gate)
        {
            for (var i = 0; i + channels <= samples.Length; i += channels)
            {
                var loudest = 0;
                for (var c = 0; c < channels; c++) loudest = Math.Max(loudest, Math.Abs((int)samples[i + c]));
                AddOne(Math.Min(loudest / 32768f, 1f));
            }
        }
    }

    private void AddOne(float size)
    {
        if (size > _peak) _peak = size;
        _sumOfSquares += size * size;
        if (++_count < _samplesPerSlice) return;

        _peaks.Add(_peak);
        _rms.Add((float)Math.Sqrt(_sumOfSquares / _count));
        _count = 0;
        _peak = 0;
        _sumOfSquares = 0;
    }

    /// <summary>
    /// The loudness to draw in each column of a track <paramref name="columns"/> pixels wide
    /// that shows the time from the start to <paramref name="length"/>. Only columns that
    /// have sound get a value, so a recording still growing leaves the rest of the track empty.
    /// </summary>
    public WaveColumn[] Columns(int columns, TimeSpan length)
    {
        if (columns <= 0 || length <= TimeSpan.Zero) return Array.Empty<WaveColumn>();

        lock (_gate)
        {
            if (_peaks.Count == 0) return Array.Empty<WaveColumn>();

            var slicesShown = length.TotalSeconds * SampleRate / _samplesPerSlice; // slices across the whole track
            var perColumn = slicesShown / columns;
            var filled = (int)Math.Min(columns, Math.Ceiling(_peaks.Count / perColumn));
            var result = new WaveColumn[filled];

            for (var x = 0; x < filled; x++)
            {
                // The slices under this column. When zoomed in, a slice covers several columns.
                var first = (int)(x * perColumn);
                var last = Math.Max(first + 1, (int)((x + 1) * perColumn));
                last = Math.Min(last, _peaks.Count);

                float peak = 0;
                double squares = 0;
                for (var i = first; i < last; i++)
                {
                    peak = Math.Max(peak, _peaks[i]);
                    squares += _rms[i] * _rms[i];
                }
                var n = Math.Max(1, last - first);
                result[x] = new WaveColumn(peak, (float)Math.Sqrt(squares / n));
            }
            return result;
        }
    }

    /// <summary>
    /// Reads a saved recording (.wav, .flac or .mp3) and works out its shape. Takes a few
    /// seconds for a long recording, so the app calls it in the background.
    /// </summary>
    /// <param name="makeMp3Decoder">Opens an MP3 for decoding (the app passes LAME's decoder); only used for .mp3 files.</param>
    /// <exception cref="InvalidDataException">The file isn't a recording this can read.</exception>
    /// <exception cref="OperationCanceledException">Cancelled, e.g. because another recording was picked.</exception>
    public static Waveform FromFile(string path, Mp3DecoderMaker makeMp3Decoder, CancellationToken cancel = default)
    {
        if (string.Equals(Path.GetExtension(path), ".mp3", StringComparison.OrdinalIgnoreCase))
        {
            using var decoder = makeMp3Decoder(path);
            var left = new short[4608];
            var right = new short[4608];
            var both = new short[2 * 4608];
            Waveform? waveform = null;

            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                var count = decoder.Decode(left, right);
                if (count == 0) break;

                // The sample rate is only known once the first frame is decoded.
                waveform ??= new Waveform(decoder.SampleRate);
                if (decoder.Channels == 1)
                {
                    waveform.Add(left.AsSpan(0, count), 1);
                }
                else
                {
                    for (var i = 0; i < count; i++)
                    {
                        both[2 * i] = left[i];
                        both[2 * i + 1] = right[i];
                    }
                    waveform.Add(both.AsSpan(0, 2 * count), 2);
                }
            }
            return waveform ?? throw new InvalidDataException("This MP3 has no sound in it.");
        }

        using var reader = new RecordingSoundReader(path);
        var result = new Waveform(reader.SampleRate);
        var buffer = new short[8192 - 8192 % reader.Channels];
        int read;
        while ((read = reader.Read(buffer)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            result.Add(buffer.AsSpan(0, read), reader.Channels);
        }
        return result;
    }
}

/// <summary>How loud one column of the drawn waveform is: the loudest moment and the average, from 0 to 1.</summary>
public readonly record struct WaveColumn(float Peak, float Rms);
