namespace Churchie.Core.Audio;

/// <summary>
/// Saves sound from the microphone into a file. There is one for each recording format
/// (<see cref="Mp3Writer"/>, <see cref="FlacWriter"/>, <see cref="WavWriter"/>), so the
/// recorder doesn't need to know which format it is writing.
/// </summary>
public interface IRecordingWriter : IDisposable
{
    /// <summary>Adds sound from a microphone: numbers from -1.0 to +1.0, channels interleaved.</summary>
    void Write(ReadOnlySpan<float> samples);

    /// <summary>Saves everything so far to disk (called every few seconds), so a power cut loses very little.</summary>
    void Flush();

    /// <summary>Length of the sound written so far.</summary>
    TimeSpan Duration { get; }

    /// <summary>Size of the file so far, in bytes.</summary>
    long FileSize { get; }
}
