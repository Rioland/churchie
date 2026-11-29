namespace Churchie.Core.Audio;

/// <summary>
/// Turns microphone samples into the whole numbers that sound files store.
/// The .wav and .flac writers both use this, so the two formats keep exactly the same sound.
/// </summary>
public static class Pcm
{
    /// <summary>
    /// Microphones give samples as numbers from -1.0 to +1.0; 16-bit sound files store them
    /// as whole numbers from -32768 to +32767. Anything louder than full scale is clipped
    /// rather than wrapping round to a loud crackle.
    /// </summary>
    public static short ToInt16(float sample)
    {
        var clamped = Math.Clamp(sample, -1f, 1f);
        return (short)Math.Round(clamped * short.MaxValue);
    }
}
