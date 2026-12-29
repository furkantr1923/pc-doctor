using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;

namespace PcDoctor.App.Controls;

public abstract class OneWay : IValueConverter
{
    public abstract object? Convert(object? value, object? parameter);
    object? IValueConverter.Convert(object? value, Type t, object? p, CultureInfo c) => Convert(value, p);
    object IValueConverter.ConvertBack(object? value, Type t, object? p, CultureInfo c) => Binding.DoNothing;
}

/// <summary>Doluysa/doğruysa görünür. Parametre "ters" ise tam tersi.</summary>
public sealed class ShowIf : OneWay
{
    public override object Convert(object? value, object? parameter)
    {
        var on = value switch { null => false, bool b => b, string s => s.Length > 0, int i => i != 0, ICollection c => c.Count > 0, _ => true };
        if (parameter as string == "ters") on = !on;
        return on ? Visibility.Visible : Visibility.Collapsed;
    }
}

public sealed class SeverityBrush : OneWay
{
    public static string Key(Severity s) => s switch { Severity.Normal => "Brush.Good", Severity.Information => "Brush.Info", Severity.Warning => "Brush.Warn", _ => "Brush.Bad" };
    public override object? Convert(object? value, object? parameter) => value switch
    {
        Severity s => Application.Current.TryFindResource(Key(s)),
        RiskLevel r => Application.Current.TryFindResource(r switch { RiskLevel.None or RiskLevel.Low => "Brush.Good", RiskLevel.Medium => "Brush.Warn", _ => "Brush.Bad" }),
        _ => Application.Current.TryFindResource("Brush.Muted"),
    };
}
public sealed class SeverityIcon : OneWay
{
    public override object? Convert(object? value, object? parameter) => value is Severity s ? s switch { Severity.Normal => "Success", Severity.Information => "Info", Severity.Warning => "Warning", _ => "Critical" } : null;
}
public sealed class LabelOf : OneWay
{
    public override object? Convert(object? value, object? parameter) => value switch { Severity s => s.Label(), RiskLevel r => r.Label(), HealthCategory c => c.Label(), _ => value?.ToString() };
}
public sealed class BytesText : OneWay { public override object? Convert(object? value, object? parameter) => value is null ? "—" : Tr.Bytes(System.Convert.ToDouble(value)); }
public sealed class DateText : OneWay { public override object? Convert(object? value, object? parameter) => value is DateTime d ? parameter as string == "saat" ? Tr.DateTime(d) : Tr.Date(d) : "—"; }
public sealed class BrushOf : OneWay { public override object? Convert(object? value, object? parameter) => value is string key ? Application.Current.TryFindResource(key) : null; }

/// <summary>Kaydırılabilir tablo sona geldiğinde tekerleği sayfaya devreder; sayfa takılı kalmaz.</summary>
public static class Wheel
{
    public static readonly DependencyProperty PassThroughProperty = DependencyProperty.RegisterAttached("PassThrough", typeof(bool), typeof(Wheel), new PropertyMetadata(false, (d, e) =>
    {
        if (d is UIElement u && (bool)e.NewValue) u.PreviewMouseWheel += OnWheel;
    }));
    public static bool GetPassThrough(DependencyObject d) => (bool)d.GetValue(PassThroughProperty);
    public static void SetPassThrough(DependencyObject d, bool v) => d.SetValue(PassThroughProperty, v);

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || Find(sender as DependencyObject) is not { } sv) return;
        var stuck = sv.ScrollableHeight <= 0 || (e.Delta > 0 ? sv.VerticalOffset <= 0 : sv.VerticalOffset >= sv.ScrollableHeight);
        if (!stuck || VisualTreeHelper.GetParent((DependencyObject)sender) is not UIElement parent) return;
        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
    }
    private static ScrollViewer? Find(DependencyObject? d)
    {
        if (d is null or ScrollViewer) return d as ScrollViewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) if (Find(VisualTreeHelper.GetChild(d, i)) is { } s) return s;
        return null;
    }
}

/// <summary>Tarama yapılmış ve liste boşsa "sorun yok" metnini göster.</summary>
public sealed class Quiet : IMultiValueConverter
{
    public static readonly Quiet Instance = new();
    public object Convert(object[] v, Type t, object? p, CultureInfo c) => v is [true, 0] ? Visibility.Visible : Visibility.Collapsed;
    public object[] ConvertBack(object value, Type[] t, object? p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class Not : OneWay { public static readonly Not Instance = new(); public override object Convert(object? value, object? parameter) => value is not true; }
public sealed class Same : IMultiValueConverter
{
    public static readonly Same Instance = new();
    public object Convert(object[] v, Type t, object? p, CultureInfo c) => v.Length == 2 && ReferenceEquals(v[0], v[1]);
    public object[] ConvertBack(object value, Type[] t, object? p, CultureInfo c) => [Binding.DoNothing, Binding.DoNothing];
}
