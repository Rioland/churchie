using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Churchie.Core.Audio;

namespace Churchie.App.Controls;

/// <summary>
/// The sound track on the Record tab, laid out like a sound editor: a time ruler along the
/// top, and the recording's waveform below it, growing to the right while it records.
/// Each column is drawn dark blue up to the loudest moment and lighter blue up to the average
/// loudness; moments so loud they distort are drawn red. A line marks where playing is
/// (or will start); clicking or dragging on the track moves it there.
/// </summary>
public sealed class WaveformView : Control
{
    public static readonly StyledProperty<Waveform?> WaveformProperty =
        AvaloniaProperty.Register<WaveformView, Waveform?>(nameof(Waveform));

    public static readonly StyledProperty<TimeSpan> LengthProperty =
        AvaloniaProperty.Register<WaveformView, TimeSpan>(nameof(Length), TimeSpan.FromMinutes(1));

    public static readonly StyledProperty<TimeSpan> PositionProperty =
        AvaloniaProperty.Register<WaveformView, TimeSpan>(nameof(Position));

    public static readonly StyledProperty<bool> ShowPositionProperty =
        AvaloniaProperty.Register<WaveformView, bool>(nameof(ShowPosition));

    public static readonly StyledProperty<bool> IsRecordingProperty =
        AvaloniaProperty.Register<WaveformView, bool>(nameof(IsRecording));

    public static readonly StyledProperty<int> VersionProperty =
        AvaloniaProperty.Register<WaveformView, int>(nameof(Version));

    public static readonly StyledProperty<ICommand?> SeekCommandProperty =
        AvaloniaProperty.Register<WaveformView, ICommand?>(nameof(SeekCommand));

    /// <summary>The sound to draw. Null draws an empty track.</summary>
    public Waveform? Waveform
    {
        get => GetValue(WaveformProperty);
        set => SetValue(WaveformProperty, value);
    }

    /// <summary>How much time the whole width of the track shows.</summary>
    public TimeSpan Length
    {
        get => GetValue(LengthProperty);
        set => SetValue(LengthProperty, value);
    }

    /// <summary>Where the line is: the playing position, or where playing will start.</summary>
    public TimeSpan Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public bool ShowPosition
    {
        get => GetValue(ShowPositionProperty);
        set => SetValue(ShowPositionProperty, value);
    }

    /// <summary>While recording, the line is red and marks the newest sound.</summary>
    public bool IsRecording
    {
        get => GetValue(IsRecordingProperty);
        set => SetValue(IsRecordingProperty, value);
    }

    /// <summary>Goes up while recording, so the growing waveform is drawn again.</summary>
    public int Version
    {
        get => GetValue(VersionProperty);
        set => SetValue(VersionProperty, value);
    }

    /// <summary>Called with the time (a <see cref="TimeSpan"/>) under the mouse when the track is clicked or dragged.</summary>
    public ICommand? SeekCommand
    {
        get => GetValue(SeekCommandProperty);
        set => SetValue(SeekCommandProperty, value);
    }

    private const double RulerHeight = 22;

