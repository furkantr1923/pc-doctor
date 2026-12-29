using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Windows.Hardware;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

/// <summary>Yönetici izniyle yapılabilecek görevlerin kapalı listesi. Listede olmayan hiçbir şey yükseltilmiş çalışamaz.</summary>
public enum AdminTask { SfcVerify, SfcRepair, DismCheck, DismScan, DismRepair, Reliability, StartupToggle, DriverBackup, DriverRestore, RestorePoint, OptimizeDrive }

public sealed record AdminResult(bool Success, string Message, string Output = "", Severity Severity = Severity.Information, bool Cancelled = false, string? Data = null);

/// <summary>
/// Uygulama normal yetkiyle çalışır. Yönetici izni gereken TEK görev için kendini UAC ile ikinci kez başlatır,
/// sonucu dosyadan okur; yükseltilmiş süreç iş bitince kapanır.
/// </summary>
public sealed class ElevationService(AppPaths paths, IAppLog log)
{
    private const string RequestFile = "istek.json", ResultFile = "sonuc.json", ProgressFile = "ilerleme.txt", CancelFile = "iptal";

    public static bool IsElevated { get; } = CheckElevated();

    private static bool CheckElevated()
    {
        try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        catch (Exception ex) when (ex is System.Security.SecurityException or PlatformNotSupportedException) { return false; }
    }

    public async Task<AdminResult> RunAsync(AdminTask task, IReadOnlyDictionary<string, string>? args = null, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        args ??= new Dictionary<string, string>();
        log.Info($"Yönetici görevi istendi: {task}");
        AdminResult result;
        if (IsElevated)
        {
            result = await AdminTasks.ExecuteAsync(task, args, t => progress?.Report(t), ct);
        }
        else
        {
            var folder = Path.Combine(paths.Tasks, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try { result = await RunHelperAsync(task, args, folder, progress, ct); }
            finally { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        log.Info($"Yönetici görevi bitti: {task} → {(result.Success ? "başarılı" : "başarısız")}: {result.Message}");
        return result;
    }

    private static async Task<AdminResult> RunHelperAsync(AdminTask task, IReadOnlyDictionary<string, string> args, string folder, IProgress<string>? progress, CancellationToken ct)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, RequestFile), JsonSerializer.Serialize(args), ct);
        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"--elevated {task} \"{folder}\"",
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return new(false, "Yönetici izni verilmedi, işlem yapılmadı.", Cancelled: true); }
        catch (Win32Exception ex) { return new(false, "Yönetici izniyle başlatılamadı: " + ex.Message); }
        if (process is null) return new(false, "Yardımcı süreç başlatılamadı.");

        using (process)
        {
            using var _ = ct.Register(() => { try { File.WriteAllText(Path.Combine(folder, CancelFile), ""); } catch (IOException) { } });
            long position = 0;
            while (!process.HasExited)
            {
                await Task.Delay(400, CancellationToken.None);
                position = Forward(position);
            }
            Forward(position);
            var path = Path.Combine(folder, ResultFile);
            if (!File.Exists(path)) return new(false, "Yardımcı süreç sonuç bildirmeden kapandı.");
            return JsonSerializer.Deserialize<AdminResult>(await File.ReadAllTextAsync(path, CancellationToken.None)) ?? new(false, "Sonuç okunamadı.");
        }

        long Forward(long from)
        {
            try
            {
                using var s = new FileStream(Path.Combine(folder, ProgressFile), FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (s.Length <= from) return from;
                s.Seek(from, SeekOrigin.Begin);
                var buffer = new byte[s.Length - from];
                s.ReadExactly(buffer);
                progress?.Report(Encoding.UTF8.GetString(buffer));
                return from + buffer.Length;
            }
            catch (IOException) { return from; }
        }
    }

