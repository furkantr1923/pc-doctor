using System.Text.Json;
using PcDoctor.Core.Common;
using PcDoctor.Core.Health;
using PcDoctor.Core.Models;
using PcDoctor.Core.Monitoring;
using PcDoctor.Windows.Hardware;

namespace PcDoctor.Windows.Services;

public sealed record DiagnosticResult(DateTime Time, TimeSpan Duration, IReadOnlyList<Finding> Findings, HealthScore? Score);
public sealed record DiagnosticProgress(int Done, int Total, string Current);
[Flags] public enum DiagnosticScope { Hardware = 1, Security = 2, Performance = 4, System = 8, Network = 16, Full = 31 }

/// <summary>14 bağımsız denetim. Biri başarısız olursa diğerleri sürer ve başarısızlık açıkça "denetlenemedi" diye bildirilir.</summary>
public sealed class DiagnosticsService(SystemInfoService info, DiskHealthService disks, StartupService startup, SecurityService security, NetworkService network, MonitorService monitor, AppPaths paths, HistoryStore history, IAppLog log)
{
    private sealed record Check(string Id, string Title, DiagnosticScope Scope, HealthCategory Category, Func<CancellationToken, Task<IEnumerable<Finding>>> Run, int TimeoutSeconds = 45);

    public DiagnosticResult? Last { get; private set; } = Load(paths);
    public event Action<DiagnosticResult>? Completed;

    private Check[] Checks() =>
    [
        new("system", "Windows bilgileri", DiagnosticScope.System | DiagnosticScope.Hardware, HealthCategory.System, WindowsInfo),
        new("hardware", "Donanım tanıma", DiagnosticScope.Hardware, HealthCategory.System, Hardware),
        new("storage", "Disk sağlığı", DiagnosticScope.Hardware, HealthCategory.Storage, Storage),
        new("space", "Boş disk alanı", DiagnosticScope.Hardware | DiagnosticScope.Performance, HealthCategory.Storage, Space),
        new("memory", "Bellek kullanımı", DiagnosticScope.Performance | DiagnosticScope.Hardware, HealthCategory.Memory, Memory),
        new("startup", "Başlangıç uygulamaları", DiagnosticScope.Performance, HealthCategory.Startup, Startup),
        new("services", "Windows hizmetleri", DiagnosticScope.System, HealthCategory.System, Services),
        new("events", "Sistem hata kayıtları", DiagnosticScope.System, HealthCategory.System, Events),
        new("devices", "Aygıtlar ve sürücüler", DiagnosticScope.Hardware, HealthCategory.Drivers, Drivers, 120),
        new("integrity", "Sistem dosyası bütünlüğü", DiagnosticScope.System, HealthCategory.System, Integrity),
        new("network", "Ağ bağlantısı", DiagnosticScope.Network, HealthCategory.Network, async ct => await network.DiagnoseAsync(ct)),
        new("update", "Windows Update", DiagnosticScope.Security | DiagnosticScope.System, HealthCategory.Security, Updates, 60),
        new("security", "Güvenlik durumu", DiagnosticScope.Security, HealthCategory.Security, Security),
        new("temperature", "Sıcaklıklar", DiagnosticScope.Hardware | DiagnosticScope.Performance, HealthCategory.System, Temperature),
    ];

