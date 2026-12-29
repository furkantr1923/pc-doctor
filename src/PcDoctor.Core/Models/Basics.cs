namespace PcDoctor.Core.Models;

/// <summary>Tanılama bulgularının önem derecesi.</summary>
public enum Severity { Normal, Information, Warning, Critical }

/// <summary>Bir işlemin sisteme etkisi açısından risk düzeyi.</summary>
public enum RiskLevel { None, Low, Medium, High }

/// <summary>Bir değerin nereden geldiği. Arayüz ölçüm ile tahmini her zaman ayırır.</summary>
public enum ReadingKind { Unsupported, Measured, Estimated }

/// <summary>
/// Tek bir sensör ya da sayaç okuması. Değer yoksa sıfır değil "Desteklenmiyor" gösterilir;
/// uygulamanın hiçbir yerinde uydurma değer üretilmez.
/// </summary>
public readonly record struct Reading(double? Value, ReadingKind Kind, string? Source = null)
{
    public const string UnsupportedText = "Desteklenmiyor";

    public static Reading Unsupported(string? why = null) => new(null, ReadingKind.Unsupported, why);
    public static Reading Measured(double value, string? source = null) =>
        double.IsFinite(value) ? new(value, ReadingKind.Measured, source) : Unsupported(source);
    public static Reading Estimated(double value, string? source = null) =>
        double.IsFinite(value) ? new(value, ReadingKind.Estimated, source) : Unsupported(source);

    public bool HasValue => Value.HasValue;

    public string Format(string unit, int decimals = 0)
    {
        if (Value is not { } v) return UnsupportedText;
        var text = v.ToString("N" + decimals, Common.Tr.Culture);
        var full = unit == "%" ? "%" + text : text + " " + unit;
        return Kind == ReadingKind.Estimated ? "≈ " + full : full;
    }
}

/// <summary>Tanılama sonucunda kullanıcıya gösterilen tek bir bulgu. Denetlenemeyen (Checked = false) bulgu puanı etkilemez.</summary>
public sealed record Finding(
    string Id,
    HealthCategory Category,
    string Title,
    string Detail,
    Severity Severity,
    string? Recommendation = null,
    string? ActionKey = null,
    string? ActionLabel = null,
    bool Checked = true);

public enum HealthCategory { System, Storage, Memory, Security, Drivers, Startup, Network }

public sealed record KeyValue(string Key, string Value);

/// <summary>Hata fırlatmadan başarısızlık bildirebilen işlem sonucu.</summary>
public sealed record OperationResult(bool Success, string Message, bool Cancelled = false)
{
    public static OperationResult Ok(string message) => new(true, message);
    public static OperationResult Fail(string message) => new(false, message);
    public static OperationResult Cancel(string message = "İşlem iptal edildi.") => new(false, message, true);
}
