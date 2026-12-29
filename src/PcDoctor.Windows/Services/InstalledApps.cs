using System.Globalization;
using Microsoft.Win32;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record InstalledApp(string Name, string Version, string Publisher, long? Size, DateTime? InstallDate, string UninstallCommand);

public static class InstalledApps
{
    private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", Key32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static Task<List<InstalledApp>> ListAsync() => Task.Run(() =>
    {
        var apps = new List<InstalledApp>();
        foreach (var (hive, root) in new[] { (Registry.LocalMachine, Key), (Registry.LocalMachine, Key32), (Registry.CurrentUser, Key) })
            foreach (var sub in Reg.Sub(hive, root))
            {
                var p = root + "\\" + sub;
                // Windows'un kendi "Programlar ve Özellikler" listesiyle aynı kurallar.
                if (Reg.Str(hive, p, "DisplayName") is not { } name || Reg.Int(hive, p, "SystemComponent") == 1 || Reg.Str(hive, p, "ParentKeyName") is not null || Reg.Str(hive, p, "UninstallString") is not { } command) continue;
                apps.Add(new InstalledApp(name, Reg.Str(hive, p, "DisplayVersion") ?? "—", Reg.Str(hive, p, "Publisher") ?? "—",
                    Reg.Int(hive, p, "EstimatedSize") is { } kb and > 0 ? kb * 1024L : null,
                    DateTime.TryParseExact(Reg.Str(hive, p, "InstallDate"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null, command));
            }
        return apps.DistinctBy(a => (a.Name, a.Version)).OrderByDescending(a => a.Size ?? 0).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    /// <summary>Programın kendi kaldırma sihirbazını başlatır; sessiz kaldırma yapılmaz, son karar kullanıcıdadır.</summary>
    public static OperationResult Uninstall(InstalledApp app)
    {
        if (Validation.SplitCommand(app.UninstallCommand) is not { } c) return OperationResult.Fail("Kaldırma komutu okunamadı. Windows Ayarları'ndan kaldırabilirsin.");
        var args = c.Program.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase) || c.Program.Equals("msiexec", StringComparison.OrdinalIgnoreCase)
            ? c.Arguments.Replace("/I", "/X", StringComparison.OrdinalIgnoreCase) : c.Arguments;
        return ProcessRunner.Open(c.Program, args) ? OperationResult.Ok($"“{app.Name}” kaldırma sihirbazı açıldı.") : OperationResult.Fail("Kaldırma sihirbazı açılamadı ya da izin verilmedi.");
    }
}
