using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Settings;
using PcDoctor.Windows.Hardware;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record PowerPlan(Guid Id, string Name, bool Active);
public sealed record ProcessUsage(string Name, int Count, double CpuPercent, long MemoryBytes, string? Path);
public sealed record ServiceEntry(string Name, string DisplayName, string State, string StartMode, string? Path, bool IsMicrosoft, bool StoppedUnexpectedly);
public sealed record SettingStatus(string Title, string State, string Explanation, string SettingsUri);

/// <summary>Uygulanabilir bir iyileştirme: açıklama, beklenen etki, risk ve geri alma bilgisi olmadan gösterilmez.</summary>
public sealed record Optimization(string Key, string Target, string Title, string Explanation, string Impact, RiskLevel Risk, bool Reversible, bool Recommended, string Value);

public static class PowerPlans
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e"), Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a"), High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    public static List<PowerPlan> List()
    {
        var list = new List<PowerPlan>();
        try
        {
            var active = Active();
            var buffer = Marshal.AllocHGlobal(16);
            try
            {
                for (uint i = 0; i < 64; i++)
                {
                    uint size = 16;
                    if (Native.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, buffer, ref size) != 0) break;
                    var id = Marshal.PtrToStructure<Guid>(buffer);
                    list.Add(new PowerPlan(id, NameOf(id), id == active));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return list;
    }

    public static Guid? Active()
    {
        if (Native.PowerGetActiveScheme(IntPtr.Zero, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStructure<Guid>(p); } finally { Native.LocalFree(p); }
    }

    private static string NameOf(Guid id)
    {
        uint size = 0;
        Native.PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        if (size is > 0 and < 4096)
        {
            var b = Marshal.AllocHGlobal((int)size);
            try { if (Native.PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, b, ref size) == 0 && Marshal.PtrToStringUni(b) is { Length: > 0 } s) return s; }
            finally { Marshal.FreeHGlobal(b); }
        }
        return id == Balanced ? "Dengeli" : id == Saver ? "Güç tasarrufu" : id == High ? "Yüksek performans" : id.ToString();
    }

    public static bool Set(Guid id) => List().Any(p => p.Id == id) && Native.PowerSetActiveScheme(IntPtr.Zero, ref id) == 0;
}

public sealed partial class PerformanceService(StartupService startup, ChangeJournal journal, IAppLog log)
{
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetParameter(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetParameter(uint action, uint param, IntPtr value, uint flags);

    /// <summary>Windows'un belgelenmiş SPI_GETCLIENTAREAANIMATION ayarı (Ayarlar › Erişilebilirlik › Görsel efektler).</summary>
    public static bool? Animations => GetParameter(0x1042, 0, out var on, 0) ? on : null;

    /// <summary>Hangi uygulamanın ne kadar işlemci ve bellek kullandığını iki ölçüm arasındaki farktan hesaplar.</summary>
    public static async Task<List<ProcessUsage>> TopProcessesAsync(int take = 25, CancellationToken ct = default)
    {
        var first = await Task.Run(Snapshot, ct);
        var clock = Stopwatch.StartNew();
        await Task.Delay(1000, ct);
        var second = await Task.Run(Snapshot, ct);
        var elapsed = clock.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        return second.GroupBy(p => p.Value.Name, StringComparer.OrdinalIgnoreCase).Select(g => new ProcessUsage(g.Key, g.Count(),
                Math.Clamp(g.Sum(p => first.TryGetValue(p.Key, out var f) && f.Name == p.Value.Name ? Math.Max(0, p.Value.Cpu - f.Cpu) : 0) / elapsed * 100, 0, 100),
                g.Sum(p => p.Value.Memory), Native.ProcessPath(g.OrderByDescending(p => p.Value.Memory).First().Key)))
            .OrderByDescending(p => p.CpuPercent + p.MemoryBytes / 1e9 * 5).Take(take).ToList();

        static Dictionary<int, (string Name, double Cpu, long Memory)> Snapshot()
        {
            var map = new Dictionary<int, (string, double, long)>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    if (p.Id == 0) continue;
                    try
                    {
                        double cpu = 0;
                        try { cpu = p.TotalProcessorTime.TotalMilliseconds; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or NotSupportedException) { }
                        map[p.Id] = (p.ProcessName, cpu, p.WorkingSet64);
                    }
                    catch (InvalidOperationException) { } // bu arada kapanmış
                }
            return map;
        }
    }

    public static Task<(List<ServiceEntry> Items, string? Error)> ServicesAsync() => Task.Run(() =>
    {
        var r = Wmi.Query(Wmi.Cim, "SELECT Name, DisplayName, State, StartMode, PathName, ExitCode, DelayedAutoStart FROM Win32_Service");
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var items = r.Rows.Select(s =>
        {
            var path = Validation.SplitCommand(s.Str("PathName"))?.Program;
            var microsoft = path is not null && Core.Cleanup.PathGuard.IsInside(path, windows);
            var auto = s.Str("StartMode") == "Auto";
            var stopped = s.Str("State") == "Stopped";
            // 0: normal, 1077: açılıştan beri hiç başlatılmadı (tetiklemeli hizmetlerde normaldir)
            var failed = auto && stopped && s.Num("ExitCode") is not (0 or 1077 or null);
            return new ServiceEntry(s.Str("Name") ?? "", s.Str("DisplayName") ?? "", s.Str("State") switch { "Running" => "Çalışıyor", "Stopped" => "Durdu", "Paused" => "Duraklatıldı", var x => x ?? "—" },
                s.Str("StartMode") switch { "Auto" => s.Flag("DelayedAutoStart") == true ? "Otomatik (gecikmeli)" : "Otomatik", "Manual" => "El ile", "Disabled" => "Devre dışı", var x => x ?? "—" }, path, microsoft, failed);
        }).OrderByDescending(s => s.StoppedUnexpectedly).ThenBy(s => s.IsMicrosoft).ThenBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        return (items, r.Error);
    });

    /// <summary>Durumu gösterilen ama değiştirmek için Windows Ayarları'na yönlendirilen ayarlar.</summary>
    public static List<SettingStatus> WindowsSettings()
    {
        var gameMode = Reg.Int(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
        var dvr = Reg.Int(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
        var hags = Reg.Int(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
        return
        [
            new("Oyun Modu", gameMode == 0 ? "Kapalı" : "Açık", "Oyun sırasında Windows Update kurulumlarını ve bildirimleri erteler. Açık kalması önerilir.", "ms-settings:gaming-gamemode"),
            new("Arka planda oyun kaydı", dvr == 0 ? "Kapalı" : "Açık olabilir", "Açıkken ekran kartının bir bölümünü sürekli kullanır. Klip kaydetmiyorsan kapatabilirsin.", "ms-settings:gaming-gamedvr"),
            new("Donanım hızlandırmalı GPU zamanlaması", hags switch { 2 => "Açık", 1 => "Kapalı", _ => "Desteklenmiyor ya da varsayılan" }, "Etkisi oyuna ve sürücüye göre değişir; iki durumu da deneyip karşılaştırmak en doğrusudur.", "ms-settings:display-advancedgraphics"),
            new("Pencere animasyonları", Animations switch { true => "Açık", false => "Kapalı", _ => Reading.UnsupportedText }, "Kapatmak arayüzü daha çabuk hissettirir, oyun FPS'ini değiştirmez.", "ms-settings:easeofaccess-visualeffects"),
        ];
    }

    private static readonly (string Match, string Reason)[] OptionalStartup =
    [
        ("steam", "Steam'i istediğinde kendin açabilirsin."), ("epicgameslauncher", "Epic Games'i istediğinde kendin açabilirsin."),
        ("discord", "Discord'u istediğinde kendin açabilirsin."), ("spotify", "Spotify'ı istediğinde kendin açabilirsin."),
        ("eadm", "EA uygulamasını istediğinde kendin açabilirsin."), ("eadesktop", "EA uygulamasını istediğinde kendin açabilirsin."),
        ("ubisoft", "Ubisoft Connect'i istediğinde kendin açabilirsin."), ("battle.net", "Battle.net'i istediğinde kendin açabilirsin."),
        ("riotclient", "Riot istemcisini istediğinde kendin açabilirsin."), ("skype", "Skype'ı istediğinde kendin açabilirsin."),
        ("teams", "Teams'i istediğinde kendin açabilirsin."), ("utorrent", "Torrent istemcisini istediğinde kendin açabilirsin."), ("qbittorrent", "Torrent istemcisini istediğinde kendin açabilirsin."),
        ("opera browser assistant", "Tarayıcı yardımcısı, tarayıcının çalışması için gerekli değildir."), ("ccleaner", "Arka planda sürekli çalışması gerekli değildir."),
        ("gogalaxy", "GOG Galaxy'yi istediğinde kendin açabilirsin."), ("telegram", "Telegram'ı istediğinde kendin açabilirsin."), ("whatsapp", "WhatsApp'ı istediğinde kendin açabilirsin."),
    ];

    public static string? OptionalReason(StartupItem item) =>
        OptionalStartup.FirstOrDefault(o => item.Name.Contains(o.Match, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(item.Program ?? "").Contains(o.Match, StringComparison.OrdinalIgnoreCase)).Reason;

    public async Task<List<Optimization>> AnalyzeAsync()
    {
        var items = await startup.ListAsync();
        return await Task.Run(() =>
        {
            var list = new List<Optimization>();
            var plans = PowerPlans.List();
            if (plans.FirstOrDefault(p => p.Active) is { } active && active.Id == PowerPlans.Saver && plans.Any(p => p.Id == PowerPlans.Balanced))
                list.Add(new("power", PowerPlans.Balanced.ToString(), "Güç planını “Dengeli” yap", "Şu an güç tasarrufu planı etkin; işlemci hızı sınırlanıyor.",
                    "Yoğun işlerde belirgin hız artışı, biraz daha fazla pil tüketimi.", RiskLevel.Low, true, true, "Dengeli"));
            foreach (var i in items.Where(i => i.Enabled))
            {
                if (i.Missing)
                    list.Add(new("startup", i.Source + "|" + i.Name, $"“{i.Name}” başlangıç girdisini kapat", $"Gösterdiği program artık diskte yok: {i.Program}",
                        "Açılıştaki gereksiz bir deneme ortadan kalkar.", RiskLevel.Low, true, true, "off"));
                else if (OptionalReason(i) is { } reason)
                    list.Add(new("startup", i.Source + "|" + i.Name, $"“{i.Name}” Windows ile açılmasın", reason,
                        "Açılış kısalır, arka planda bellek boşalır. Program silinmez.", RiskLevel.Low, true, true, "off"));
            }
            if (Animations == true)
                list.Add(new("animations", "", "Pencere animasyonlarını kapat", "Küçültme, büyütme ve menü geçişleri anında olur.",
                    "Arayüz daha çabuk hissedilir. Oyun FPS'ini değiştirmez.", RiskLevel.Low, true, false, "off"));
            return list;
        });
    }

    public async Task<OperationResult> ApplyAsync(Optimization o)
    {
        switch (o.Key)
        {
            case "power" when Guid.TryParse(o.Target, out var id): return SetPowerPlan(id);
            case "startup":
                var parts = o.Target.Split('|', 2);
                return parts.Length == 2 ? await startup.SetEnabledAsync(parts[0], parts[1], false) : OperationResult.Fail("Geçersiz girdi.");
            case "animations": return SetAnimations(false);
            default: return OperationResult.Fail("Bilinmeyen iyileştirme.");
        }
    }

    public OperationResult SetPowerPlan(Guid id, bool record = true)
    {
        var plans = PowerPlans.List();
        var (before, after) = (plans.FirstOrDefault(p => p.Active), plans.FirstOrDefault(p => p.Id == id));
        if (after is null) return OperationResult.Fail("Bu güç planı bilgisayarda yok.");
        if (!PowerPlans.Set(id)) return OperationResult.Fail("Windows güç planını değiştirmedi. Planı kuruluş yöneticisi kilitlemiş olabilir.");
        if (record && before is not null) journal.Record("power", before.Id.ToString(), "Güç planı", before.Name, after.Name);
        log.Info($"Güç planı değişti: {before?.Name} → {after.Name}");
        return OperationResult.Ok($"Güç planı “{after.Name}” oldu.");
    }

    public OperationResult SetAnimations(bool on, bool record = true)
    {
        // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE: kalıcı yap ve açık uygulamalara bildir.
        if (!SetParameter(0x1043, 0, on ? 1 : 0, 3)) return OperationResult.Fail("Windows bu ayarı değiştirmedi.");
        if (record) journal.Record("animations", "", "Pencere animasyonları", on ? "Kapalı" : "Açık", on ? "Açık" : "Kapalı");
        return OperationResult.Ok(on ? "Pencere animasyonları açıldı." : "Pencere animasyonları kapatıldı.");
    }

    /// <summary>Günlükteki bir değişikliği eski haline döndürür.</summary>
    public async Task<OperationResult> RevertAsync(ChangeRecord c)
    {
        OperationResult result;
        switch (c.Key)
        {
            case "power" when Guid.TryParse(c.Target, out var id): result = SetPowerPlan(id, record: false); break;
            case "animations": result = SetAnimations(c.Previous == "Açık", record: false); break;
            case "startup" when c.Target.Split('|', 2) is [var source, var name]: result = await startup.SetEnabledAsync(source, name, c.Previous == "Açık", record: false); break;
            default: return OperationResult.Fail("Bu değişiklik geri alınamıyor.");
        }
        if (result.Success) journal.MarkReverted(c.Id);
        return result;
    }
}
