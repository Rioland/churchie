namespace Churchie.Core.Audio;

/// <summary>
/// Turns an MP3 file back into sound, a little at a time. Only used to draw an MP3
/// recording's waveform on the Record tab (playing it is VLC's job). The app's version
/// uses LAME's decoder; see <c>LameMp3Decoder</c>.
/// </summary>
public interface IMp3Decoder : IDisposable
{
    /// <summary>
    /// Decodes the next part of the file into <paramref name="left"/> and <paramref name="right"/>
    /// (for mono, only <paramref name="left"/> is used). Give each room for at least 4608 samples.
    /// Returns how many samples each channel got; 0 means the end of the file.
    /// </summary>
    int Decode(short[] left, short[] right);

    /// <summary>Samples per second. Known once <see cref="Decode"/> has returned some sound.</summary>
    int SampleRate { get; }

    /// <summary>1 for mono, 2 for stereo. Known once <see cref="Decode"/> has returned some sound.</summary>
    int Channels { get; }
}

/// <summary>Opens an MP3 file for decoding.</summary>
public delegate IMp3Decoder Mp3DecoderMaker(string path);
