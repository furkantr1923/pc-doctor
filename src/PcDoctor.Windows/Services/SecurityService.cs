using Microsoft.Win32;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record DefenderStatus(bool Available, bool? Enabled, bool? RealTime, bool? Behavior, bool? Download, bool? NetworkInspection, bool? TamperProtection,
    DateTime? SignatureDate, string? SignatureVersion, DateTime? LastQuickScan, DateTime? LastFullScan, string? Mode, string? Error);
public sealed record ThreatEntry(string Name, string Severity, bool Active, DateTime? Detected, string Resource);
public sealed record SecurityCheck(string Title, string State, Severity Severity, string Explanation, string? SettingsUri = null);
public sealed record SecurityOverview(DefenderStatus Defender, IReadOnlyList<string> OtherAntivirus, IReadOnlyList<SecurityCheck> Checks)
{
    public Severity Worst => Checks.Count == 0 ? Severity.Information : Checks.Max(c => c.Severity);
}
public enum ScanKind { Quick = 1, Full = 2, Custom = 3 }

/// <summary>Microsoft Defender ve Windows güvenlik ayarlarını OKUR. Hiçbir koruma bu sınıf üzerinden kapatılamaz.</summary>
public sealed class SecurityService(IAppLog log)
{
    public Task<SecurityOverview> GetOverviewAsync() => Task.Run(() =>
    {
        var defender = ReadDefender();
        var others = Wmi.Query(Wmi.SecurityCenter, "SELECT displayName FROM AntiVirusProduct").Rows.Select(r => r.Str("displayName") ?? "")
            .Where(n => n.Length > 0 && !n.Contains("Defender", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        return new SecurityOverview(defender, others, BuildChecks(defender, others, Firewall(), ReadConfiguration()));
    });

    private static DefenderStatus ReadDefender()
    {
        var r = Wmi.Query(Wmi.Defender, "SELECT * FROM MSFT_MpComputerStatus");
        if (r.First is not { } d) return new(false, null, null, null, null, null, null, null, null, null, null, null, r.Error ?? "Microsoft Defender bilgisi alınamadı");
        DateTime? Real(string n) => d.Date(n) is { Year: > 2000 } t ? t : null;
        return new(true, d.Flag("AntivirusEnabled"), d.Flag("RealTimeProtectionEnabled"), d.Flag("BehaviorMonitorEnabled"), d.Flag("IoavProtectionEnabled"), d.Flag("NISEnabled"),
            d.Flag("IsTamperProtected"), Real("AntivirusSignatureLastUpdated"), d.Str("AntivirusSignatureVersion"), Real("QuickScanEndTime"), Real("FullScanEndTime"), d.Str("AMRunningMode"), null);
    }

    internal sealed record Configuration(int? Uac, int? SecureBoot, bool RebootPending);

    private static Configuration ReadConfiguration() => new(
        Reg.Int(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA"),
        Reg.Int(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled"),
        UpdateService.RebootPending);

    /// <summary>Etki alanı, özel ve ortak ağ profillerinin güvenlik duvarı durumu.</summary>
    internal static IReadOnlyList<(string Name, bool? On)> Firewall()
    {
        var names = new[] { (1, "Etki alanı", "DomainProfile"), (2, "Özel ağ", "StandardProfile"), (4, "Ortak ağ", "PublicProfile") };
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is { } type)
            {
                var policy = Activator.CreateInstance(type)!;
                return names.Select(n => (n.Item2, (bool?)type.InvokeMember("FirewallEnabled", System.Reflection.BindingFlags.GetProperty, null, policy, [n.Item1]))).ToList();
            }
        }
        catch (Exception) { /* hizmet kapalı olabilir; kayıt defterinden oku */ }
        return names.Select(n => (n.Item2, Reg.Int(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + n.Item3, "EnableFirewall") is { } v ? v != 0 : (bool?)null)).ToList();
    }

    internal static List<SecurityCheck> BuildChecks(DefenderStatus d, IReadOnlyList<string> others, IReadOnlyList<(string Name, bool? On)> firewall, Configuration c)
    {
        const string App = "windowsdefender:";
        var list = new List<SecurityCheck>();
        var hasOther = others.Count > 0;
        static string On(bool? v) => v switch { true => "Açık", false => "Kapalı", _ => "Bilinmiyor" };

        if (!d.Available)
            list.Add(new("Microsoft Defender", "Okunamadı", Severity.Information,
                hasOther ? $"Kayıtlı virüsten koruma: {string.Join(", ", others)}." : "Durum bilgisi alınamadı. Windows Güvenliği'ni açıp kontrol et.", App));
        else
        {
            list.Add(new("Virüsten koruma", d.Enabled == true ? "Açık" : hasOther ? others[0] : On(d.Enabled),
                d.Enabled == true || hasOther ? Severity.Normal : d.Enabled == false ? Severity.Critical : Severity.Information,
                d.Enabled == true ? "Microsoft Defender etkin." : hasOther ? "Koruma başka bir ürün tarafından sağlanıyor." : "Bilgisayarında etkin bir virüsten koruma görünmüyor.", App));
            list.Add(new("Gerçek zamanlı koruma", On(d.RealTime), d.RealTime == true || hasOther ? Severity.Normal : d.RealTime == false ? Severity.Critical : Severity.Information,
                "Dosyaları açıldıkları anda denetler.", App));
            list.Add(new("Kurcalama koruması", On(d.TamperProtection), d.TamperProtection == false && !hasOther ? Severity.Warning : d.TamperProtection is null ? Severity.Information : Severity.Normal,
                "Zararlı programların Defender'ı kapatmasını engeller.", App));
            if (d.SignatureDate is { } date)
            {
                var days = (DateTime.Now - date).TotalDays;
                list.Add(new("Virüs tanımları", Tr.DateTime(date), hasOther && d.Enabled != true ? Severity.Normal : days > 14 ? Severity.Critical : days > 4 ? Severity.Warning : Severity.Normal,
                    days > 4 ? $"{(int)days} gündür güncellenmemiş. Windows Update'i kontrol et." : "Tanımlar güncel.", App));
            }
            if (d.Enabled == true)
                list.Add(new("Son hızlı tarama", d.LastQuickScan is { } q ? Tr.DateTime(q) : "Kayıt yok", d.LastQuickScan is { } q2 && (DateTime.Now - q2).TotalDays < 30 ? Severity.Normal : Severity.Information,
                    "Ayda en az bir hızlı tarama iyi bir alışkanlıktır.", App));
        }
        foreach (var (name, on) in firewall)
            list.Add(new($"Güvenlik duvarı · {name}", On(on), on switch { true => Severity.Normal, false when hasOther => Severity.Information, false => name == "Ortak ağ" ? Severity.Critical : Severity.Warning, _ => Severity.Information },
                on == false && hasOther ? "Kapalı görünüyor; güvenlik ürünün kendi duvarını kullanıyor olabilir." : "İzinsiz gelen bağlantıları engeller.", App + "//network"));
        list.Add(new("Kullanıcı Hesabı Denetimi (UAC)", c.Uac switch { 1 => "Açık", 0 => "Kapalı", _ => "Bilinmiyor" }, c.Uac switch { 1 => Severity.Normal, 0 => Severity.Critical, _ => Severity.Information },
            "Programların senden habersiz yönetici yetkisi almasını önler."));
        list.Add(new("Güvenli Önyükleme", c.SecureBoot switch { 1 => "Açık", 0 => "Kapalı", _ => Reading.UnsupportedText }, c.SecureBoot == 0 ? Severity.Information : c.SecureBoot == 1 ? Severity.Normal : Severity.Information,
            "Windows'tan önce çalışan zararlı yazılımlara karşı korur. BIOS/UEFI ayarlarından yönetilir."));
        if (c.RebootPending)
            list.Add(new("Bekleyen güncelleme", "Yeniden başlatma gerekli", Severity.Warning, "Bir güvenlik güncellemesi yeniden başlatmayı bekliyor.", "ms-settings:windowsupdate"));
        return list;
    }

    public static Task<(List<ThreatEntry> Items, string? Error)> ThreatHistoryAsync() => Task.Run(() =>
    {
        var threats = Wmi.Query(Wmi.Defender, "SELECT * FROM MSFT_MpThreat");
        var detections = Wmi.Query(Wmi.Defender, "SELECT * FROM MSFT_MpThreatDetection").Rows.GroupBy(r => r.Num("ThreatID")).ToDictionary(g => g.Key ?? 0, g => g.Max(r => r.Date("InitialDetectionTime")));
        var list = threats.Rows.Select(t => new ThreatEntry(t.Str("ThreatName") ?? "Adı bilinmeyen tehdit",
            t.Num("SeverityID") switch { 1 => "Düşük", 2 => "Orta", 4 => "Yüksek", 5 => "Ciddi", _ => "Bilinmiyor" }, t.Flag("IsActive") == true,
            detections.GetValueOrDefault(t.Num("ThreatID") ?? 0), string.Join("; ", t.List("Resources").Select(r => r.Split(":_", 2)[^1])))).OrderByDescending(t => t.Detected).ToList();
        return (list, threats.Error);
    });

    internal static string? FindMpCmdRun()
    {
        var platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform");
        try
        {
            if (Directory.Exists(platform))
                foreach (var dir in Directory.GetDirectories(platform).OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : new Version()))
                    if (Path.Combine(dir, "MpCmdRun.exe") is var p && File.Exists(p)) return p;
        }
        catch (UnauthorizedAccessException) { }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        return File.Exists(fallback) ? fallback : null;
    }

    /// <summary>Taramayı Microsoft Defender yapar; PC Doctor yalnızca başlatır ve sonucu gösterir.</summary>
    public async Task<(Severity Severity, string Message)> ScanAsync(ScanKind kind, string? path, CancellationToken ct)
    {
        if (FindMpCmdRun() is not { } exe) return (Severity.Warning, "Microsoft Defender tarama aracı bu bilgisayarda bulunamadı.");
        var args = new List<string> { "-Scan", "-ScanType", ((int)kind).ToString() };
        if (kind == ScanKind.Custom)
        {
            if (path is null || !(File.Exists(path) || Directory.Exists(path))) return (Severity.Warning, "Taranacak dosya ya da klasör bulunamadı.");
            args.AddRange(["-File", Path.GetFullPath(path)]);
        }
        log.Info($"Defender taraması başladı: {kind}");
        var r = await ProcessRunner.RunAsync(exe, args, kind == ScanKind.Full ? TimeSpan.FromHours(12) : TimeSpan.FromHours(2), ct: ct);
        if (r.Cancelled)
        {
            await ProcessRunner.RunAsync(exe, ["-Scan", "-Cancel"], TimeSpan.FromSeconds(30));
            return (Severity.Information, "Tarama iptal edildi.");
        }
        log.Info($"Defender taraması bitti: kod {r.ExitCode}");
        return InterpretScan(r);
    }

    internal static (Severity, string) InterpretScan(ProcessResult r) => r switch
    {
        { StartError: { } e } => (Severity.Warning, "Defender başlatılamadı: " + e),
        { TimedOut: true } => (Severity.Warning, "Tarama zaman aşımına uğradı."),
        { ExitCode: 0 } => (Severity.Normal, "Tarama bitti, tehdit bulunmadı."),
        { ExitCode: 2 } when r.Output.Contains("0x8", StringComparison.Ordinal) => (Severity.Warning, "Defender taramayı tamamlayamadı. Yönetici olarak yeniden başlatıp dene ya da Windows Güvenliği'ni aç."),
        { ExitCode: 2 } => (Severity.Critical, "Defender bir tehdit buldu ya da işlem yapman gerekiyor. Ayrıntı için Windows Güvenliği'ni aç."),
        _ => (Severity.Warning, $"Defender beklenmeyen bir kodla bitti ({r.ExitCode})."),
    };
}
