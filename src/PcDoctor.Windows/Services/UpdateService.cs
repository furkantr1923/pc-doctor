using Microsoft.Win32;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record PendingUpdate(string Title, bool IsDriver, string? Provider, DateTime? DriverDate);
public sealed record UpdateStatus(DateTime? LastInstall, DateTime? LastSearch, bool RebootPending, IReadOnlyList<PendingUpdate>? Pending, string? Error);

/// <summary>Windows Update Agent (WUA) resmî COM arabirimi. Yalnızca okur; güncelleme indirmez, kurmaz.</summary>
public static class UpdateService
{
    public static bool RebootPending =>
        Reg.Exists(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")
        || Reg.Exists(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");

    /// <param name="online">false: Windows'un son aramasının önbelleği; true: Windows Update sunucusuna sorulur.</param>
    public static Task<UpdateStatus> GetAsync(bool online = false) => Task.Run(() =>
    {
        DateTime? install = null, search = null;
        try
        {
            if (Type.GetTypeFromProgID("Microsoft.Update.AutoUpdate") is { } autoType)
            {
                dynamic results = ((dynamic)Activator.CreateInstance(autoType)!).Results;
                install = Date(results.LastInstallationSuccessDate);
                search = Date(results.LastSearchSuccessDate);
            }
            if (Type.GetTypeFromProgID("Microsoft.Update.Session") is not { } sessionType) return new UpdateStatus(install, search, RebootPending, null, "Windows Update hizmetine ulaşılamadı");
            dynamic session = Activator.CreateInstance(sessionType)!;
            session.ClientApplicationID = "PC Doctor";
            dynamic searcher = session.CreateUpdateSearcher();
            searcher.Online = online;
            dynamic updates = searcher.Search("IsInstalled=0 and IsHidden=0").Updates;
            var pending = new List<PendingUpdate>();
            for (var i = 0; i < (int)updates.Count; i++)
            {
                dynamic u = updates.Item(i);
                var driver = (int)u.Type == 2;
                pending.Add(new PendingUpdate((string)u.Title, driver, driver ? (string?)u.DriverProvider : null, driver ? Date(u.DriverVerDate) : null));
            }
            return new UpdateStatus(install, search, RebootPending, pending, null);
        }
        catch (Exception ex) { return new UpdateStatus(install, search, RebootPending, null, ex.Message.Trim()); }
    });

    private static DateTime? Date(object? value) => value is DateTime { Year: > 2000 } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : null;
}
