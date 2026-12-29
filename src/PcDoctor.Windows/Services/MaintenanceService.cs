using PcDoctor.Core.Cleanup;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Settings;

namespace PcDoctor.Windows.Services;

/// <summary>
/// İsteğe bağlı bakım. Yalnızca denetler ve (kullanıcı ayrıca açtıysa) otomatik temizliğe uygun işaretlenmiş
/// güvenli kategorileri temizler. Windows ayarı değiştirmez.
/// </summary>
public sealed class MaintenanceService(SettingsStore settings, DiagnosticsService diagnostics, CleanupEngine cleanup, HistoryStore history, IAppLog log)
{
    private int _running;

    public event Action<string, string>? Notify;

    public static List<CleanupCategory> AutomaticCategories(AppSettings s) =>
        CleanupCatalog.Build(s.TempFileMinAgeHours).Where(c => c is { AllowAutomatic: true, RequiresAdmin: false } && s.CleanupCategories.Contains(c.Id)).ToList();

    public async Task TickAsync(DateTime now, CancellationToken ct = default)
    {
        var s = settings.Current;
        if (s is { MaintenanceEnabled: true, LastMaintenance: null }) { s.LastMaintenance = now; settings.Save(); return; }
        if (MaintenanceSchedule.IsDue(s, now)) await RunAsync(ct);
    }

    public async Task<string?> RunAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return null;
        try
        {
            var s = settings.Current;
            s.LastMaintenance = DateTime.Now;
            settings.Save();
            log.Info("Zamanlanmış bakım başladı");
            var result = await diagnostics.RunAsync(ct: ct);
            var issues = result.Findings.Count(f => f.Severity >= Severity.Warning);
            long freed = 0;
            if (s.AutoCleanupEnabled)
                foreach (var c in AutomaticCategories(s))
                {
                    var r = await Task.Run(() => cleanup.Delete(cleanup.Scan(c, ct), ct: ct), ct);
                    freed += r.FreedBytes;
                    if (r.Deleted > 0) history.Add(new HistoryEntry(DateTime.Now, HistoryKind.Cleanup, c.Title + " (otomatik)", $"{r.Deleted} dosya silindi, {r.Skipped} atlandı", r.FreedBytes));
                }
            var text = (issues == 0 ? "Uyarı bulunmadı." : $"{issues} konu ilgini bekliyor.") + (freed > 0 ? $" {Tr.Bytes(freed)} alan boşaldı." : "");
            history.Add(new HistoryEntry(DateTime.Now, HistoryKind.Maintenance, "Zamanlanmış bakım", text, freed));
            Notify?.Invoke("Bakım tamamlandı", text);
            return text;
        }
        finally { Interlocked.Exchange(ref _running, 0); }
    }

    /// <summary>Uzun süredir yapılmamış temizlik ve tarama için hatırlatma metni; gerek yoksa null.</summary>
    public string? Reminder(DateTime now)
    {
        var s = settings.Current;
        if (!s.NotificationsEnabled) return null;
        if (s.DiagnosticReminders && diagnostics.Last is { } last && (now - last.Time).TotalDays > 30) return "Son tam taramanın üzerinden 30 günden fazla geçti.";
        if (s.CleanupReminders && s.LastCleanup is { } c && (now - c).TotalDays > 30) return "Son temizliğin üzerinden 30 günden fazla geçti.";
        return null;
    }
}
