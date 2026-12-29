using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record DriverEntry(string Device, string Manufacturer, string Provider, string Version, DateTime? Date, string Class, bool? Signed, string Status, Severity Severity, string? Inf);
public sealed record OfficialLink(string Title, string Url);

public sealed class DriverService(ElevationService elevation)
{
    public static readonly OfficialLink[] Links =
    [
        new("NVIDIA Sürücüleri", "https://www.nvidia.com/tr-tr/drivers/"),
        new("Intel Sürücü ve Destek", "https://www.intel.com.tr/content/www/tr/tr/support/detect.html"),
        new("AMD Sürücüleri", "https://www.amd.com/en/support/download/drivers.html"),
        new("Microsoft Update Kataloğu", "https://www.catalog.update.microsoft.com/"),
    ];

    public static Task<(List<DriverEntry> Items, string? Error)> ListAsync() => Task.Run(() =>
    {
        var problems = Wmi.Query(Wmi.Cim, "SELECT DeviceID, Name, Manufacturer, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0", 60);
        var codes = problems.Rows.Where(r => r.Str("DeviceID") is not null).DistinctBy(r => r.Str("DeviceID")).ToDictionary(r => r.Str("DeviceID")!, r => r, StringComparer.OrdinalIgnoreCase);
        var signed = Wmi.Query(Wmi.Cim, "SELECT DeviceID, DeviceName, Manufacturer, DriverProviderName, DriverVersion, DriverDate, DeviceClass, IsSigned, InfName FROM Win32_PnPSignedDriver", 90);
        var list = new List<DriverEntry>();
        foreach (var r in signed.Rows)
        {
            if (r.Str("DeviceName") is not { } name) continue;
            var code = codes.Remove(r.Str("DeviceID") ?? "", out var p) ? (int)(p.Num("ConfigManagerErrorCode") ?? 0) : 0;
            var (severity, text) = Describe(code);
            list.Add(new DriverEntry(name, r.Str("Manufacturer") ?? "—", r.Str("DriverProviderName") ?? "—", r.Str("DriverVersion") ?? "—", r.Date("DriverDate"),
                r.Str("DeviceClass") ?? "—", r.Flag("IsSigned"), text, severity, r.Str("InfName")));
        }
        // Sürücüsü hiç yüklenmemiş aygıtlar yalnızca sorun listesinde bulunur.
        foreach (var p in codes.Values)
        {
            var (severity, text) = Describe((int)(p.Num("ConfigManagerErrorCode") ?? 0));
            list.Add(new DriverEntry(p.Str("Name") ?? "Bilinmeyen aygıt", p.Str("Manufacturer") ?? "—", "—", "—", null, p.Str("PNPClass") ?? "—", null, text, severity, null));
        }
        return (list.OrderByDescending(d => d.Severity).ThenBy(d => d.Class, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Device, StringComparer.CurrentCultureIgnoreCase).ToList(), signed.Error ?? problems.Error);
    });

    /// <summary>Aygıt Yöneticisi hata kodları (Microsoft belgelerindeki anlamlarıyla).</summary>
    public static (Severity Severity, string Text) Describe(int code) => code switch
    {
        0 => (Severity.Normal, "Düzgün çalışıyor"),
        1 => (Severity.Warning, "Doğru yapılandırılmamış (Kod 1)"),
        3 => (Severity.Warning, "Sürücü bozulmuş olabilir (Kod 3)"),
        10 => (Severity.Critical, "Aygıt başlatılamıyor (Kod 10)"),
        12 => (Severity.Warning, "Yeterli boş kaynak yok (Kod 12)"),
        14 => (Severity.Warning, "Yeniden başlatma gerekiyor (Kod 14)"),
        18 => (Severity.Warning, "Sürücü yeniden yüklenmeli (Kod 18)"),
        22 => (Severity.Information, "Kullanıcı tarafından devre dışı bırakılmış (Kod 22)"),
        24 => (Severity.Information, "Aygıt takılı değil (Kod 24)"),
        28 => (Severity.Critical, "Sürücü yüklü değil (Kod 28)"),
        31 => (Severity.Warning, "Sürücü yüklenemiyor (Kod 31)"),
        32 => (Severity.Warning, "Sürücü hizmeti kapalı (Kod 32)"),
        37 or 39 => (Severity.Critical, $"Sürücü yüklenemedi ya da bozuk (Kod {code})"),
        43 => (Severity.Critical, "Aygıt sorun bildirdiği için durduruldu (Kod 43)"),
        45 => (Severity.Information, "Aygıt şu an bağlı değil (Kod 45)"),
        48 => (Severity.Critical, "Sürücü güvenlik nedeniyle engellendi (Kod 48)"),
        52 => (Severity.Critical, "Sürücü imzası doğrulanamıyor (Kod 52)"),
        _ => (Severity.Warning, $"Aygıt sorun bildiriyor (Kod {code})"),
    };

    public Task<AdminResult> BackupAsync(string folder, IProgress<string>? progress, CancellationToken ct) =>
        elevation.RunAsync(AdminTask.DriverBackup, new Dictionary<string, string> { ["folder"] = folder }, progress, ct);

    public Task<AdminResult> RestoreAsync(string folder, IProgress<string>? progress, CancellationToken ct) =>
        elevation.RunAsync(AdminTask.DriverRestore, new Dictionary<string, string> { ["folder"] = folder }, progress, ct);
}
