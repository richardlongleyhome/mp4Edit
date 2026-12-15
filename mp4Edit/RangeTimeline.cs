using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace mp4Edit;

/// <summary>
/// A timeline with a playhead and two draggable markers for the start and end of the selection.
/// Click or drag elsewhere on it to move the playhead.
/// </summary>
public sealed class RangeTimeline : FrameworkElement
{
    private const double Pad = 12;
    private const double HitSlop = 8;
    private const double LabelHeight = 18;

    private static readonly Brush Track = Frozen(new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)));
    private static readonly Brush Selection = Frozen(new SolidColorBrush(Color.FromArgb(0x90, 0x0E, 0x7A, 0xD8)));
    private static readonly Brush Handle = Frozen(new SolidColorBrush(Color.FromRgb(0x4D, 0xA6, 0xFF)));
    private static readonly Brush LabelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)));
    private static readonly Pen PlayheadPen = Frozen(new Pen(Brushes.White, 2));

    private enum DragTarget { None, Start, End, Playhead }

    private double _duration, _start, _end, _position;
    private DragTarget _drag;

    /// <summary>The selection can't be made shorter than this.</summary>
    public double MinimumGap { get; set; } = 0.5;

    public double Duration
    {
        get => _duration;
        set { _duration = Math.Max(0, value); InvalidateVisual(); }
    }

    public double Start => _start;
    public double End => _end;

    public double Position
    {
        get => _position;
        set { _position = Math.Clamp(value, 0, _duration); InvalidateVisual(); }
    }

    /// <summary>Raised when the user drags a marker.</summary>
    public event EventHandler? RangeChanged;

    /// <summary>Raised when the user wants the video moved to a time (seconds).</summary>
    public event EventHandler<double>? SeekRequested;

    public void SetRange(double start, double end)
    {
        end = Math.Clamp(end, 0, _duration);
        start = Math.Clamp(start, 0, Math.Max(0, end - MinimumGap));
        _start = start;
        _end = Math.Max(end, Math.Min(_duration, start + MinimumGap));
        InvalidateVisual();
    }

    private Rect TrackRect => new(Pad, LabelHeight, Math.Max(1, ActualWidth - 2 * Pad), Math.Max(1, ActualHeight - LabelHeight - 4));

    private double ToX(double t) => TrackRect.X + (_duration > 0 ? t / _duration : 0) * TrackRect.Width;

    private double ToTime(double x) =>
        _duration <= 0 ? 0 : Math.Clamp((x - TrackRect.X) / TrackRect.Width * _duration, 0, _duration);

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent background so the whole area takes mouse clicks.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        var track = TrackRect;
        dc.DrawRoundedRectangle(Track, null, track, 4, 4);
        if (_duration <= 0) return;

        double xs = ToX(_start), xe = ToX(_end);
        dc.DrawRectangle(Selection, null, new Rect(xs, track.Y, Math.Max(0, xe - xs), track.Height));

        bool flashStart = _flashUntilStart > DateTime.UtcNow;
        bool flashEnd = _flashUntilEnd > DateTime.UtcNow;
        DrawHandle(dc, xs, track, flashStart);
        DrawHandle(dc, xe, track, flashEnd);
        DrawLabels(dc, xs, xe, flashStart, flashEnd);

        double xp = ToX(_position);
        dc.DrawLine(PlayheadPen, new Point(xp, track.Y - 4), new Point(xp, track.Bottom + 2));
    }

    private static void DrawHandle(DrawingContext dc, double x, Rect track, bool highlighted)
    {
        var brush = highlighted ? Brushes.White : Handle;
        double w = highlighted ? 6 : 4;
        dc.DrawRectangle(brush, null, new Rect(x - w / 2, track.Y, w, track.Height));
        // Small grip tab at the top of the marker.
        var tab = new StreamGeometry();
        using (var g = tab.Open())
        {
            g.BeginFigure(new Point(x - 6, track.Y), true, true);
            g.LineTo(new Point(x + 6, track.Y), true, false);
            g.LineTo(new Point(x, track.Y + 7), true, false);
        }
        tab.Freeze();
        dc.DrawGeometry(brush, null, tab);
    }

    /// <summary>
    /// The start time ends at its marker and the end time begins at its marker, so they never run into each
    /// other in between. Near the edges of the control they push each other apart instead of overlapping.
    /// </summary>
    private void DrawLabels(DrawingContext dc, double xs, double xe, bool flashStart, bool flashEnd)
    {
        const double gap = 3;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Label(double t, bool hi) => new(FormatTime(t), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                hi ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            11, hi ? Brushes.White : LabelBrush, dpi);

        var startText = Label(_start, flashStart);
        var endText = Label(_end, flashEnd);

        double startX = Math.Max(0, xs - gap - startText.Width);
        double endX = Math.Min(Math.Max(0, ActualWidth - endText.Width), xe + gap);

        if (startX + startText.Width + 2 * gap > endX)
        {
            // Squeezed against an edge: keep whichever label is pinned there and move the other one.
            if (startX <= 0) endX = startX + startText.Width + 2 * gap;
            else startX = Math.Max(0, endX - 2 * gap - startText.Width);
        }

        dc.DrawText(startText, new Point(startX, 1));
        dc.DrawText(endText, new Point(endX, 1));
    }

    private DateTime _flashUntilStart, _flashUntilEnd;
    private System.Windows.Threading.DispatcherTimer? _flashTimer;

    /// <summary>Briefly highlights a marker, so a change made from a button or key can be seen.</summary>
    public void Flash(bool start, bool end)
    {
        var until = DateTime.UtcNow.AddMilliseconds(700);
        if (start) _flashUntilStart = until;
        if (end) _flashUntilEnd = until;
        InvalidateVisual();

        _flashTimer ??= CreateFlashTimer();
        _flashTimer.Stop();
        _flashTimer.Start();
    }

    private System.Windows.Threading.DispatcherTimer CreateFlashTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(720) };
        timer.Tick += (_, _) => { timer.Stop(); InvalidateVisual(); };
        return timer;
    }

    private DragTarget HitTestMarker(double x)
    {
        double ds = Math.Abs(x - ToX(_start)), de = Math.Abs(x - ToX(_end));
        if (Math.Min(ds, de) > HitSlop) return DragTarget.None;
        return de <= ds ? DragTarget.End : DragTarget.Start;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_duration <= 0) return;

        double x = e.GetPosition(this).X;
        _drag = HitTestMarker(x);
        if (_drag == DragTarget.None)
        {
            _drag = DragTarget.Playhead;
            SeekRequested?.Invoke(this, ToTime(x));
        }
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        double x = e.GetPosition(this).X;

        if (_drag == DragTarget.None)
        {
            Cursor = _duration > 0 && HitTestMarker(x) != DragTarget.None ? Cursors.SizeWE : Cursors.Arrow;
            return;
        }

        double t = ToTime(x);
        switch (_drag)
        {
            case DragTarget.Start:
                _start = Math.Clamp(t, 0, Math.Max(0, _end - MinimumGap));
                RangeChanged?.Invoke(this, EventArgs.Empty);
                SeekRequested?.Invoke(this, _start);
                break;
            case DragTarget.End:
                _end = Math.Clamp(t, Math.Min(_duration, _start + MinimumGap), _duration);
                RangeChanged?.Invoke(this, EventArgs.Empty);
                SeekRequested?.Invoke(this, _end);
                break;
            case DragTarget.Playhead:
                SeekRequested?.Invoke(this, t);
                break;
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _drag = DragTarget.None;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _drag = DragTarget.None;
    }

    public static string FormatTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1
            ? ts.ToString(@"h\:mm\:ss\.ff", CultureInfo.InvariantCulture)
            : ts.ToString(@"mm\:ss\.ff", CultureInfo.InvariantCulture);
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
