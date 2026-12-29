using System.Globalization;
using PcDoctor.Core.Models;

namespace PcDoctor.Core.Common;

/// <summary>Türkçe biçimlendirme yardımcıları.</summary>
public static class Tr
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Bytes(double bytes)
    {
        if (!double.IsFinite(bytes)) return Reading.UnsupportedText;
        var negative = bytes < 0;
        var value = Math.Abs(bytes);
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1) { value /= 1024; unit++; }
        var format = unit == 0 || value >= 100 ? "N0" : value >= 10 ? "N1" : "N2";
        return (negative ? "-" : "") + value.ToString(format, Culture) + " " + Units[unit];
    }

    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/sn";

    public static string Percent(double value, int decimals = 0) => "%" + value.ToString("N" + decimals, Culture);

    public static string Number(double value, int decimals = 0) => value.ToString("N" + decimals, Culture);

    public static string Date(DateTime value) => value.ToString("dd.MM.yyyy", Culture);

    public static string DateTime(DateTime value) => value.ToString("dd.MM.yyyy HH:mm", Culture);

    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalDays >= 1) return $"{(int)span.TotalDays} gün {span.Hours} sa";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours} sa {span.Minutes} dk";
        if (span.TotalMinutes >= 1) return $"{(int)span.TotalMinutes} dk {span.Seconds} sn";
        return $"{(int)span.TotalSeconds} sn";
    }

    public static string Label(this Severity s) => s switch
    {
        Severity.Normal => "Normal",
        Severity.Information => "Bilgi",
        Severity.Warning => "Uyarı",
        _ => "Kritik",
    };

    public static string Label(this RiskLevel r) => r switch
    {
        RiskLevel.None => "Risksiz",
        RiskLevel.Low => "Düşük risk",
        RiskLevel.Medium => "Orta risk",
        _ => "Yüksek risk",
    };

    public static string Label(this HealthCategory c) => c switch
    {
        HealthCategory.System => "Sistem",
        HealthCategory.Storage => "Depolama",
        HealthCategory.Memory => "Bellek",
        HealthCategory.Security => "Güvenlik",
        HealthCategory.Drivers => "Sürücüler",
        HealthCategory.Startup => "Başlangıç",
        _ => "Ağ",
    };
}
