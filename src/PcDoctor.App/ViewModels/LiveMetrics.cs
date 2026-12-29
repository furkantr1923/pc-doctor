using System.Windows.Threading;
using PcDoctor.App.Controls;
using PcDoctor.Core.Monitoring;

namespace PcDoctor.App.ViewModels;

/// <summary>Canlı bir ölçümün ekrandaki hali.</summary>
public sealed partial class Channel(string name, string unit, string brushKey) : ObservableObject
{
    public string Name { get; } = name;
    public string Unit { get; } = unit;
    public string BrushKey { get; } = brushKey;
    [ObservableProperty] private string _text = Reading.UnsupportedText;
    /// <summary>Dar alanlar için kısa metin (mini panel).</summary>
    [ObservableProperty] private string _short = "—";
    [ObservableProperty] private bool _available;
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private double _value;
    [ObservableProperty] private IReadOnlyList<TraceSeries> _trace = [];

    internal void Update(Reading r, IReadOnlyList<double?>? values, string? note = null)
    {
        Available = r.HasValue;
        Text = r.Format(Unit);
        Short = r.HasValue ? Text : "—";
        Value = r.Value ?? 0;
        Note = note ?? (r.Kind == ReadingKind.Estimated ? "Tahmini · " + r.Source : r.HasValue ? "" : r.Source ?? "");
        if (values is not null) Trace = [new TraceSeries(Name, BrushKey, values, Unit)];
    }
}

/// <summary>Bütün ekranların paylaştığı canlı değerler. Pencere gizliyken arayüz güncellenmez.</summary>
public sealed partial class LiveMetrics : ObservableObject
{
    public const int TracePoints = 90;
    private readonly MonitorService _monitor;
    private readonly SettingsStore _settings;
    private readonly Dispatcher _dispatcher;
    private int _queued;

    public LiveMetrics(MonitorService monitor, SettingsStore settings, Dispatcher dispatcher)
    {
        (_monitor, _settings, _dispatcher) = (monitor, settings, dispatcher);
        monitor.Sampled += OnSample;
        monitor.StateChanged += () => dispatcher.BeginInvoke(() => { IsRunning = monitor.Running; if (!monitor.Running) Uptime = Tr.Duration(SystemInfoService.Uptime); });
    }

    public Channel Cpu { get; } = new("İşlemci", "%", "Trace.Cpu");
    public Channel Gpu { get; } = new("Ekran kartı", "%", "Trace.Gpu");
    public Channel Ram { get; } = new("Bellek", "%", "Trace.Ram");
    public Channel Disk { get; } = new("Disk", "%", "Trace.Disk");
    public Channel CpuTemp { get; } = new("İşlemci ısısı", "°C", "Trace.CpuTemp");
    public Channel GpuTemp { get; } = new("Ekran kartı ısısı", "°C", "Trace.GpuTemp");
    public Channel[] Vitals => [Cpu, Gpu, Ram, Disk];

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _fan = Reading.UnsupportedText;
    [ObservableProperty] private string _frequency = Reading.UnsupportedText;
    [ObservableProperty] private string _gpuMemory = Reading.UnsupportedText;
    [ObservableProperty] private string _memory = "—";
    [ObservableProperty] private string _diskRate = "—";
    [ObservableProperty] private string _networkRate = "—";
    [ObservableProperty] private string _uptime = Tr.Duration(SystemInfoService.Uptime);
    [ObservableProperty] private DateTime? _lastUpdate;

    /// <summary>Pencere simge durumunda ya da tepsideyken false yapılır.</summary>
    public bool IsVisible { get; set; } = true;

    private void OnSample(MetricSample s)
    {
        if (!IsVisible || Interlocked.Exchange(ref _queued, 1) == 1) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () => { Interlocked.Exchange(ref _queued, 0); Apply(s); });
    }

    public void Refresh() { if (_monitor.Latest is { } s) Apply(s); IsRunning = _monitor.Running; }

    private void Apply(MetricSample s)
    {
        var recent = _monitor.History.Snapshot(TracePoints);
        List<double?> Pick(Func<MetricSample, Reading> f) => recent.ConvertAll(x => f(x).Value);
        Memory = s.RamTotalBytes > 0 ? $"{Tr.Bytes(s.RamUsedBytes)} / {Tr.Bytes(s.RamTotalBytes)}" : Reading.UnsupportedText;
        DiskRate = $"↓ {Tr.Rate(s.DiskReadBytes)}   ↑ {Tr.Rate(s.DiskWriteBytes)}";
        NetworkRate = $"↓ {Tr.Rate(s.NetworkDownBytes)}   ↑ {Tr.Rate(s.NetworkUpBytes)}";
        Frequency = s.CpuFrequency.Value is { } mhz ? $"≈ {Tr.Number(mhz / 1000, 2)} GHz" : Reading.UnsupportedText;
        Fan = s.Fan.Value is { } f ? s.Fan.Source == "rpm" ? Tr.Number(f) + " dev/dk" : Tr.Percent(f) : Reading.UnsupportedText;
        GpuMemory = s.GpuMemory.Format("%");
        Cpu.Update(s.Cpu, Pick(x => x.Cpu), s.CpuFrequency.HasValue ? Frequency : null);
        Gpu.Update(s.Gpu, Pick(x => x.Gpu));
        Ram.Update(s.Ram, Pick(x => x.Ram), Memory);
        Disk.Update(s.Disk, Pick(x => x.Disk), s.Disk.HasValue ? DiskRate : null);
        CpuTemp.Update(s.CpuTemp, Pick(x => x.CpuTemp));
        GpuTemp.Update(s.GpuTemp, Pick(x => x.GpuTemp));
        Uptime = Tr.Duration(SystemInfoService.Uptime);
        LastUpdate = s.Time;
    }

    public int RefreshSeconds => _settings.Current.RefreshSeconds;
}
