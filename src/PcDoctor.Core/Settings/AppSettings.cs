using System.Text.Json;
using System.Text.Json.Serialization;
using PcDoctor.Core.Common;

namespace PcDoctor.Core.Settings;

public enum MaintenanceFrequency { Daily, Weekly }
public enum OptimizationMode { Manual, Controlled, Automatic }

public sealed class AppSettings
{
    // Görünüm
    public string Theme { get; set; } = "koyu";
    public string Accent { get; set; } = "nabiz";
    public bool Animations { get; set; } = true;
    public string Language { get; set; } = "tr-TR";

    // İzleme
    public bool MonitoringEnabled { get; set; } = true;
    public int RefreshSeconds { get; set; } = 2;
    public int CpuTempLimit { get; set; } = 90;
    public int GpuTempLimit { get; set; } = 85;
    public int RamLimit { get; set; } = 90;
    public int CpuLoadLimit { get; set; } = 95;

    // Başlangıç ve tepsi
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; }

    // Bildirimler
    public bool NotificationsEnabled { get; set; } = true;
    public bool TemperatureAlerts { get; set; } = true;
    public bool UsageAlerts { get; set; }
    public bool CleanupReminders { get; set; } = true;
    public bool DiagnosticReminders { get; set; } = true;

    // Zamanlanmış bakım (isteğe bağlı, varsayılan kapalı)
    public bool MaintenanceEnabled { get; set; }
    public MaintenanceFrequency Frequency { get; set; } = MaintenanceFrequency.Weekly;
    public DayOfWeek MaintenanceDay { get; set; } = DayOfWeek.Sunday;
    public int MaintenanceHour { get; set; } = 13;
    public bool CheckOnStartup { get; set; }
    public bool AutoCleanupEnabled { get; set; }
    public DateTime? LastMaintenance { get; set; }

    // Temizlik
    public List<string> CleanupCategories { get; set; } = ["user-temp", "crash-dumps"];
    public int TempFileMinAgeHours { get; set; } = 24;
    public DateTime? LastCleanup { get; set; }

    // Diğer
    public string? ReportFolder { get; set; }
    public OptimizationMode OptimizationMode { get; set; } = OptimizationMode.Manual;
    public bool PublicIpConsent { get; set; }
    public bool SpeedTestConsent { get; set; }

    /// <summary>Elle bozulmuş ya da eski sürümden kalmış değerleri güvenli aralığa çeker.</summary>
    public AppSettings Normalize()
    {
        Theme = Theme is "koyu" or "gece" ? Theme : "koyu";
        Accent = Accent is "nabiz" or "buz" or "kehribar" ? Accent : "nabiz";
        Language = "tr-TR";
        RefreshSeconds = Math.Clamp(RefreshSeconds, 1, 30);
        CpuTempLimit = Math.Clamp(CpuTempLimit, 50, 105);
        GpuTempLimit = Math.Clamp(GpuTempLimit, 50, 105);
        RamLimit = Math.Clamp(RamLimit, 50, 99);
        CpuLoadLimit = Math.Clamp(CpuLoadLimit, 50, 100);
        MaintenanceHour = Math.Clamp(MaintenanceHour, 0, 23);
        TempFileMinAgeHours = Math.Clamp(TempFileMinAgeHours, 1, 720);
        if (!Enum.IsDefined(Frequency)) Frequency = MaintenanceFrequency.Weekly;
        if (!Enum.IsDefined(MaintenanceDay)) MaintenanceDay = DayOfWeek.Sunday;
        if (!Enum.IsDefined(OptimizationMode)) OptimizationMode = OptimizationMode.Manual;
        CleanupCategories = (CleanupCategories ?? []).Distinct().ToList();
        return this;
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly AppPaths _paths;
    private readonly IAppLog? _log;
    private readonly Lock _gate = new();

    public SettingsStore(AppPaths paths, IAppLog? log = null)
    {
        _paths = paths;
        _log = log;
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    /// <summary>Son yüklemede ayar dosyası bozuk bulunduysa yedeğinin yolu.</summary>
    public string? RecoveredFrom { get; private set; }

    public event Action<AppSettings>? Changed;

    private AppSettings Load()
    {
        if (!File.Exists(_paths.Settings)) return new AppSettings();
        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_paths.Settings), Json);
            return (loaded ?? new AppSettings()).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Bozuk dosyayı silmek yerine kenara koy, varsayılanlarla devam et.
            var backup = _paths.Settings + ".bozuk";
            try { File.Copy(_paths.Settings, backup, true); RecoveredFrom = backup; } catch (IOException) { }
            _log?.Warn($"Ayar dosyası okunamadı, varsayılanlar yüklendi: {ex.Message}");
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Error("Ayar dosyasına erişilemedi", ex);
            return new AppSettings();
        }
    }

    public bool Save()
    {
        bool ok;
        lock (_gate)
        {
            Current.Normalize();
            try { AtomicFile.WriteAllText(_paths.Settings, JsonSerializer.Serialize(Current, Json)); ok = true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log?.Error("Ayarlar kaydedilemedi", ex); ok = false; }
        }
        Changed?.Invoke(Current);
        return ok;
    }

    public void Reset()
    {
        Current = new AppSettings();
        Save();
    }
}
