using System.Windows.Threading;
using PcDoctor.Core.Monitoring;

namespace PcDoctor.App.ViewModels;

public sealed partial class GamingViewModel : PageViewModel
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _started;

    public GamingViewModel(Host host, IShell shell, LiveMetrics live) : base(host, shell, "gaming", "Oyun Performansı", "FPS, kare süresi ve oyun sırasında kaynak kullanımı", "Gamepad")
    {
        Live = live;
        _timer.Tick += (_, _) => ShowLive();
    }

    public LiveMetrics Live { get; }
    [ObservableProperty] private IReadOnlyList<GameProcess> _games = [];
    [ObservableProperty] private GameProcess? _selected;
    [ObservableProperty] private string _gameText = "Oyununu aç, sonra listeyi yenile.";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsStopped))] private bool _isMeasuring;
    [ObservableProperty] private string _fps = "—";
    [ObservableProperty] private string _low = "—";
    [ObservableProperty] private string _frame = "—";
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private IReadOnlyList<SettingStatus> _settings = [];
    [ObservableProperty] private string _plan = "—";
    [ObservableProperty] private string _planAdvice = "";
    [ObservableProperty] private IReadOnlyList<HistoryEntry> _reports = [];
    [ObservableProperty] private IReadOnlyList<ProcessUsage> _background = [];
    public bool IsStopped => !IsMeasuring;

    public override async Task EnterAsync()
    {
        Live.Refresh();
        Reports = Host.History.Read(HistoryKind.Gaming, 20);
        Settings = PerformanceService.WindowsSettings();
        await RefreshGames();
        var active = (await Task.Run(PowerPlans.List)).FirstOrDefault(p => p.Active);
        Plan = active?.Name ?? Reading.UnsupportedText;
        PlanAdvice = active is null ? "" : active.Id == PowerPlans.Saver ? "Güç tasarrufu planı işlemciyi yavaşlatır; oyun için “Dengeli” daha uygun." : "Bu plan oyun için uygun. Dizüstünde adaptörü takılı tutman çok daha belirleyicidir.";
    }

    [RelayCommand]
    private async Task RefreshGames()
    {
        Games = await Task.Run(GameDetector.Detect);
        Selected = Games.FirstOrDefault();
        GameText = Games.Count == 0 ? "Çalışan oyun bulunamadı. Oyununu aç, sonra listeyi yenile." : $"{Games.Count} oyun bulundu.";
    }

    [RelayCommand]
    private void Start()
    {
        if (Selected is not { } g) { Shell.Toast("Önce bir oyun seç.", Severity.Information); return; }
        if (Host.Fps.Start(g.Pid) is { } error) { State = error; Shell.Toast(error, Severity.Information); return; }
        _started = DateTime.Now;
        (Fps, Low, Frame, State, IsMeasuring) = ("…", "…", "…", "Kare olayları bekleniyor. Oyuna dön ve oynamaya devam et.", true);
        _timer.Start();
    }

    private void ShowLive()
    {
        if (Host.Fps.Summary(3000) is { } s)
        {
            Show(s);
            State = $"Ölçülüyor · {Tr.Duration(DateTime.Now - _started)}";
        }
        else if ((DateTime.Now - _started).TotalSeconds > 12)
            State = "Bu oyundan kare olayı gelmiyor. Vulkan ya da OpenGL kullanıyor olabilir; bu durumda FPS güvenilir ölçülemez ve değer gösterilmez.";
        else (Fps, Low, Frame) = ("…", "…", "…");
    }

    private void Show(FrameSummary s) => (Fps, Low, Frame) = (Tr.Number(s.AverageFps), Tr.Number(s.OnePercentLowFps), Tr.Number(s.AverageFrameMs, 1) + " ms");

    [RelayCommand]
    private async Task Stop()
    {
        _timer.Stop();
        IsMeasuring = false;
        var s = await Task.Run(Host.Fps.Stop);
        if (s is null || s.Frames < 60) { (Fps, Low, Frame) = ("—", "—", "—"); State = "Yeterli kare kaydedilemedi, rapor oluşturulmadı."; return; }
        Show(s);
        var samples = Host.Monitor.History.Snapshot().Where(x => x.Time >= _started).ToList();
        string Max(Func<MetricSample, Reading> f, string unit) => samples.Select(f).Where(r => r.Kind == ReadingKind.Measured).Select(r => r.Value!.Value).DefaultIfEmpty(double.NaN).Max() is var m && double.IsFinite(m) ? Reading.Measured(m).Format(unit) : Reading.UnsupportedText;
        var text = $"Ortalama {Tr.Number(s.AverageFps)} FPS, %1 düşük {Tr.Number(s.OnePercentLowFps)} FPS, kare süresi {Tr.Number(s.AverageFrameMs, 1)} ms, süre {Tr.Duration(s.Duration)}. En yüksek: işlemci {Max(x => x.Cpu, "%")}, ekran kartı {Max(x => x.Gpu, "%")}, ekran kartı ısısı {Max(x => x.GpuTemp, "°C")}.";
        Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Gaming, Selected?.Title ?? "Oyun", text));
        Reports = Host.History.Read(HistoryKind.Gaming, 20);
        State = "Ölçüm bitti ve rapora eklendi.";
    }

    [RelayCommand]
    private Task AnalyzeBackground() => RunAsync("Arka plan uygulamaları ölçülüyor…", async ct =>
        Background = (await PerformanceService.TopProcessesAsync(40, ct)).Where(p => Games.All(g => !g.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) && (p.CpuPercent >= 1 || p.MemoryBytes > 300 << 20)).Take(10).ToList());
}
