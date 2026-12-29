using System.Reflection;
using System.Windows;
using PcDoctor.Core.Cleanup;
using PcDoctor.Core.Reports;
using PcDoctor.Core.Security;
using PcDoctor.Core.Storage;

namespace PcDoctor.App.Shell;

/// <summary>Uygulamanın bütün servislerinin kurulduğu tek yer (composition root).</summary>
public sealed class Host : IDisposable
{
    public Host(AppPaths paths)
    {
        Paths = paths;
        Log = new AppLog(paths);
        Settings = new SettingsStore(paths, Log);
        History = new HistoryStore(paths);
        Journal = new ChangeJournal(paths);
        Elevation = new ElevationService(paths, Log);
        Info = new SystemInfoService();
        Disks = new DiskHealthService();
        Startup = new StartupService(Elevation, Journal, Log);
        Security = new SecurityService(Log);
        Network = new NetworkService();
        Monitor = new MonitorService(Settings, () => new MetricsSampler(ElevationService.IsElevated, Log), Log);
        Performance = new PerformanceService(Startup, Journal, Log);
        Drivers = new DriverService(Elevation);
        Diagnostics = new DiagnosticsService(Info, Disks, Startup, Security, Network, Monitor, paths, History, Log);
        Cleanup = new CleanupEngine(Log);
        Analyzer = new StorageAnalyzer();
        Inspector = new FileInspector(new SignatureVerifier());
        Quarantine = new QuarantineStore(paths, CleanupCatalog.SystemGuard, Log);
        Fps = new FpsMonitor(Log);
        Maintenance = new MaintenanceService(Settings, Diagnostics, Cleanup, History, Log);
        Reports = new ReportBuilder(Info, Disks, Diagnostics, Security, Monitor, History, Journal, Version);
    }

    public static string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    public AppPaths Paths { get; }
    public AppLog Log { get; }
    public SettingsStore Settings { get; }
    public HistoryStore History { get; }
    public ChangeJournal Journal { get; }
    public ElevationService Elevation { get; }
    public SystemInfoService Info { get; }
    public DiskHealthService Disks { get; }
    public StartupService Startup { get; }
    public SecurityService Security { get; }
    public NetworkService Network { get; }
    public MonitorService Monitor { get; }
    public PerformanceService Performance { get; }
    public DriverService Drivers { get; }
    public DiagnosticsService Diagnostics { get; }
    public CleanupEngine Cleanup { get; }
    public StorageAnalyzer Analyzer { get; }
    public FileInspector Inspector { get; }
    public QuarantineStore Quarantine { get; }
    public FpsMonitor Fps { get; }
    public MaintenanceService Maintenance { get; }
    public ReportBuilder Reports { get; }

    public string ReportFolder => Settings.Current.ReportFolder is { Length: > 0 } f ? f
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PC Doctor Raporları");

    public static void RegisterReportFonts()
    {
        static byte[] Read(string name)
        {
            using var s = Application.GetResourceStream(new Uri($"pack://application:,,,/PCDoctor;component/Assets/Fonts/{name}"))!.Stream;
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
        ReportFonts.Register(Read("IBMPlexSans-Regular.ttf"), Read("IBMPlexSans-SemiBold.ttf"));
    }

    public void Dispose()
    {
        Fps.Dispose();
        Monitor.Dispose();
        Network.Dispose();
    }
}
