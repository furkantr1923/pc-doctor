using System.Collections.Concurrent;
using System.Management;

namespace PcDoctor.Windows.Interop;

public sealed class WmiRow(Dictionary<string, object?> values)
{
    public string? Str(string name) => values.GetValueOrDefault(name) is { } v ? v.ToString()?.Trim() is { Length: > 0 } s ? s : null : null;
    public long? Num(string name)
    {
        try { return values.GetValueOrDefault(name) is { } v and not Array ? Convert.ToInt64(v) : null; }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return null; }
    }
    public bool? Flag(string name) => values.GetValueOrDefault(name) is bool b ? b : null;
    public string[] List(string name) => values.GetValueOrDefault(name) is Array a ? a.Cast<object?>().Select(x => x?.ToString() ?? "").ToArray() : [];
    public DateTime? Date(string name)
    {
        if (values.GetValueOrDefault(name) is DateTime d) return d;
        try { return Str(name) is { } s ? ManagementDateTimeConverter.ToDateTime(s) : null; }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { return null; }
    }
}

public sealed record WmiResult(IReadOnlyList<WmiRow> Rows, string? Error)
{
    public bool Ok => Error is null;
    public WmiRow? First => Rows.Count > 0 ? Rows[0] : null;
}

/// <summary>
/// WMI/CIM sorguları. Hiçbir zaman istisna fırlatmaz: hizmet kapalıysa ya da sınıf yoksa boş sonuç ve hata metni döner.
/// Sorgular yalnızca sabit metinlerden oluşur, kullanıcı girdisi eklenmez.
/// </summary>
public static class Wmi
{
    public const string Cim = @"root\cimv2", Storage = @"root\Microsoft\Windows\Storage", Defender = @"root\Microsoft\Windows\Defender",
        SecurityCenter = @"root\SecurityCenter2", Hardware = @"root\wmi";

    /// <summary>Altyapı hiç yoksa (ör. bozuk WMI) her sorguda zaman kaybetmemek için hatırlanır.</summary>
    private static string? _fatal;
    private static readonly ConcurrentDictionary<string, string> MissingNamespaces = new();

    public static WmiResult Query(string scope, string wql, int timeoutSeconds = 20)
    {
        if (_fatal is { } f) return new([], f);
        if (MissingNamespaces.TryGetValue(scope, out var missing)) return new([], missing);
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql),
                new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(timeoutSeconds), ReturnImmediately = true, Rewindable = false });
            using var results = searcher.Get();
            var rows = new List<WmiRow>();
            foreach (var item in results)
                using (item)
                {
                    var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in item.Properties) values[p.Name] = p.Value;
                    rows.Add(new WmiRow(values));
                }
            return new(rows, null);
        }
        catch (ManagementException ex)
        {
            if (ex.ErrorCode == ManagementStatus.InvalidNamespace) MissingNamespaces[scope] = ex.Message;
            return new([], ex.ErrorCode == ManagementStatus.AccessDenied ? "Yönetici izni gerekiyor" : ex.Message.Trim());
        }
        catch (Exception ex) when (ex is TypeInitializationException or DllNotFoundException or PlatformNotSupportedException or EntryPointNotFoundException or BadImageFormatException)
        {
            return new([], _fatal = "WMI altyapısı bu sistemde kullanılamıyor");
        }
        catch (Exception ex) { return new([], ex.Message.Trim()); }
    }

    public static Task<WmiResult> QueryAsync(string scope, string wql, int timeoutSeconds = 20) => Task.Run(() => Query(scope, wql, timeoutSeconds));
}
