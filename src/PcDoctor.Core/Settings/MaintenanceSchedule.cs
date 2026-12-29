namespace PcDoctor.Core.Settings;

/// <summary>Zamanlanmış bakımın ne zaman çalışacağını hesaplayan saf fonksiyonlar.</summary>
public static class MaintenanceSchedule
{
    /// <summary>Verilen andan önceki (ya da ona eşit) en son planlı zaman.</summary>
    public static DateTime PreviousSlot(AppSettings s, DateTime now)
    {
        var slot = now.Date.AddHours(s.MaintenanceHour);
        if (s.Frequency == MaintenanceFrequency.Weekly)
            slot = slot.AddDays(-(((int)now.DayOfWeek - (int)s.MaintenanceDay + 7) % 7));
        var step = s.Frequency == MaintenanceFrequency.Weekly ? 7 : 1;
        return slot > now ? slot.AddDays(-step) : slot;
    }

    public static DateTime? NextRun(AppSettings s, DateTime now)
    {
        if (!s.MaintenanceEnabled) return null;
        return IsDue(s, now) ? now : PreviousSlot(s, now).AddDays(s.Frequency == MaintenanceFrequency.Weekly ? 7 : 1);
    }

    /// <summary>Uygulama kapalıyken kaçırılan bakım, bir sonraki açılışta bir kez çalışır.</summary>
    public static bool IsDue(AppSettings s, DateTime now)
    {
        if (!s.MaintenanceEnabled) return false;
        // İlk kez açıldığında hemen çalışmaz, sıradaki planlı saati bekler.
        if (s.LastMaintenance is not { } last) return false;
        return last < PreviousSlot(s, now);
    }
}