    /// <summary>Yükseltilmiş ikinci süreçte çalışan giriş noktası.</summary>
    public static async Task<int> HelperMainAsync(string taskName, string folder)
    {
        if (!Enum.TryParse<AdminTask>(taskName, out var task) || !Enum.IsDefined(task) || !Directory.Exists(folder)) return 2;
        using var cts = new CancellationTokenSource();
        using var timer = new Timer(_ => { if (File.Exists(Path.Combine(folder, CancelFile))) cts.Cancel(); }, null, 500, 500);
        AdminResult result;
        try
        {
            var args = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(Path.Combine(folder, RequestFile))) ?? [];
            await using var stream = new FileStream(Path.Combine(folder, ProgressFile), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            void Write(string t) { lock (stream) { stream.Write(Encoding.UTF8.GetBytes(t)); stream.Flush(); } }
            result = await AdminTasks.ExecuteAsync(task, args, Write, cts.Token);
        }
        catch (Exception ex) { result = new(false, "Beklenmeyen hata: " + ex.Message, Severity: Severity.Warning); }
        AtomicFile.WriteAllText(Path.Combine(folder, ResultFile), JsonSerializer.Serialize(result));
        return result.Success ? 0 : 1;
    }

    /// <summary>Uygulamanın tamamını yönetici olarak yeniden başlatır (sıcaklık, FPS gibi sürekli yetki isteyen özellikler için).</summary>
    public static bool RestartElevated(string page)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", Arguments = $"--page {page} --wait-for {Environment.ProcessId}" });
            return p is not null;
        }
        catch (Win32Exception) { return false; }
    }
}

