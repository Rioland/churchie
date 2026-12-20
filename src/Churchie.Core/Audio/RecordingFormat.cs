namespace Churchie.Core.Audio;

/// <summary>The kind of file a new recording is saved as. Chosen on the Record tab and remembered.</summary>
public enum RecordingFormat
{
    /// <summary>Small (about 58 MB an hour) and plays on any phone, in WhatsApp and in every music player.</summary>
    Mp3,

    /// <summary>Lossless: exactly what the microphone heard, in about half the space of a WAV.</summary>
    Flac,

    /// <summary>Lossless and the biggest, but every sound program can open it.</summary>
    Wav,
}

/// <summary>Names, file endings and sizes of the recording formats, and the writer for each.</summary>
public static class RecordingFormats
{
    /// <summary>The choices on the Record tab, in the order they are listed.</summary>
    public static readonly RecordingFormat[] All = { RecordingFormat.Mp3, RecordingFormat.Flac, RecordingFormat.Wav };

    /// <summary>New recordings are MP3s unless the user picks something else: the size people asked for.</summary>
    public const RecordingFormat Default = RecordingFormat.Mp3;

    /// <summary>The file ending: ".mp3", ".flac" or ".wav".</summary>
    public static string Extension(RecordingFormat format) => format switch
    {
        RecordingFormat.Mp3 => ".mp3",
        RecordingFormat.Flac => ".flac",
        _ => ".wav",
    };

    /// <summary>The short name shown in the format list, e.g. "MP3".</summary>
    public static string Name(RecordingFormat format) => Extension(format).TrimStart('.').ToUpperInvariant();

    /// <summary>One line about the format, for the format list.</summary>
    public static string Description(RecordingFormat format) => format switch
    {
        RecordingFormat.Mp3 => "smallest, plays on any phone",
        RecordingFormat.Flac => "lossless, half the size of WAV",
        _ => "lossless, biggest, opens in any program",
    };

    /// <summary>
    /// Roughly how much disk space an hour of recording takes. Exact for MP3 and WAV; for FLAC
    /// it depends on the sound, and speech usually packs to about half of a WAV.
    /// </summary>
    /// <param name="sampleRate">Samples per second of the microphone, e.g. 44 100 or 48 000.</param>
    public static long BytesPerHour(RecordingFormat format, int sampleRate, int channels = 1)
    {
        long wav = (long)sampleRate * channels * 2 * 3600; // 2 bytes for each 16-bit sample
        return format switch
        {
            RecordingFormat.Mp3 => (long)RecordingShrinker.BitrateFor(channels) * 1000 / 8 * 3600,
            RecordingFormat.Flac => wav / 2,
            _ => wav,
        };
    }

    /// <summary>
    /// Opens a new file for recording in the chosen format.
    /// </summary>
    /// <param name="makeMp3Encoder">Makes the MP3 encoder (the app passes LAME); only used for MP3.</param>
    public static IRecordingWriter CreateWriter(RecordingFormat format, string path, int sampleRate, Mp3EncoderMaker makeMp3Encoder) =>
        format switch
        {
            RecordingFormat.Mp3 => new Mp3Writer(path, sampleRate, channels: 1, makeMp3Encoder),
            RecordingFormat.Flac => new FlacWriter(path, sampleRate),
            _ => new WavWriter(path, sampleRate),
        };
}