    // Colours: a calm dark track, blue sound, red for distortion — easy to read in a dim church.
    private static readonly IBrush TrackBrush = new SolidColorBrush(Color.Parse("#11131C"));
    private static readonly IBrush RulerBrush = new SolidColorBrush(Color.Parse("#1A1D29"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#8B93B5"));
    private static readonly IPen TickPen = new Pen(new SolidColorBrush(Color.Parse("#4A5070")), 1);
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#1E2232")), 1);
    private static readonly IPen CentrePen = new Pen(new SolidColorBrush(Color.Parse("#2C3150")), 1);
    private static readonly IPen PeakPen = new Pen(new SolidColorBrush(Color.Parse("#4F63F0")), 1);
    private static readonly IPen RmsPen = new Pen(new SolidColorBrush(Color.Parse("#8E9DFF")), 1);
    private static readonly IPen ClipPen = new Pen(new SolidColorBrush(Color.Parse("#E5484D")), 1);
    private static readonly IPen PlayLinePen = new Pen(Brushes.White, 1.5);
    private static readonly IPen RecordLinePen = new Pen(new SolidColorBrush(Color.Parse("#E5484D")), 1.5);
    private static readonly IBrush PlayMarkBrush = new SolidColorBrush(Color.Parse("#3DD68C"));
    private static readonly IBrush RecordMarkBrush = new SolidColorBrush(Color.Parse("#E5484D"));

    static WaveformView()
    {
        // Any of these changing means the picture must be drawn again.
        AffectsRender<WaveformView>(WaveformProperty, LengthProperty, PositionProperty, ShowPositionProperty,
            IsRecordingProperty, VersionProperty);
    }

    public WaveformView()
    {
        Cursor = new Cursor(StandardCursorType.Ibeam); // "click to put the playing position here", like a text cursor
        ClipToBounds = true;
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 2 || height < RulerHeight + 4) return;

        var length = Length > TimeSpan.Zero ? Length : TimeSpan.FromMinutes(1);
        var track = new Rect(0, RulerHeight, width, height - RulerHeight);
        context.FillRectangle(TrackBrush, track);
        context.FillRectangle(RulerBrush, new Rect(0, 0, width, RulerHeight));

        DrawRuler(context, width, height, length);

        // The middle line: silence.
        var middle = track.Top + track.Height / 2;
        context.DrawLine(CentrePen, new Point(0, middle), new Point(width, middle));

        DrawWave(context, track, middle, length);
        DrawPosition(context, width, height, length);
    }

    private void DrawRuler(DrawingContext context, double width, double height, TimeSpan length)
    {
        var step = TimeRuler.Step(length, width);
        var pixelsPerSecond = width / length.TotalSeconds;
        var minor = step.TotalSeconds / 5; // small ticks between the labels

        for (var seconds = 0.0; seconds <= length.TotalSeconds + 0.001; seconds += minor)
        {
            var x = Math.Round(seconds * pixelsPerSecond) + 0.5; // half a pixel: crisp one-pixel lines
            var labelled = Math.Abs(seconds / step.TotalSeconds - Math.Round(seconds / step.TotalSeconds)) < 0.001;
            if (labelled)
            {
                context.DrawLine(TickPen, new Point(x, RulerHeight - 9), new Point(x, RulerHeight));
                context.DrawLine(GridPen, new Point(x, RulerHeight), new Point(x, height)); // faint line down the track
                var label = new FormattedText(TimeRuler.Label(TimeSpan.FromSeconds(seconds)), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, Typeface.Default, 11, LabelBrush);
                if (x + 3 + label.Width < width) context.DrawText(label, new Point(x + 3, 3));
            }
            else
            {
                context.DrawLine(TickPen, new Point(x, RulerHeight - 4), new Point(x, RulerHeight));
            }
        }
        context.DrawLine(TickPen, new Point(0, RulerHeight - 0.5), new Point(width, RulerHeight - 0.5));
    }

    private void DrawWave(DrawingContext context, Rect track, double middle, TimeSpan length)
    {
        if (Waveform is not { } waveform) return;

        var columns = waveform.Columns((int)track.Width, length);
        if (columns.Length == 0) return;

        // One drawing for each colour (rather than a line at a time): much quicker for a long recording.
        var half = track.Height / 2 - 2;
        var peaks = new StreamGeometry();
        var averages = new StreamGeometry();
        var clipped = new StreamGeometry();
        using (var peakLines = peaks.Open())
        using (var averageLines = averages.Open())
        using (var clipLines = clipped.Open())
        {
            for (var i = 0; i < columns.Length; i++)
            {
                var x = i + 0.5;
                var peak = Math.Max(0.5, columns[i].Peak * half); // at least a hair, so quiet sound still shows
                var lines = columns[i].Peak >= 0.99f ? clipLines : peakLines;
                lines.BeginFigure(new Point(x, middle - peak), false);
                lines.LineTo(new Point(x, middle + peak));

                var average = columns[i].Rms * half;
                if (average < 0.5) continue;
                averageLines.BeginFigure(new Point(x, middle - average), false);
                averageLines.LineTo(new Point(x, middle + average));
            }
        }
        context.DrawGeometry(null, PeakPen, peaks);
        context.DrawGeometry(null, ClipPen, clipped);
        context.DrawGeometry(null, RmsPen, averages);
    }

    private void DrawPosition(DrawingContext context, double width, double height, TimeSpan length)
    {
        if (!ShowPosition) return;

        var x = Math.Clamp(Position.TotalSeconds / length.TotalSeconds * width, 0, width - 1);
        context.DrawLine(IsRecording ? RecordLinePen : PlayLinePen, new Point(x, RulerHeight), new Point(x, height));

        // A small triangle in the ruler, pointing at the line.
        var mark = new StreamGeometry();
        using (var g = mark.Open())
        {
            g.BeginFigure(new Point(x - 6, 2), true);
            g.LineTo(new Point(x + 6, 2));
            g.LineTo(new Point(x, RulerHeight - 2));
            g.EndFigure(true);
        }
        context.DrawGeometry(IsRecording ? RecordMarkBrush : PlayMarkBrush, null, mark);
    }

    // ---- Clicking and dragging on the track moves the playing position ----

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this); // keep getting moves while the button is down, even outside the track
        SeekTo(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            SeekTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    private void SeekTo(double x)
    {
        if (Bounds.Width <= 0 || Waveform is not { } waveform) return;
        var length = Length > TimeSpan.Zero ? Length : TimeSpan.FromMinutes(1);
        var time = TimeSpan.FromSeconds(Math.Clamp(x / Bounds.Width, 0, 1) * length.TotalSeconds);
        if (time > waveform.Duration) time = waveform.Duration; // nothing to play past the end
        if (SeekCommand?.CanExecute(time) == true) SeekCommand.Execute(time);
    }
}
