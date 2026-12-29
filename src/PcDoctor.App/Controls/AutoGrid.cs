using System.Windows;
using System.Windows.Controls;

namespace PcDoctor.App.Controls;

/// <summary>Genişliğe göre sütun sayısını kendisi seçen ızgara. Aynı satırdaki kartlar eşit yükseklikte olur.</summary>
public sealed class AutoGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(AutoGrid), new FrameworkPropertyMetadata(260.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(AutoGrid), new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(AutoGrid), new FrameworkPropertyMetadata(12, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private readonly List<double> _rows = [];

    private List<UIElement> Shown() => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
    private int Columns(double width, int count) => Math.Clamp((int)((width + Gap) / (MinItemWidth + Gap)), 1, Math.Max(1, Math.Min(MaxColumns, count)));

    protected override Size MeasureOverride(Size available)
    {
        var items = Shown();
        var width = double.IsInfinity(available.Width) ? MinItemWidth * Math.Max(1, items.Count) : available.Width;
        var columns = Columns(width, items.Count);
        var w = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        _rows.Clear();
        for (var i = 0; i < items.Count; i += columns)
        {
            double h = 0;
            foreach (var c in items.Skip(i).Take(columns)) { c.Measure(new Size(w, double.PositiveInfinity)); h = Math.Max(h, c.DesiredSize.Height); }
            _rows.Add(h);
        }
        return new Size(width, _rows.Sum() + Gap * Math.Max(0, _rows.Count - 1));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var items = Shown();
        var columns = Columns(final.Width, items.Count);
        var w = Math.Max(0, (final.Width - Gap * (columns - 1)) / columns);
        double y = 0;
        for (int i = 0, r = 0; i < items.Count; i += columns, r++)
        {
            var h = r < _rows.Count ? _rows[r] : 0;
            for (var c = 0; c < columns && i + c < items.Count; c++) items[i + c].Arrange(new Rect(c * (w + Gap), y, w, h));
            y += h + Gap;
        }
        return final;
    }
}