internal static class AdminTasks
{
    public static async Task<AdminResult> ExecuteAsync(AdminTask task, IReadOnlyDictionary<string, string> args, Action<string> progress, CancellationToken ct)
    {
        if (!ElevationService.IsElevated) return new(false, "Bu görev yönetici izni gerektiriyor.");
        switch (task)
        {
            case AdminTask.SfcVerify: return await Sfc("/verifyonly");
            case AdminTask.SfcRepair: return await Sfc("/scannow");
            case AdminTask.DismCheck: return await Dism("/CheckHealth");
            case AdminTask.DismScan: return await Dism("/ScanHealth");
            case AdminTask.DismRepair: return await Dism("/RestoreHealth");
            case AdminTask.Reliability:
                var map = await Task.Run(DiskHealthService.ReadReliability, ct);
                return new(map.Count > 0, map.Count > 0 ? $"{map.Count} sürücüden ayrıntılı bilgi okundu." : "Sürücüler ayrıntılı SMART bilgisi vermedi.", Data: JsonSerializer.Serialize(map));
            case AdminTask.StartupToggle:
                return StartupService.SetMachine(args.GetValueOrDefault("source", ""), args.GetValueOrDefault("name", ""), args.GetValueOrDefault("enable") == "1");
            case AdminTask.DriverBackup:
            {
                var folder = args.GetValueOrDefault("folder", "");
                if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) return new(false, "Hedef klasör bulunamadı.");
                var r = await Run("pnputil.exe", ["/export-driver", "*", folder], 20);
                var count = Directory.GetFiles(folder, "*.inf", SearchOption.AllDirectories).Length;
                return Done(r, count > 0, count > 0 ? $"{count} sürücü paketi yedeklendi." : "Hiç sürücü yedeklenemedi.");
            }
            case AdminTask.DriverRestore:
            {
                var folder = args.GetValueOrDefault("folder", "");
                if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) return new(false, "Yedek klasörü bulunamadı.");
                if (!Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Any()) return new(false, "Bu klasörde sürücü paketi (.inf) yok.");
                // Windows her paketin imzasını kendisi doğrular; imzasız paket yüklenmez.
                var r = await Run("pnputil.exe", ["/add-driver", Path.Combine(folder, "*.inf"), "/subdirs", "/install"], 20);
                return Done(r, r.ExitCode is 0 or 3010 or 259, r.ExitCode switch
                {
                    0 => "Sürücü paketleri geri yüklendi.",
                    3010 => "Sürücüler geri yüklendi. Bilgisayarı yeniden başlatman gerekiyor.",
                    259 => "Paketler eklendi; aygıtlar zaten uygun sürücüyü kullanıyor.",
                    _ => $"Geri yükleme tamamlanamadı (kod {r.ExitCode}). Ayrıntı çıktıda.",
                });
            }
            case AdminTask.RestorePoint: return await Task.Run(CreateRestorePoint, ct);
            case AdminTask.OptimizeDrive:
            {
                var letter = args.GetValueOrDefault("letter", "");
                if (letter.Length != 2 || !char.IsAsciiLetter(letter[0]) || letter[1] != ':') return new(false, "Geçersiz sürücü harfi.");
                // /O: Windows ortama uygun işlemi seçer (SSD'de TRIM, HDD'de birleştirme).
                var r = await Run("defrag.exe", [letter, "/O", "/U"], 180);
                return Done(r, r.ExitCode == 0, r.ExitCode == 0 ? $"{letter} sürücüsü ortama uygun biçimde iyileştirildi." : $"Windows iyileştirmeyi tamamlayamadı (kod {r.ExitCode}).");
            }
            default: return new(false, "Bilinmeyen görev.");
        }

        async Task<ProcessResult> Run(string file, string[] a, int minutes, Encoding? enc = null) =>
            await ProcessRunner.RunAsync(ProcessRunner.System32(file), a, TimeSpan.FromMinutes(minutes), enc, progress, ct);

        async Task<AdminResult> Sfc(string arg)
        {
            var r = await Run("sfc.exe", [arg], 90, Encoding.Unicode); // sfc.exe UTF-16 yazar
            var (severity, message) = ToolOutput.InterpretSfc(r.Output);
            return Done(r, r.StartError is null, message, severity);
        }
        async Task<AdminResult> Dism(string arg)
        {
            var r = await Run("Dism.exe", ["/Online", "/Cleanup-Image", arg, "/English"], 120);
            var (severity, message) = ToolOutput.InterpretDism(r.Output, r.ExitCode);
            return Done(r, r.ExitCode == 0, message, severity);
        }
    }

    private static AdminResult Done(ProcessResult r, bool ok, string message, Severity severity = Severity.Information)
    {
        if (r.Cancelled) return new(false, "İşlem iptal edildi.", r.Output, Severity.Information, true);
        if (r.TimedOut) return new(false, "İşlem çok uzun sürdü ve durduruldu.", r.Output, Severity.Warning);
        if (r.StartError is not null) return new(false, "Windows aracı başlatılamadı: " + r.StartError, "", Severity.Warning);
        return new(ok, message, r.Output, ok ? severity : (Severity)Math.Max((int)severity, (int)Severity.Warning));
    }

    private static AdminResult CreateRestorePoint()
    {
        try
        {
            using var cls = new System.Management.ManagementClass(@"root\default", "SystemRestore", null);
            using var p = cls.GetMethodParameters("CreateRestorePoint");
            p["Description"] = "PC Doctor geri yükleme noktası";
            p["RestorePointType"] = 12; // MODIFY_SETTINGS
            p["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
            using var r = cls.InvokeMethod("CreateRestorePoint", p, null);
            var code = Convert.ToInt32(r["ReturnValue"]);
            return code == 0
                ? new(true, "Sistem geri yükleme noktası isteği Windows'a iletildi. (Windows 24 saat içinde ikinci noktayı oluşturmayabilir.)")
                : new(false, code == 1058 ? "Sistem Koruması kapalı. “Geri yükleme noktası oluştur” ayarından C: için açabilirsin." : $"Windows geri yükleme noktası oluşturamadı (kod {code}).");
        }
        catch (Exception ex) { return new(false, "Geri yükleme noktası oluşturulamadı: " + ex.Message); }
    }
}
