using System.Diagnostics;
using System.Runtime.InteropServices;
using PcDoctor.Core.Cleanup;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

/// <summary>Temizlenebilecek konumların tam listesi. Buraya yazılmayan hiçbir klasör temizlenemez.</summary>
public static class CleanupCatalog
{
    public static PathGuard Guard { get; } = new(new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Doctor"),
    });

    /// <summary>Karantina için: zararlılar AppData'da saklanabildiğinden yalnızca Windows ve kurulu programlar korunur.</summary>
    public static PathGuard SystemGuard { get; } = new(new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Doctor"),
    });

    public static IReadOnlyList<CleanupCategory> Build(int tempAgeHours)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var age = TimeSpan.FromHours(tempAgeHours);
        var list = new List<CleanupCategory>
        {
            new("user-temp", "Kullanıcı geçici dosyaları", "Uygulamaların %TEMP% klasöründe bıraktığı dosyalar",
                $"Windows bu klasörü geçici kullanım için ayırır. Son {tempAgeHours} saatte oluşanlara dokunulmaz.", [Path.Combine(local, "Temp")], age, AllowAutomatic: true),
            new("windows-temp", "Windows geçici dosyaları", @"C:\Windows\Temp klasörü",
                "Sistem hizmetlerinin geçici dosyaları. Kullanımda olanlar atlanır.", [Path.Combine(windows, "Temp")], age, RequiresAdmin: true, DefaultSelected: false),
            new("crash-dumps", "Uygulama çökme kayıtları", "Çöken programların bıraktığı .dmp dosyaları",
                "Yalnızca hata ayıklamak için işe yarar.", [Path.Combine(local, "CrashDumps")], TimeSpan.FromDays(7), Pattern: "*.dmp", AllowAutomatic: true),
            new("wer", "Windows hata raporları", "Gönderilmiş ya da bekleyen hata raporu dosyaları",
                "Sorun giderme amacıyla saklanır, silinmesi Windows'u etkilemez.", [Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue")], TimeSpan.FromDays(7), AllowAutomatic: true),
            new("thumbnails", "Küçük resim önbelleği", "Klasörlerdeki fotoğraf ve video önizlemeleri",
                "Windows gerektiğinde yeniden oluşturur; klasörler ilk açılışta biraz yavaş görünebilir. Gezgin'in kullandıkları atlanır.",
                [Path.Combine(local, @"Microsoft\Windows\Explorer")], TimeSpan.Zero, Pattern: "thumbcache_*.db", Recursive: false, DefaultSelected: false),
            new("shader", "Ekran kartı gölgelendirici önbelleği", "DirectX ve NVIDIA'nın derlediği gölgelendiriciler",
                "Yalnızca oyunlarda görüntü bozukluğu varsa temizle: oyunlar yeniden derleyene kadar takılabilir.",
                [Path.Combine(local, "D3DSCache"), Path.Combine(local, @"NVIDIA\DXCache"), Path.Combine(local, @"NVIDIA\GLCache")], age, DefaultSelected: false),
        };

        foreach (var (id, title, process, data) in new[]
        {
            ("chrome", "Google Chrome", "chrome", Path.Combine(local, @"Google\Chrome\User Data")),
            ("edge", "Microsoft Edge", "msedge", Path.Combine(local, @"Microsoft\Edge\User Data")),
            ("brave", "Brave", "brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data")),
        })
            AddBrowser(id, title, process, Subfolders(data).Where(p => Path.GetFileName(p) is "Default" || Path.GetFileName(p).StartsWith("Profile ", StringComparison.Ordinal))
                .SelectMany(p => new[] { Path.Combine(p, "Cache", "Cache_Data"), Path.Combine(p, "Code Cache"), Path.Combine(p, "GPUCache") }));
        AddBrowser("opera", "Opera", "opera", [Path.Combine(local, @"Opera Software\Opera Stable\Cache"), Path.Combine(local, @"Opera Software\Opera GX Stable\Cache"),
            Path.Combine(local, @"Opera Software\Opera GX Stable\Default\Cache"), Path.Combine(local, @"Opera Software\Opera Stable\Default\Cache")]);
        AddBrowser("firefox", "Mozilla Firefox", "firefox", Subfolders(Path.Combine(local, @"Mozilla\Firefox\Profiles")).Select(p => Path.Combine(p, "cache2", "entries")));
        return list;

        void AddBrowser(string id, string title, string process, IEnumerable<string> roots)
        {
            var existing = roots.Where(Directory.Exists).ToList();
            if (existing.Count > 0)
                list.Add(new CleanupCategory("browser-" + id, title + " önbelleği", "Sitelerin hızlı açılması için saklanan kopyalar",
                    "Parola, çerez, geçmiş ve yer imlerine dokunulmaz. En iyi sonuç için tarayıcıyı kapat.", existing, TimeSpan.Zero, DefaultSelected: false, BlockingProcesses: [process]));
        }
    }

    private static string[] Subfolders(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public static bool IsRunning(CleanupCategory c) => c.BlockingProcesses?.Any(name =>
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }) == true;
}

public static class RecycleBin
{
    public static (long Bytes, long Items)? Query()
    {
        var info = new Native.RecycleBinInfo { Size = Marshal.SizeOf<Native.RecycleBinInfo>() };
        return Native.SHQueryRecycleBin(null, ref info) == 0 ? (info.Bytes, info.Items) : null;
    }

    /// <summary>Çağıran, kullanıcıdan onay almış olmalıdır. (Bayraklar: onay penceresi, ilerleme ve ses kapalı; onayı uygulama kendisi alır.)</summary>
    public static bool Empty() => Native.SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0;

    /// <summary>Kullanıcının seçtiği dosyayı kalıcı silmez, Geri Dönüşüm Kutusu'na gönderir.</summary>
    public static string? Send(string path)
    {
        if (CleanupCatalog.Guard.IsProtected(path)) return "Windows'a ya da kurulu bir programa ait";
        if (!File.Exists(path)) return "bulunamadı";
        var op = new Native.FileOperation
        {
            Function = 3, // silme
            From = Path.GetFullPath(path) + "\0\0",
            // GERİ ALINABİLİR + soru sorma + hata penceresi açma; kutuya sığmayan dosyada ise Windows yine de UYARIR.
            Flags = 0x0040 | 0x0010 | 0x0400 | 0x4000,
        };
        var code = Native.SHFileOperation(ref op);
        if (op.Aborted) return "iptal edildi";
        return code != 0 || File.Exists(path) ? "kullanımda ya da izin yok" : null;
    }
}
