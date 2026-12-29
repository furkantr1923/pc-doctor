using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PcDoctor.Core.Common;

namespace PcDoctor.App.Controls;

/// <summary>Grafikte bir çizgi. Ölçülemeyen noktalar null'dır ve çizgide boşluk bırakır.</summary>
public sealed record TraceSeries(string Name, string BrushKey, IReadOnlyList<double?> Values, string Unit);

/// <summary>
/// Hasta monitörü görünümlü canlı çizgi grafik. Tek bir geometri çizer, görsel ağaç oluşturmaz; bu yüzden
/// saniyede bir yenilenmesi işlemciyi yormaz. Fareyle üzerine gelince değer okunur.
/// </summary>
public sealed class TraceChart : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(nameof(Series), typeof(IReadOnlyList<TraceSeries>), typeof(TraceChart), new FrameworkPropertyMetadata(null, Render));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(TraceChart), new FrameworkPropertyMetadata(100.0, Render));
    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(nameof(Capacity), typeof(int), typeof(TraceChart), new FrameworkPropertyMetadata(60, Render));
    public static readonly DependencyProperty ShowAxisProperty = DependencyProperty.Register(nameof(ShowAxis), typeof(bool), typeof(TraceChart), new FrameworkPropertyMetadata(false, Render));
    public static readonly DependencyProperty SecondsPerPointProperty = DependencyProperty.Register(nameof(SecondsPerPoint), typeof(double), typeof(TraceChart), new FrameworkPropertyMetadata(1.0, Render));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(TraceChart), new FrameworkPropertyMetadata(Brushes.DimGray, Render));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(TraceChart), new FrameworkPropertyMetadata(Brushes.Gray, Render));

    public IReadOnlyList<TraceSeries>? Series { get => (IReadOnlyList<TraceSeries>?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    /// <summary>Yatay eksende kaç nokta için yer ayrıldığı. Veri azken çizgi sağdan başlar.</summary>
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }
    public bool ShowAxis { get => (bool)GetValue(ShowAxisProperty); set => SetValue(ShowAxisProperty, value); }
    public double SecondsPerPoint { get => (double)GetValue(SecondsPerPointProperty); set => SetValue(SecondsPerPointProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    private double? _hover;

    protected override void OnMouseMove(MouseEventArgs e) { _hover = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; InvalidateVisual(); }

    private Brush Find(string key) => TryFindResource(key) as Brush ?? Brushes.White;

    private FormattedText Text(string s, Brush b, double size = 11) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface((FontFamily)(TryFindResource("Font.Readout") ?? SystemFonts.MessageFontFamily), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // fare olayları için
        var left = ShowAxis ? 34.0 : 0;
        var bottom = ShowAxis ? h - 18 : h;
        var top = 4.0;
        var plotW = w - left - 6;
        var grid = new Pen(GridBrush, 1);
        grid.Freeze();
        if (ShowAxis)
        {
            for (var i = 0; i <= 4; i++)
            {
                var y = Math.Round(top + (bottom - top) * i / 4) + 0.5;
                dc.DrawLine(grid, new Point(left, y), new Point(w - 6, y));
                var t = Text((Maximum * (4 - i) / 4).ToString("0"), LabelBrush);
                dc.DrawText(t, new Point(left - t.Width - 7, y - t.Height / 2));
            }
            var span = Text(Tr.Duration(TimeSpan.FromSeconds((Capacity - 1) * SecondsPerPoint)) + " önce", LabelBrush);
            dc.DrawText(span, new Point(left, bottom + 3));
            var now = Text("şimdi", LabelBrush);
            dc.DrawText(now, new Point(w - 6 - now.Width, bottom + 3));
        }
        else dc.DrawLine(grid, new Point(0, h - 0.5), new Point(w, h - 0.5));

        var series = Series;
        if (series is null) return;
        var step = plotW / Math.Max(1, Capacity - 1);
        double X(int index, int count) => left + plotW - (count - 1 - index) * step;
        double Y(double v) => bottom - 1 - Math.Clamp(v / Maximum, 0, 1) * (bottom - top - 2);

        foreach (var s in series)
        {
            var brush = Find(s.BrushKey);
            var n = s.Values.Count;
            if (n == 0) continue;
            var start = Math.Max(0, n - Capacity);
            var geometry = new StreamGeometry();
            Point? last = null;
            using (var g = geometry.Open())
            {
                var open = false;
                for (var i = start; i < n; i++)
                {
                    if (s.Values[i] is not { } v) { open = false; continue; }
                    var p = new Point(X(i, n), Y(v));
                    if (open) g.LineTo(p, true, true); else { g.BeginFigure(p, false, false); open = true; }
                    if (i == n - 1) last = p;
                }
            }
            geometry.Freeze();
            var pen = new Pen(brush, 1.75) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geometry);
            if (last is { } end) dc.DrawEllipse(brush, null, end, 3, 3); // monitördeki ışık noktası
        }

        if (_hover is { } hx && series.Count > 0) DrawHover(dc, hx, series, left, top, bottom, step, plotW, Y);
    }

    private void DrawHover(DrawingContext dc, double hx, IReadOnlyList<TraceSeries> series, double left, double top, double bottom, double step, double plotW, Func<double, double> y)
    {
        var back = (int)Math.Round((left + plotW - hx) / step);
        if (back < 0) back = 0;
        var x = left + plotW - back * step;
        var rows = new List<FormattedText>();
        foreach (var s in series)
        {
            var i = s.Values.Count - 1 - back;
            if (i < 0 || s.Values[i] is not { } v) continue;
            var b = Find(s.BrushKey);
            dc.DrawEllipse(Find("Brush.Panel"), new Pen(b, 2), new Point(x, y(v)), 4, 4);
            rows.Add(Text($"{s.Name}  {(s.Unit == "%" ? Tr.Percent(v) : Tr.Number(v) + " " + s.Unit)}", b, 12));
        }
        if (rows.Count == 0) return;
        dc.DrawLine(new Pen(LabelBrush, 1) { DashStyle = DashStyles.Dot }, new Point(x, top), new Point(x, bottom));
        rows.Insert(0, Text(back == 0 ? "şimdi" : Tr.Duration(TimeSpan.FromSeconds(back * SecondsPerPoint)) + " önce", LabelBrush, 11));
        var bw = rows.Max(r => r.Width) + 18;
        var bh = rows.Sum(r => r.Height) + 12;
        if (bh > ActualHeight) { rows.RemoveAt(0); bh = rows.Sum(r => r.Height) + 6; }
        var bx = x + 12 + bw > ActualWidth ? x - 12 - bw : x + 12;
        var by = Math.Clamp(top + 4, 0, Math.Max(0, ActualHeight - bh));
        dc.DrawRoundedRectangle(Find("Brush.CardHover"), new Pen(Find("Brush.Line"), 1), new Rect(bx, by, bw, bh), 6, 6);
        var ty = by + (bh - rows.Sum(r => r.Height)) / 2;
        foreach (var r in rows) { dc.DrawText(r, new Point(bx + 9, ty)); ty += r.Height; }
    }
}
