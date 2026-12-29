using PcDoctor.App.Controls;

namespace PcDoctor.App.ViewModels;

public sealed partial class CategoryToggle(string id, string name, bool on, Action<string, bool> changed) : ObservableObject
{
    public string Name { get; } = name;
    [ObservableProperty] private bool _isOn = on;
    partial void OnIsOnChanged(bool value) => changed(id, value);
}

public sealed partial class SettingsViewModel : PageViewModel
{
    public SettingsViewModel(Host host, IShell shell) : base(host, shell, "settings", "Ayarlar", "Değişiklikler anında kaydedilir", "Settings")
        => Tabs = ["Genel", "İzleme ve uyarılar", "Zamanlanmış bakım", "Temizlik ve raporlar", "Gizlilik ve günlük"];

    private AppSettings S => Host.Settings.Current;
    private void Set(Action change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        change();
        if (!Host.Settings.Save()) Shell.Toast("Ayar kaydedilemedi. Diskte yer olduğundan emin ol.", Severity.Warning);
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(NextRun));
    }

    // Genel
    public string[] Themes { get; } = ThemeManager.Themes.Select(t => t.Name).ToArray();
    public string[] Accents { get; } = ThemeManager.Accents.Select(t => t.Name).ToArray();
    public string[] Languages { get; } = ["Türkçe"];
    public int Theme { get => Math.Max(0, Array.FindIndex(ThemeManager.Themes, t => t.Id == S.Theme)); set => Set(() => { S.Theme = ThemeManager.Themes[Math.Max(0, value)].Id; ThemeManager.Apply(S.Theme, S.Accent); }); }
    public int Accent { get => Math.Max(0, Array.FindIndex(ThemeManager.Accents, t => t.Id == S.Accent)); set => Set(() => { S.Accent = ThemeManager.Accents[Math.Max(0, value)].Id; ThemeManager.Apply(S.Theme, S.Accent); }); }
    public bool Animations { get => S.Animations; set => Set(() => { S.Animations = value; RingGauge.Animate = value; }); }
    public bool StartWithWindows { get => S.StartWithWindows; set => Set(() => ApplyAutoStart(value, S.StartMinimized)); }
    public bool StartMinimized { get => S.StartMinimized; set => Set(() => ApplyAutoStart(S.StartWithWindows, value)); }
    public bool CloseToTray { get => S.CloseToTray; set => Set(() => S.CloseToTray = value); }

    private void ApplyAutoStart(bool on, bool minimized)
    {
        if (AutoStart.Set(on, minimized)) (S.StartWithWindows, S.StartMinimized) = (on, minimized);
        else Shell.Toast("Windows başlangıç ayarı değiştirilemedi.", Severity.Warning);
    }

    // İzleme
    public bool MonitoringEnabled { get => S.MonitoringEnabled; set => Set(() => { S.MonitoringEnabled = value; if (value) Host.Monitor.Start(); else Task.Run(Host.Monitor.Stop); }); }
    public int[] RefreshChoices => HardwareViewModel.RefreshOptions;
    public int RefreshSeconds { get => S.RefreshSeconds; set => Set(() => S.RefreshSeconds = value); }
    public bool NotificationsEnabled { get => S.NotificationsEnabled; set => Set(() => S.NotificationsEnabled = value); }
    public bool TemperatureAlerts { get => S.TemperatureAlerts; set => Set(() => S.TemperatureAlerts = value); }
    public bool UsageAlerts { get => S.UsageAlerts; set => Set(() => S.UsageAlerts = value); }
    public double CpuTempLimit { get => S.CpuTempLimit; set => Set(() => S.CpuTempLimit = (int)value); }
    public double GpuTempLimit { get => S.GpuTempLimit; set => Set(() => S.GpuTempLimit = (int)value); }
    public double RamLimit { get => S.RamLimit; set => Set(() => S.RamLimit = (int)value); }
    public double CpuLoadLimit { get => S.CpuLoadLimit; set => Set(() => S.CpuLoadLimit = (int)value); }
    public bool CleanupReminders { get => S.CleanupReminders; set => Set(() => S.CleanupReminders = value); }
    public bool DiagnosticReminders { get => S.DiagnosticReminders; set => Set(() => S.DiagnosticReminders = value); }

    // Bakım
    public bool MaintenanceEnabled { get => S.MaintenanceEnabled; set => Set(() => { S.MaintenanceEnabled = value; if (value) S.LastMaintenance = DateTime.Now; }); }
    public string[] Frequencies { get; } = ["Her gün", "Her hafta"];
    public int Frequency { get => (int)S.Frequency; set => Set(() => S.Frequency = (MaintenanceFrequency)Math.Max(0, value)); }
    public string[] Days { get; } = ["Pazar", "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi"];
    public int Day { get => (int)S.MaintenanceDay; set => Set(() => S.MaintenanceDay = (DayOfWeek)Math.Max(0, value)); }
    public string[] Hours { get; } = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToArray();
    public int Hour { get => S.MaintenanceHour; set => Set(() => S.MaintenanceHour = Math.Max(0, value)); }
    public bool CheckOnStartup { get => S.CheckOnStartup; set => Set(() => S.CheckOnStartup = value); }
    public bool AutoCleanupEnabled
    {
        get => S.AutoCleanupEnabled;
        set { if (value) _ = ConfirmAutoCleanup(); else Set(() => S.AutoCleanupEnabled = false); }
    }
    public IReadOnlyList<CategoryToggle> AutoCategories { get; private set; } = [];
    public string NextRun => Core.Settings.MaintenanceSchedule.NextRun(S, DateTime.Now) is { } n ? "Sıradaki bakım: " + Tr.DateTime(n) : "Zamanlanmış bakım kapalı.";

    private async Task ConfirmAutoCleanup()
    {
        var names = CleanupCatalog.Build(S.TempFileMinAgeHours).Where(c => c is { AllowAutomatic: true } && S.CleanupCategories.Contains(c.Id)).Select(c => c.Title).ToList();
        var ok = await Shell.ConfirmAsync(new("Bakımda otomatik temizlik yapılsın mı?", "Zamanlanmış bakım sırasında yalnızca aşağıdaki güvenli kategoriler sana sormadan temizlenir. Kategorileri değiştirebilirsin.", $"{S.TempFileMinAgeHours} saatten yeni dosyalara dokunulmaz.", RiskLevel.Low, "Aç", names, "Bu anahtarı kapatarak durdurabilirsin; silinen geçici dosyalar geri gelmez."));
        Set(() => S.AutoCleanupEnabled = ok, nameof(AutoCleanupEnabled));
    }

    // Temizlik ve raporlar
    public KeyValuePair<int, string>[] Ages { get; } = [new(6, "6 saat"), new(24, "24 saat"), new(72, "3 gün"), new(168, "7 gün"), new(720, "30 gün")];
    public int TempAge { get => S.TempFileMinAgeHours; set => Set(() => S.TempFileMinAgeHours = value); }
    public string ReportFolder => Host.ReportFolder;

    // Gizlilik
    public bool PublicIpConsent { get => S.PublicIpConsent; set => Set(() => S.PublicIpConsent = value); }
    public bool SpeedTestConsent { get => S.SpeedTestConsent; set => Set(() => S.SpeedTestConsent = value); }
    [ObservableProperty] private string _log = "";
    public string DataFolder => Host.Paths.Root;

    public override Task EnterAsync()
    {
        AutoCategories = CleanupCatalog.Build(S.TempFileMinAgeHours).Where(c => c.AllowAutomatic).Select(c => new CategoryToggle(c.Id, c.Title, S.CleanupCategories.Contains(c.Id), (id, on) =>
        {
            S.CleanupCategories.Remove(id);
            if (on) S.CleanupCategories.Add(id);
            Host.Settings.Save();
        })).ToList();
        Log = Host.Log.ReadRecent(300);
        OnPropertyChanged(string.Empty);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void PickReportFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Rapor klasörünü seç" };
        if (d.ShowDialog() == true) Set(() => S.ReportFolder = d.FolderName, nameof(ReportFolder));
    }
    [RelayCommand] private void RefreshLog() => Log = Host.Log.ReadRecent(300);
    [RelayCommand]
    private async Task ClearLog()
    {
        if (!await Shell.ConfirmAsync(new("Uygulama günlükleri silinsin mi?", "PC Doctor'un kendi işlem kayıtları silinir. Windows günlüklerine dokunulmaz.", "Geçmişte yapılan işlemlerin ayrıntısı kaybolur.", RiskLevel.Low, "Sil", Undo: "Geri alınamaz.", Danger: true))) return;
        Host.Log.Clear();
        Log = "";
        Shell.Toast("Günlükler silindi.");
    }
    [RelayCommand] private void OpenData() => ProcessRunner.Open(Host.Paths.Root);
    [RelayCommand]
    private async Task ResetSettings()
    {
        if (!await Shell.ConfirmAsync(new("Ayarlar sıfırlansın mı?", "Bütün tercihler ilk haline döner. Geçmiş, raporlar ve karantina korunur.", "Zamanlanmış bakım ve Windows ile başlatma kapanır.", RiskLevel.Low, "Sıfırla", Undo: "Geri alınamaz; ayarları yeniden seçmen gerekir."))) return;
        AutoStart.Set(false, false);
        Host.Settings.Reset();
        ThemeManager.Apply(S.Theme, S.Accent);
        RingGauge.Animate = S.Animations;
        await EnterAsync();
        Shell.Toast("Ayarlar sıfırlandı.");
    }
    [RelayCommand] private Task RunMaintenance() => RunAsync("Bakım çalışıyor…", async ct => { await Host.Maintenance.RunAsync(ct); OnPropertyChanged(nameof(NextRun)); });
}

public sealed class AboutViewModel(Host host, IShell shell) : PageViewModel(host, shell, "about", "PC Doctor Hakkında", "", "Info")
{
    public string Version => Host.Version;
    public string Runtime => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
    public IReadOnlyList<KeyValue> Libraries { get; } =
    [
        new("LibreHardwareMonitor", "İşlemci/fan sensörleri · MPL 2.0"), new("TraceEvent (Microsoft)", "FPS için Windows olay izleme · MIT"), new("PDFsharp / MigraDoc", "PDF raporlar · MIT"),
        new("CommunityToolkit.Mvvm", "Arayüz altyapısı · MIT"), new("IBM Plex", "Yazı tipi · SIL OFL 1.1"), new("Lucide", "Simgeler · ISC"),
    ];
}
