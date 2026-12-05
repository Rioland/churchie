namespace Churchie.Core.Audio;

/// <summary>
/// Turns sound into MP3.
///
/// The real work is done by LAME, a free MP3 encoder written in C that the app loads
/// (see Churchie.App/Services/LameMp3Encoder.cs). Core only knows this small interface, so
/// everything around it (reading the recording, checking the result, swapping the files)
/// can be tested without LAME, using a pretend encoder.
/// </summary>
public interface IMp3Encoder : IDisposable
{
    /// <summary>
    /// Encodes some 16-bit samples and writes whatever MP3 data is ready to <paramref name="output"/>.
    /// For stereo the samples are interleaved: left, right, left, right...
    /// </summary>
    void Encode(ReadOnlySpan<short> samples, Stream output);

    /// <summary>Writes the last of the MP3 data. Call it once, after the last <see cref="Encode"/>.</summary>
    void Finish(Stream output);
}

/// <summary>Makes an MP3 encoder for sound with this many samples per second and channels.</summary>
public delegate IMp3Encoder Mp3EncoderMaker(int sampleRate, int channels, int kilobitsPerSecond);
