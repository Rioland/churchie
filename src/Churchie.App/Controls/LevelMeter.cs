using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Churchie.Core.Audio;

namespace Churchie.App.Controls;

/// <summary>
/// The microphone level meter on the Record tab, like a sound desk's: a bar that runs
/// green, then yellow, then red as the sound gets louder, with a decibel scale underneath
/// (-60 dB on the left is near silence, 0 dB on the right is the loudest possible). The
/// small box at the right end lights up red while the sound is distorting.
/// </summary>
public sealed class LevelMeter : Control
{
    public static readonly StyledProperty<double> LevelProperty =
        AvaloniaProperty.Register<LevelMeter, double>(nameof(Level));

    public static readonly StyledProperty<bool> IsClippingProperty =
        AvaloniaProperty.Register<LevelMeter, bool>(nameof(IsClipping));

    /// <summary>How full the bar is, from 0 to 1 (see <see cref="AudioLevel.ToMeter"/>).</summary>
    public double Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    /// <summary>True while the sound is so loud it distorts.</summary>
    public bool IsClipping
    {
        get => GetValue(IsClippingProperty);
        set => SetValue(IsClippingProperty, value);
    }

    // The decibel marks on the scale.
    private static readonly int[] Marks = { -60, -48, -36, -24, -18, -12, -6, -3, 0 };

    private const double BarHeight = 12;
    private const double ClipBoxWidth = 12;

    private static readonly IBrush EmptyBrush = new SolidColorBrush(Color.Parse("#161925"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#8B93B5"));
    private static readonly IPen TickPen = new Pen(new SolidColorBrush(Color.Parse("#4A5070")), 1);
    private static readonly IBrush ClipOffBrush = new SolidColorBrush(Color.Parse("#3A2026"));
    private static readonly IBrush ClipOnBrush = new SolidColorBrush(Color.Parse("#E5484D"));

    static LevelMeter()
    {
        AffectsRender<LevelMeter>(LevelProperty, IsClippingProperty);
    }

    protected override Size MeasureOverride(Size availableSize) => new(200, BarHeight + 16);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width - ClipBoxWidth - 4;
        if (width < 20) return;

        var bar = new Rect(0, 0, width, BarHeight);
        context.FillRectangle(EmptyBrush, bar, 3);

        // The colours sit at fixed places along the bar (green for speech, yellow when loud,
        // red near the top), so a louder sound reaches further into the warning colours.
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(width, 0, RelativeUnit.Absolute),
            GradientStops =
            {
                new GradientStop(Color.Parse("#2FBF71"), 0),
                new GradientStop(Color.Parse("#3DD68C"), 0.7),
                new GradientStop(Color.Parse("#F2C94C"), 0.88),
                new GradientStop(Color.Parse("#E5484D"), 1),
            },
        };
        var level = Math.Clamp(Level, 0, 1);
        if (level > 0) context.FillRectangle(fill, new Rect(0, 0, width * level, BarHeight), 3);

        // The "too loud" box at the end.
        context.FillRectangle(IsClipping ? ClipOnBrush : ClipOffBrush, new Rect(width + 4, 0, ClipBoxWidth, BarHeight), 3);

        // The scale: a tick and a number for each mark.
        foreach (var decibels in Marks)
        {
            var x = Math.Round((decibels - AudioLevel.FloorDecibels) / -AudioLevel.FloorDecibels * width) + 0.5;
            context.DrawLine(TickPen, new Point(x, BarHeight + 1), new Point(x, BarHeight + 4));
            var label = new FormattedText(decibels.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Typeface.Default, 9, LabelBrush);
            var left = Math.Clamp(x - label.Width / 2, 0, width - label.Width);
            context.DrawText(label, new Point(left, BarHeight + 4));
        }
    }
}