    public async Task<DiagnosticResult> RunAsync(DiagnosticScope scope = DiagnosticScope.Full, IProgress<DiagnosticProgress>? progress = null, CancellationToken ct = default)
    {
        var checks = Checks().Where(c => (c.Scope & scope) != 0).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var findings = new List<Finding>();
        for (var i = 0; i < checks.Length; i++)
        {
            var c = checks[i];
            ct.ThrowIfCancellationRequested();
            progress?.Report(new(i, checks.Length, c.Title));
            try { findings.AddRange(await Task.Run(() => c.Run(ct), ct).WaitAsync(TimeSpan.FromSeconds(c.TimeoutSeconds), ct)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                log.Error($"Tanılama denetimi başarısız: {c.Id}", ex);
                findings.Add(NotChecked(c.Id, c.Category, c.Title, ex is TimeoutException ? "Windows zamanında yanıt vermedi." : ex.Message));
            }
        }
        progress?.Report(new(checks.Length, checks.Length, "Tamamlandı"));
        findings = findings.OrderByDescending(f => f.Severity).ToList();
        var result = new DiagnosticResult(DateTime.Now, clock.Elapsed, findings, HealthCalculator.Calculate(findings));
        // Kısmi tarama, tam taramanın sonucunu ezmez.
        if (scope == DiagnosticScope.Full || Last is null)
        {
            Last = result;
            try { AtomicFile.WriteAllText(paths.LastScan, JsonSerializer.Serialize(result)); } catch (IOException) { }
        }
        var issues = findings.Count(f => f.Severity >= Severity.Warning);
        history.Add(new HistoryEntry(result.Time, HistoryKind.Diagnostic, scope == DiagnosticScope.Full ? "Tam sistem taraması" : "Kısmi tarama",
            $"{checks.Length} denetim, {issues} uyarı{(result.Score is { } s ? $", puan {s.Overall}" : "")}"));
        Completed?.Invoke(result);
        return result;
    }

    private static DiagnosticResult? Load(AppPaths paths)
    {
        try { return File.Exists(paths.LastScan) ? JsonSerializer.Deserialize<DiagnosticResult>(File.ReadAllText(paths.LastScan)) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException) { return null; }
    }

    private static Finding NotChecked(string id, HealthCategory c, string title, string? why) =>
        new(id + "-na", c, title + " denetlenemedi", why is { Length: > 0 } ? why : "Windows bu bilgiyi vermedi.", Severity.Information, Checked: false);

    private async Task<IEnumerable<Finding>> WindowsInfo(CancellationToken ct)
    {
        var i = await info.GetAsync();
        var list = new List<Finding> { new("system", HealthCategory.System, "Windows sürümü", $"{i.Windows} · derleme {i.WindowsBuild} · {i.Architecture}", Severity.Normal) };
        var up = SystemInfoService.Uptime;
        if (up.TotalDays >= 14)
            list.Add(new("uptime", HealthCategory.System, "Uzun süredir yeniden başlatılmadı", $"Bilgisayar {Tr.Duration(up)} açık.", Severity.Information, "Uygun bir zamanda yeniden başlat; bekleyen güncellemeler de tamamlanır."));
        return list;
    }

    private async Task<IEnumerable<Finding>> Hardware(CancellationToken ct)
    {
        var i = await info.GetAsync();
        var missing = new List<string>();
        if (i.Cpu.Name == Reading.UnsupportedText) missing.Add("işlemci");
        if (i.Gpus.Count == 0) missing.Add("ekran kartı");
        if (i.MemoryBytes == 0) missing.Add("bellek");
        if (i.Board.Model == Reading.UnsupportedText) missing.Add("anakart");
        return [missing.Count == 0
            ? new("hardware", HealthCategory.System, "Donanım tanındı", $"{i.Cpu.Name}, {string.Join(" + ", i.Gpus.Select(g => g.Name))}, {Tr.Bytes(i.MemoryBytes)} bellek", Severity.Normal)
            : new("hardware", HealthCategory.System, "Bazı donanım bilgileri okunamadı", "Okunamayan: " + string.Join(", ", missing) + ". Bu, donanımın bozuk olduğu anlamına gelmez.", Severity.Information)];
    }

    private async Task<IEnumerable<Finding>> Storage(CancellationToken ct)
    {
        var all = await disks.GetDisksAsync();
        if (all.Count == 0) return [NotChecked("storage", HealthCategory.Storage, "Disk sağlığı", null)];
        return all.Select(d => new Finding("disk-" + d.Number, HealthCategory.Storage, $"{d.Model} · {d.HealthText}",
            $"{d.Kind} · {d.Bus}" + (d.Smart?.RemainingLife is { } l ? $" · kalan ömür {Tr.Percent(l)} (sürücünün bildirdiği aşınmadan)" : "") + (d.Smart?.TemperatureC is { } t ? $" · {Tr.Number(t)} °C" : "") + (d.Smart is null ? " · SMART bilgisi vermiyor" : ""),
            d.Health, d.Health >= Severity.Warning ? "Önemli dosyalarını hemen yedekle ve diski değiştirmeyi planla." : null, "disk", "Disklere git"));
    }

    private static Task<IEnumerable<Finding>> Space(CancellationToken ct) => Task.FromResult(DiskHealthService.Volumes().Select(v => SpaceFinding(v)));

    internal static Finding SpaceFinding(VolumeInfo v)
    {
        var free = 100 - v.UsedPercent;
        var s = free < 5 || v.Free < 5L << 30 ? Severity.Critical : free < 12 ? Severity.Warning : Severity.Normal;
        return new("space-" + v.Letter, HealthCategory.Storage, s == Severity.Normal ? $"{v.Letter} sürücüsünde yeterli alan var" : $"{v.Letter} sürücüsü dolmak üzere",
            $"{Tr.Bytes(v.Free)} boş / {Tr.Bytes(v.Total)} toplam ({Tr.Percent(free)} boş)", s, s == Severity.Normal ? null : "Temizlik yap ya da büyük dosyaları başka bir diske taşı. Güncellemeler için en az 20 GB boş alan iyidir.", s == Severity.Normal ? null : "cleanup", s == Severity.Normal ? null : "Temizliğe git");
    }

    private Task<IEnumerable<Finding>> Memory(CancellationToken ct)
    {
        // Anlık bir sıçramaya değil, son ölçümlerin ortalamasına bak.
        var samples = monitor.History.Snapshot(30).Where(s => s.Ram.HasValue).ToList();
        double used;
        double total;
        if (samples.Count > 0) (used, total) = (samples.Average(s => s.Ram.Value!.Value), samples[^1].RamTotalBytes);
        else
        {
            var m = new Interop.Native.MemoryStatusEx { Length = 64 };
            if (!Interop.Native.GlobalMemoryStatusEx(ref m)) return Task.FromResult<IEnumerable<Finding>>([NotChecked("memory", HealthCategory.Memory, "Bellek", null)]);
            (used, total) = (m.MemoryLoad, m.TotalPhys);
        }
        var s = used >= 92 ? Severity.Critical : used >= 82 ? Severity.Warning : Severity.Normal;
        return Task.FromResult<IEnumerable<Finding>>([new("memory", HealthCategory.Memory, s == Severity.Normal ? "Bellek yeterli" : "Bellek baskısı yüksek",
            $"Ortalama kullanım {Tr.Percent(used)}, toplam {Tr.Bytes(total)}.", s, s == Severity.Normal ? null : "En çok bellek kullanan uygulamaları Performans sayfasında gör ve gereksizleri kapat.", s == Severity.Normal ? null : "optimize", s == Severity.Normal ? null : "Performansa git")]);
    }

    private async Task<IEnumerable<Finding>> Startup(CancellationToken ct)
    {
        var items = await startup.ListAsync();
        var on = items.Where(i => i.Enabled).ToList();
        var broken = on.Where(i => i.Missing).ToList();
        var list = new List<Finding>
        {
            new("startup", HealthCategory.Startup, on.Count > 12 ? "Çok sayıda uygulama Windows ile açılıyor" : "Başlangıç yükü makul", $"{on.Count} açık, {items.Count - on.Count} kapalı girdi.",
                on.Count > 12 ? Severity.Warning : Severity.Normal, on.Count > 12 ? "Her açılışta gerekmeyenleri kapat." : null, "optimize", "Başlangıcı yönet"),
        };
        if (broken.Count > 0) list.Add(new("startup-broken", HealthCategory.Startup, "Bozuk başlangıç girdisi", "Programı bulunmayan: " + string.Join(", ", broken.Select(b => b.Name)), Severity.Information, "Performans sayfasından kapatabilirsin.", "optimize", "Başlangıcı yönet"));
        return list;
    }

    private static async Task<IEnumerable<Finding>> Services(CancellationToken ct)
    {
        var (items, error) = await PerformanceService.ServicesAsync();
        if (items.Count == 0) return [NotChecked("services", HealthCategory.System, "Windows hizmetleri", error)];
        var failed = items.Where(i => i.StoppedUnexpectedly).ToList();
        return [failed.Count == 0
            ? new("services", HealthCategory.System, "Hizmetler düzgün çalışıyor", $"{items.Count} hizmet denetlendi, hata koduyla duran otomatik hizmet yok.", Severity.Normal)
            : new("services", HealthCategory.System, $"{failed.Count} otomatik hizmet hata vererek durmuş", string.Join(", ", failed.Take(6).Select(f => f.DisplayName)), Severity.Warning, "Hizmetler penceresinden ilgili hizmeti başlatmayı dene.", "services", "Hizmetleri aç")];
    }

    private static async Task<IEnumerable<Finding>> Events(CancellationToken ct)
    {
        var (items, error) = await EventLogService.SystemErrorsAsync();
        return error is not null ? [NotChecked("events", HealthCategory.System, "Sistem hata kayıtları", error)] : EventFindings(items);
    }

    internal static List<Finding> EventFindings(IReadOnlyList<EventGroup> items)
    {
        var list = new List<Finding>();
        int Sum(Func<EventGroup, bool> f) => items.Where(f).Sum(i => i.Count);
        if (Sum(e => e.Provider == "Microsoft-Windows-Kernel-Power" && e.Id == 41) is var power and > 0)
            list.Add(new("ev-power", HealthCategory.System, "Beklenmedik kapanma", $"Son 7 günde {power} kez düzgün kapatılmadan kapanmış.", power >= 3 ? Severity.Critical : Severity.Warning, "Güç bağlantısını, pili ve sıcaklıkları denetle. Güç düğmesine uzun basmak da bu kaydı oluşturur."));
        if (Sum(e => e.Provider is "disk" or "Disk" && e.Id is 7 or 51 or 153) is var disk and > 0)
            list.Add(new("ev-disk", HealthCategory.Storage, "Disk okuma/yazma hatası", $"Son 7 günde {disk} disk hatası kaydedildi.", Severity.Critical, "Önemli dosyalarını yedekle, disk sağlığını denetle.", "disk", "Disklere git"));
        if (Sum(e => e.Provider is "Ntfs" or "Microsoft-Windows-Ntfs" && e.Id is 55 or 98) is var ntfs and > 0)
            list.Add(new("ev-ntfs", HealthCategory.Storage, "Dosya sistemi hatası", $"Son 7 günde {ntfs} kayıt.", Severity.Warning, "Yedek aldıktan sonra Windows'un disk denetimini (chkdsk) çalıştır."));
        if (Sum(e => e.Provider == "Microsoft-Windows-WHEA-Logger") is var whea and > 0)
            list.Add(new("ev-whea", HealthCategory.System, "Donanım hatası bildirimi", $"Son 7 günde {whea} WHEA kaydı.", Severity.Warning, "Hız aşırtma varsa kaldır; sıcaklıkları ve belleği denetle."));
        if (Sum(e => e.Provider is "Microsoft-Windows-WER-SystemErrorReporting" or "BugCheck" && e.Id == 1001) is var bsod and > 0)
            list.Add(new("ev-bsod", HealthCategory.System, "Mavi ekran hatası", $"Son 7 günde {bsod} mavi ekran kaydı.", Severity.Critical, "Yakın zamanda kurulan sürücüleri denetle, Windows Bellek Tanılama'yı çalıştır."));
        var total = items.Sum(i => i.Count);
        if (list.Count == 0)
            list.Add(new("events", HealthCategory.System, total == 0 ? "Son 7 günde sistem hatası yok" : "Ciddi sistem hatası yok", total == 0 ? "Sistem günlüğü temiz." : $"{total} sıradan hata kaydı var; Windows'ta az sayıda kayıt olağandır.", Severity.Normal));
        return list;
    }

    private static async Task<IEnumerable<Finding>> Drivers(CancellationToken ct)
    {
        var (items, error) = await DriverService.ListAsync();
        if (items.Count == 0) return [NotChecked("devices", HealthCategory.Drivers, "Aygıtlar", error)];
        var bad = items.Where(d => d.Severity >= Severity.Warning).ToList();
        if (bad.Count == 0) return [new("devices", HealthCategory.Drivers, "Aygıtlarda sorun yok", $"{items.Count} aygıt sürücüsü denetlendi.", Severity.Normal)];
        return bad.Take(8).Select((d, i) => new Finding("dev-" + i, HealthCategory.Drivers, d.Device, d.Status, d.Severity, "Sürücüyü Windows Update'ten ya da üreticinin resmî sitesinden yükle.", "drivers", "Sürücülere git"));
    }

    private static Task<IEnumerable<Finding>> Integrity(CancellationToken ct) => Task.FromResult<IEnumerable<Finding>>(
        // Tam denetim yönetici izni ister ve uzun sürer; kullanıcı istemeden başlatılmaz.
        [new("integrity", HealthCategory.System, "Sistem dosyası denetimi isteğe bağlı", "SFC ve DISM denetimi yönetici izni ister ve 5-20 dakika sürebilir, bu yüzden taramada otomatik çalıştırılmaz.", Severity.Normal, "Çökme ya da tuhaf hatalar yaşıyorsan “Onarım araçları” bölümünden başlat.")]);

    private static async Task<IEnumerable<Finding>> Updates(CancellationToken ct)
    {
        var u = await UpdateService.GetAsync();
        var list = new List<Finding>();
        if (u.RebootPending) list.Add(new("reboot", HealthCategory.Security, "Güncelleme yeniden başlatma bekliyor", "Kurulumun bitmesi için bilgisayarı yeniden başlatman gerekiyor.", Severity.Warning, "İşini kaydedip yeniden başlat."));
        if (u.LastInstall is null && u.Pending is null) { list.Add(NotChecked("update", HealthCategory.Security, "Windows Update", u.Error)); return list; }
        var pending = u.Pending?.Count(p => !p.IsDriver) ?? 0;
        var age = u.LastInstall is { } d ? (DateTime.Now - d).TotalDays : (double?)null;
        var s = age > 60 ? Severity.Warning : pending > 0 ? Severity.Information : Severity.Normal;
        list.Add(new("update", HealthCategory.Security, s == Severity.Warning ? "Uzun süredir güncelleme kurulmamış" : pending > 0 ? $"{pending} güncelleme bekliyor" : "Windows güncel görünüyor",
            u.LastInstall is { } l ? $"Son başarılı kurulum: {Tr.DateTime(l)}." : "Son kurulum tarihi alınamadı.", s, s == Severity.Normal ? null : "Windows Update'i aç ve güncellemeleri kur.", s == Severity.Normal ? null : "update", s == Severity.Normal ? null : "Windows Update"));
        return list;
    }

    private async Task<IEnumerable<Finding>> Security(CancellationToken ct) => (await security.GetOverviewAsync()).Checks.Where(c => !c.Title.StartsWith("Bekleyen", StringComparison.Ordinal))
        .Select((c, i) => new Finding("sec-" + i, HealthCategory.Security, $"{c.Title}: {c.State}", c.Explanation, c.Severity, c.Severity >= Severity.Warning ? "Güvenlik Merkezi'nden ilgili Windows ayarını aç." : null, c.Severity >= Severity.Warning ? "security" : null, c.Severity >= Severity.Warning ? "Güvenliğe git" : null, Checked: c.State is not ("Bilinmiyor" or "Okunamadı" or Reading.UnsupportedText)));

    private Task<IEnumerable<Finding>> Temperature(CancellationToken ct)
    {
        var list = new List<Finding>();
        var s = monitor.Latest;
        void Add(string id, string name, Reading? r)
        {
            if (r is not { Kind: ReadingKind.Measured, Value: { } v }) { list.Add(new(id, HealthCategory.System, name + " sıcaklığı: " + Reading.UnsupportedText, r?.Source ?? "İzleme kapalı.", Severity.Normal)); return; }
            var sev = v >= 95 ? Severity.Critical : v >= 88 ? Severity.Warning : Severity.Normal;
            list.Add(new(id, HealthCategory.System, $"{name} sıcaklığı {Tr.Number(v)} °C", sev == Severity.Normal ? "Beklenen aralıkta." : "Sınırın üzerinde.", sev, sev == Severity.Normal ? null : "Hava kanallarını temizle, dizüstüyü sert bir zeminde kullan."));
        }
        Add("temp-cpu", "İşlemci", s?.CpuTemp);
        Add("temp-gpu", "Ekran kartı", s?.GpuTemp);
        return Task.FromResult<IEnumerable<Finding>>(list);
    }
}
