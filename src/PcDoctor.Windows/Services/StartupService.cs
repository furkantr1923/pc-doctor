using Microsoft.Win32;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Security;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record StartupItem(string Name, string Command, string? Program, string Source, string SourceText, bool Enabled, bool Missing, string Publisher)
{
    public bool NeedsAdmin => Source is "HKLM" or "HKLM32" or "CommonFolder";
}

/// <summary>
/// Başlangıç uygulamaları. Açma/kapama, Görev Yöneticisi'nin "Başlangıç" sekmesiyle aynı kaydı (StartupApproved)
/// kullanır: girdi silinmez, yalnızca kapalı işaretlenir; Görev Yöneticisi'nden de görülür ve geri açılabilir.
/// </summary>
public sealed class StartupService(ElevationService elevation, ChangeJournal journal, IAppLog log)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private static readonly (string Source, RegistryKey Hive, string Path, string Approved, string Text)[] Keys =
    [
        ("HKCU", Registry.CurrentUser, Run, Approved + "Run", "Bu kullanıcı"),
        ("HKLM", Registry.LocalMachine, Run, Approved + "Run", "Tüm kullanıcılar"),
        ("HKLM32", Registry.LocalMachine, Run32, Approved + "Run32", "Tüm kullanıcılar (32 bit)"),
    ];

    public Task<List<StartupItem>> ListAsync() => Task.Run(List);

    public static List<StartupItem> List()
    {
        var list = new List<StartupItem>();
        foreach (var k in Keys)
        {
            try
            {
                using var key = k.Hive.OpenSubKey(k.Path);
                if (key is null) continue;
                foreach (var name in key.GetValueNames().Where(n => n.Length > 0))
                    if (key.GetValue(name)?.ToString() is { Length: > 0 } command)
                        list.Add(Build(name, command, k.Source, k.Text, IsEnabled(k.Hive, k.Approved, name)));
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        AddFolder(Environment.SpecialFolder.Startup, Registry.CurrentUser, "UserFolder", "Başlangıç klasörü");
        AddFolder(Environment.SpecialFolder.CommonStartup, Registry.LocalMachine, "CommonFolder", "Ortak başlangıç klasörü");
        return list.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        void AddFolder(Environment.SpecialFolder folder, RegistryKey hive, string source, string text)
        {
            var path = Environment.GetFolderPath(folder);
            if (!Directory.Exists(path)) return;
            foreach (var file in Directory.EnumerateFiles(path).Where(f => !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                list.Add(new StartupItem(Path.GetFileName(file), file, file, source, text, IsEnabled(hive, Approved + "StartupFolder", Path.GetFileName(file)), false, "—"));
        }
    }

    private static StartupItem Build(string name, string command, string source, string text, bool enabled)
    {
        var program = Validation.SplitCommand(command)?.Program;
        var publisher = "—";
        // Yalnızca tam yolu verilmiş ve gerçekten bulunmayan program "bozuk" sayılır.
        var missing = program is not null && Path.IsPathFullyQualified(program) && !File.Exists(program);
        if (program is not null && File.Exists(program))
            try { publisher = System.Diagnostics.FileVersionInfo.GetVersionInfo(program).CompanyName is { Length: > 0 } c ? c : "—"; } catch (IOException) { }
        return new StartupItem(name, command, program, source, text, enabled, missing, publisher);
    }

    /// <summary>İlk bayt çift ise açık (02, 06), tek ise kapalıdır (03, 07). Kayıt yoksa açıktır.</summary>
    internal static bool IsEnabledValue(byte[]? value) => value is not { Length: > 0 } || (value[0] & 1) == 0;

    private static bool IsEnabled(RegistryKey hive, string path, string name) => IsEnabledValue(Reg.Get(hive, path, name) as byte[]);

    internal static byte[] BuildValue(bool enable, DateTime now)
    {
        var value = new byte[12];
        value[0] = (byte)(enable ? 2 : 3);
        if (!enable) BitConverter.GetBytes(now.ToFileTimeUtc()).CopyTo(value, 4);
        return value;
    }

    private static (RegistryKey Hive, string Path) Location(string source) => source switch
    {
        "HKCU" => (Registry.CurrentUser, Approved + "Run"),
        "HKLM" => (Registry.LocalMachine, Approved + "Run"),
        "HKLM32" => (Registry.LocalMachine, Approved + "Run32"),
        "UserFolder" => (Registry.CurrentUser, Approved + "StartupFolder"),
        "CommonFolder" => (Registry.LocalMachine, Approved + "StartupFolder"),
        _ => throw new ArgumentException("Bilinmeyen kaynak", nameof(source)),
    };

    private static void Write(string source, string name, bool enable)
    {
        var (hive, path) = Location(source);
        using var key = hive.CreateSubKey(path, writable: true);
        key.SetValue(name, BuildValue(enable, DateTime.UtcNow), RegistryValueKind.Binary);
    }

    /// <summary>Yükseltilmiş süreçte çağrılır; yalnızca gerçekten var olan bir başlangıç girdisi değiştirilebilir.</summary>
    internal static AdminResult SetMachine(string source, string name, bool enable)
    {
        if (source is not ("HKLM" or "HKLM32" or "CommonFolder") || !List().Any(i => i.Source == source && i.Name == name)) return new(false, "Başlangıç girdisi bulunamadı.");
        try { Write(source, name, enable); return new(true, enable ? "Açıldı." : "Kapatıldı."); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return new(false, ex.Message); }
    }

    public async Task<OperationResult> SetEnabledAsync(string source, string name, bool enable, bool record = true)
    {
        if (!List().Any(i => i.Source == source && i.Name == name)) return OperationResult.Fail("Başlangıç girdisi artık yok.");
        if (source is "HKCU" or "UserFolder")
        {
            try { Write(source, name, enable); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return OperationResult.Fail("Değiştirilemedi: " + ex.Message); }
        }
        else
        {
            var r = await elevation.RunAsync(AdminTask.StartupToggle, new Dictionary<string, string> { ["source"] = source, ["name"] = name, ["enable"] = enable ? "1" : "0" });
            if (!r.Success) return r.Cancelled ? OperationResult.Cancel(r.Message) : OperationResult.Fail(r.Message);
        }
        if (record) journal.Record("startup", source + "|" + name, $"Başlangıç: {name}", enable ? "Kapalı" : "Açık", enable ? "Açık" : "Kapalı");
        log.Info($"Başlangıç girdisi {(enable ? "açıldı" : "kapatıldı")}: {name} ({source})");
        return OperationResult.Ok($"“{name}” Windows ile birlikte artık {(enable ? "açılacak" : "açılmayacak")}.");
    }
}

/// <summary>PC Doctor'un kendi "Windows ile başlat" ayarı.</summary>
public static class AutoStart
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Set(bool enable, bool minimized)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run, writable: true);
            if (enable) key.SetValue("PC Doctor", $"\"{Environment.ProcessPath}\"{(minimized ? " --tray" : "")}");
            else key.DeleteValue("PC Doctor", throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return false; }
    }
}
