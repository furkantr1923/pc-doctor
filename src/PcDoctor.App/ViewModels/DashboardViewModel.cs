namespace PcDoctor.App.ViewModels;

public sealed partial class DashboardViewModel : PageViewModel
{
    public DashboardViewModel(Host host, IShell shell, LiveMetrics live) : base(host, shell, "dashboard", "Genel Bakış", "Bilgisayarının anlık durumu", "Dashboard")
    {
        Live = live;
        host.Diagnostics.Completed += _ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(ShowLast);
        ShowLast();
    }

    public LiveMetrics Live { get; }

    [ObservableProperty] private double _score = double.NaN;
    [ObservableProperty] private string _scoreText = "—";
    [ObservableProperty] private Severity? _scoreSeverity;
    [ObservableProperty] private string _scoreSummary = "Henüz tarama yapılmadı";
    [ObservableProperty] private string _lastScan = "Puanı görmek için sistem taramasını başlat.";
    [ObservableProperty] private IReadOnlyList<Finding> _attention = [];
    [ObservableProperty] private bool _hasScan;
    [ObservableProperty] private string _windows = "…";
    [ObservableProperty] private string _machine = "…";
    [ObservableProperty] private string _storage = "…";
    [ObservableProperty] private double _storagePercent;
    [ObservableProperty] private string _securityText = "Denetleniyor…";
    [ObservableProperty] private Severity _securitySeverity = Severity.Information;
    [ObservableProperty] private string _recycleBin = "—";

    private bool _loaded;

    public override async Task EnterAsync()
    {
        ShowLast();
        Live.Refresh();
        var system = DiskHealthService.Volumes();
        var main = system.FirstOrDefault(v => string.Equals(v.Letter, Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) ?? system.FirstOrDefault();
        Storage = main is null ? Reading.UnsupportedText : $"{main.Letter} {Tr.Bytes(main.Free)} boş";
        StoragePercent = main?.UsedPercent ?? 0;
        if (_loaded) return;
        _loaded = true;
        var hw = await Host.Info.GetAsync();
        Windows = hw.Windows;
        Machine = string.Join(" · ", new[] { hw.Cpu.Name, hw.Gpus.OrderByDescending(g => g.MemoryBytes ?? 0).FirstOrDefault()?.Name, hw.MemoryBytes > 0 ? Tr.Bytes(hw.MemoryBytes) : null }.Where(x => x is not null && x != Reading.UnsupportedText));
        await RefreshSecurity();
    }

    private async Task RefreshSecurity()
    {
        var o = await Host.Security.GetOverviewAsync();
        SecuritySeverity = o.Worst;
        var bad = o.Checks.Count(c => c.Severity >= Severity.Warning);
        SecurityText = bad > 0 ? $"{bad} konu ilgini bekliyor" : o.Defender.Available || o.OtherAntivirus.Count > 0 ? "Koruma etkin" : "Durum okunamadı";
    }

    private void ShowLast()
    {
        if (Host.Diagnostics.Last is not { } r) return;
        HasScan = true;
        Score = r.Score?.Overall ?? double.NaN;
        ScoreText = r.Score?.Overall.ToString() ?? "—";
        ScoreSeverity = r.Score is null ? null : r.Score.Status == Severity.Information ? Severity.Normal : r.Score.Status;
        ScoreSummary = r.Score?.Summary ?? "Puan hesaplanamadı";
        LastScan = $"Son tarama: {Tr.DateTime(r.Time)}";
        Attention = r.Findings.Where(f => f.Severity >= Severity.Warning).Concat(r.Findings.Where(f => f is { Severity: Severity.Information, Checked: true })).Take(5).ToList();
    }

    [RelayCommand] private Task FullScan() => Scan(DiagnosticScope.Full, null);
    [RelayCommand] private Task HardwareScan() => Scan(DiagnosticScope.Hardware, "Donanım taraması");
    [RelayCommand] private Task PerformanceScan() => Scan(DiagnosticScope.Performance, "Performans analizi");
    [RelayCommand] private async Task SecurityScan() { await Scan(DiagnosticScope.Security, "Güvenlik denetimi"); await RefreshSecurity(); }
    [RelayCommand] private void QuickCleanup() => Shell.Navigate("cleanup", "Geçici dosyalar");

    private Task Scan(DiagnosticScope scope, string? name) => RunAsync("Tarama başlıyor…", async ct =>
    {
        var progress = new Progress<DiagnosticProgress>(p => { Progress = 100.0 * p.Done / p.Total; BusyText = p.Current; });
        var r = await Host.Diagnostics.RunAsync(scope, progress, ct);
        var issues = r.Findings.Count(f => f.Severity >= Severity.Warning);
        var worst = r.Findings.Count == 0 ? Severity.Normal : r.Findings.Max(f => f.Severity);
        if (name is null) { Shell.Toast(issues == 0 ? "Tarama bitti, uyarı yok." : $"Tarama bitti: {issues} uyarı var.", worst); return; }
        // Kısmi taramanın sonucu Tanılama sayfasında ayrıntılı gösterilir.
        ((MainViewModel)Shell).Pages.OfType<DiagnosticsViewModel>().Single().Show(r, name);
        Shell.Navigate("diagnostics", "Bulgular");
    });
}
