using PcDoctor.App.Controls;
using PcDoctor.Core.Monitoring;

namespace PcDoctor.App.ViewModels;

public sealed record InfoCard(string Icon, string Title, IReadOnlyList<KeyValue> Items);
public sealed partial class SeriesToggle(string name, string brushKey, string unit, Func<MetricSample, Reading> pick, Action changed, bool on) : ObservableObject
{
    public string Name { get; } = name;
    public string BrushKey { get; } = brushKey;
    public string Unit { get; } = unit;
    public Func<MetricSample, Reading> Pick { get; } = pick;
    [ObservableProperty] private bool _isOn = on;
    partial void OnIsOnChanged(bool value) => changed();
}

public sealed partial class HardwareViewModel : PageViewModel
{
    public static readonly int[] RefreshOptions = [1, 2, 5, 10, 30];
    public static readonly KeyValuePair<int, string>[] Windows = [new(60, "Son 60 ölçüm"), new(300, "Son 300 ölçüm"), new(1800, "Son 1800 ölçüm")];

    public HardwareViewModel(Host host, IShell shell, LiveMetrics live) : base(host, shell, "hardware", "Donanım İzleme", "Canlı ölçümler, geçmiş ve donanım bilgileri", "Cpu")
    {
        Live = live;
        Toggles =
        [
            new("İşlemci", "Trace.Cpu", "%", s => s.Cpu, Draw, true), new("Ekran kartı", "Trace.Gpu", "%", s => s.Gpu, Draw, true),
            new("Bellek", "Trace.Ram", "%", s => s.Ram, Draw, true), new("Disk", "Trace.Disk", "%", s => s.Disk, Draw, false),
            new("İşlemci ısısı", "Trace.CpuTemp", "°C", s => s.CpuTemp, Draw, true), new("Ekran kartı ısısı", "Trace.GpuTemp", "°C", s => s.GpuTemp, Draw, true),
        ];
        live.PropertyChanged += (_, e) => { if (_active && e.PropertyName == nameof(LiveMetrics.LastUpdate)) Draw(); };
        Tabs = ["Canlı izleme", "Donanım bilgileri"];
    }

    private bool _active;
    public LiveMetrics Live { get; }
    public SeriesToggle[] Toggles { get; }
    [ObservableProperty] private IReadOnlyList<TraceSeries> _chart = [];
    [ObservableProperty] private int _window = 60;
    [ObservableProperty] private IReadOnlyList<InfoCard> _cards = [];
    [ObservableProperty] private string _sensorNote = "";
    [ObservableProperty] private bool _needsElevation;
    [ObservableProperty] private bool _needsDriver;

    partial void OnWindowChanged(int value) => Draw();
    public int[] RefreshChoices => RefreshOptions;
    public KeyValuePair<int, string>[] WindowChoices => Windows;

    public int RefreshSeconds
    {
        get => Host.Settings.Current.RefreshSeconds;
        set { Host.Settings.Current.RefreshSeconds = value; Host.Settings.Save(); OnPropertyChanged(); }
    }

    public bool MonitoringEnabled
    {
        get => Host.Settings.Current.MonitoringEnabled;
        set
        {
            Host.Settings.Current.MonitoringEnabled = value;
            Host.Settings.Save();
            if (value) Host.Monitor.Start(); else Task.Run(Host.Monitor.Stop);
            OnPropertyChanged();
        }
    }

    public override async Task EnterAsync()
    {
        _active = true;
        OnPropertyChanged(nameof(RefreshSeconds));
        OnPropertyChanged(nameof(MonitoringEnabled));
        Live.Refresh();
        Draw();
        var driver = PcDoctor.Windows.Hardware.SensorSupport.DriverInstalled;
        (NeedsElevation, NeedsDriver) = (!IsElevated, !driver);
        SensorNote = IsElevated && driver ? ""
            : "İşlemcinin gerçek iç sıcaklığını okumak için " + (driver ? "yönetici izni" : IsElevated ? "imzalı PawnIO sürücüsü" : "yönetici izni ve imzalı PawnIO sürücüsü")
              + " gerekir. PC Doctor sürücüyü senin yerine kurmaz; istersen resmî sitesinden kurabilirsin.";
        if (Cards.Count == 0) await LoadCards();
    }

