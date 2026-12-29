using System.Globalization;

namespace Churchie.Core.Audio;

/// <summary>
/// The Recording level on the Record tab: how much the microphone's sound is turned down
/// (or up a little) before it is saved, like the fader for a microphone on a sound desk.
///
/// It is set in decibels, the scale the level meter uses: 0 dB keeps the sound as the
/// microphone gives it, −6 dB is half as loud, −12 dB a quarter, and +6 dB twice as loud.
/// The meter and the waveform show the sound after this change, so the operator sees
/// exactly what goes into the file.
/// </summary>
public static class RecordingGain
{
    /// <summary>The lowest setting: about a thirtieth as loud, for a microphone that is far too hot.</summary>
    public const double MinDecibels = -30;

    /// <summary>The highest setting: four times as loud, for a quiet microphone. More would mostly add hiss.</summary>
    public const double MaxDecibels = 12;

    /// <summary>The starting setting: the sound as the microphone gives it.</summary>
    public const double DefaultDecibels = 0;

    /// <summary>
    /// A raw microphone peak this close to the very loudest a sample can be means the sound
    /// may already be distorted before it reaches Churchie. Turning the level down here makes
    /// the file quieter, but can't undo that; the microphone or mixer has to be turned down.
    /// </summary>
    public const float FullScale = 0.99f;

    /// <summary>Keeps a setting inside the range (a damaged settings file could hold anything).</summary>
    public static double Clamp(double decibels) =>
        double.IsFinite(decibels) ? Math.Clamp(decibels, MinDecibels, MaxDecibels) : DefaultDecibels;

    /// <summary>What every sample is multiplied by: 1 for 0 dB, 0.5 for −6 dB, 2 for +6 dB.</summary>
    public static float ToMultiplier(double decibels) => (float)Math.Pow(10, Clamp(decibels) / 20);

    /// <summary>
    /// Turns a block of sound up or down, in place. Samples louder than full scale are left
    /// for the file writers to clip (see <see cref="Pcm"/>), and the meter shows them red.
    /// </summary>
    public static void Apply(Span<float> samples, float multiplier)
    {
        if (multiplier == 1f) return; // 0 dB: nothing to do
        for (var i = 0; i < samples.Length; i++) samples[i] *= multiplier;
    }

    /// <summary>The setting as the Record tab shows it: "0 dB", "−6 dB", "+3 dB".</summary>
    public static string Describe(double decibels)
    {
        var rounded = (int)Math.Round(Clamp(decibels));
        if (rounded == 0) return "0 dB";
        // A real minus sign (−), which reads better than a hyphen next to a number.
        var number = Math.Abs(rounded).ToString(CultureInfo.InvariantCulture);
        return (rounded < 0 ? "−" : "+") + number + " dB";
    }
}