    public override void Leave() => _active = false;

    private void Draw()
    {
        var samples = Host.Monitor.History.Snapshot(Window);
        Chart = Toggles.Where(t => t.IsOn).Select(t => new TraceSeries(t.Name, t.BrushKey, samples.ConvertAll(s => t.Pick(s).Value), t.Unit)).ToList();
    }

    private async Task LoadCards()
    {
        var h = await Host.Info.GetAsync();
        var disks = await Host.Disks.GetDisksAsync();
        const string na = Reading.UnsupportedText;
        var cards = new List<InfoCard>
        {
            new("Cpu", "İşlemci", [new("Model", h.Cpu.Name), new("Üretici", h.Cpu.Manufacturer), new("Çekirdek", h.Cpu.Cores?.ToString() ?? na), new("İş parçacığı", h.Cpu.Threads.ToString()), new("Taban hız", h.Cpu.BaseMhz is { } m ? $"{Tr.Number(m / 1000.0, 2)} GHz" : na)]),
        };
        cards.AddRange(h.Gpus.Select(g => new InfoCard("Monitor", "Ekran kartı", [new("Model", g.Name), new("Üretici", g.Manufacturer), new("Bellek", g.MemoryBytes is { } b ? Tr.Bytes(b) : na), new("Sürücü", g.DriverVersion ?? na), new("Sürücü tarihi", g.DriverDate is { } d ? Tr.Date(d) : na)])));
        cards.Add(new("Memory", "Bellek", [new("Toplam", h.MemoryBytes > 0 ? Tr.Bytes(h.MemoryBytes) : na), .. h.Modules.Select(x => new KeyValue(x.Slot, $"{Tr.Bytes(x.Capacity)}{(x.SpeedMhz is { } s ? $" · {s} MT/sn" : "")}{(x.Manufacturer is { } v ? " · " + v : "")}"))]));
        cards.Add(new("Chip", "Anakart ve BIOS", [new("Üretici", h.Board.Manufacturer), new("Model", h.Board.Model), new("BIOS sürümü", h.Board.BiosVersion), new("BIOS tarihi", h.Board.BiosDate is { } bd ? Tr.Date(bd) : na)]));
        cards.Add(new("HardDrive", "Depolama", [.. disks.Select(d => new KeyValue(d.Model, $"{d.Kind} · {d.Bus}{(d.Size is { } s ? " · " + Tr.Bytes(s) : "")} · {d.HealthText}")), .. DiskHealthService.Volumes().Select(v => new KeyValue($"{v.Letter} {v.Label}", $"{Tr.Bytes(v.Used)} dolu, {Tr.Bytes(v.Free)} boş"))]));
        cards.Add(new("App", "Windows", [new("Sürüm", h.Windows), new("Derleme", h.WindowsBuild), new("Mimari", h.Architecture), new("Bilgisayar adı", h.Hostname), new("Kurulum tarihi", h.InstallDate is { } i ? Tr.Date(i) : na), new("Açık kalma", Tr.Duration(SystemInfoService.Uptime))]));
        cards.AddRange(h.Adapters.Take(4).Select(a => new InfoCard(a.Type.StartsWith("Kablosuz", StringComparison.Ordinal) ? "Wifi" : "Network", a.Name, [new("Aygıt", a.Description), new("Tür", a.Type), new("Durum", a.Up ? "Bağlı" : "Bağlı değil"), new("Hız", a.Speed)])));
        Cards = cards;
    }

    [RelayCommand]
    private void Export()
    {
        if (Host.Monitor.History.Count == 0) { Shell.Toast("Henüz kaydedilmiş ölçüm yok.", Severity.Information); return; }
        Directory.CreateDirectory(Host.ReportFolder);
        var path = Path.Combine(Host.ReportFolder, $"izleme-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        File.WriteAllText(path, Host.Monitor.History.ToCsv(), new System.Text.UTF8Encoding(true));
        Shell.Toast("Ölçüm geçmişi kaydedildi: " + path);
    }

    [RelayCommand] private void ClearHistory() { Host.Monitor.History.Clear(); Draw(); }
    [RelayCommand] private static void OpenMini() => ((App)System.Windows.Application.Current).ShowMini();
}
