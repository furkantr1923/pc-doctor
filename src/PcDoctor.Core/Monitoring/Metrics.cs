using System.Globalization;
using System.Text;
using PcDoctor.Core.Models;

namespace PcDoctor.Core.Monitoring;

/// <summary>Bir anlık donanım ölçümü.</summary>
public sealed record MetricSample(
    DateTime Time,
    Reading Cpu,
    Reading Gpu,
    Reading Ram,
    Reading Disk,
    Reading CpuTemp,
    Reading GpuTemp,
    Reading Fan,
    Reading CpuFrequency,
    Reading GpuMemory,
    double RamUsedBytes,
    double RamTotalBytes,
    double DiskReadBytes,
    double DiskWriteBytes,
    double NetworkDownBytes,
    double NetworkUpBytes);

/// <summary>Sabit boyutlu ölçüm geçmişi; bellek kullanımı zamanla büyümez.</summary>
public sealed class MetricHistory(int capacity = 1800)
{
    private readonly MetricSample?[] _buffer = new MetricSample?[Math.Max(1, capacity)];
    private readonly Lock _gate = new();
    private int _next;

    public int Count { get; private set; }

    public void Add(MetricSample sample)
    {
        lock (_gate)
        {
            _buffer[_next] = sample;
            _next = (_next + 1) % _buffer.Length;
            if (Count < _buffer.Length) Count++;
        }
    }

    public void Clear() { lock (_gate) { Array.Clear(_buffer); _next = 0; Count = 0; } }

    public List<MetricSample> Snapshot(int last = int.MaxValue)
    {
        lock (_gate)
        {
            var take = Math.Min(last, Count);
            var list = new List<MetricSample>(take);
            for (var i = take; i > 0; i--)
                list.Add(_buffer[(_next - i + _buffer.Length) % _buffer.Length]!);
            return list;
        }
    }

    public string ToCsv()
    {
        var sb = new StringBuilder("Zaman;İşlemci %;Ekran kartı %;Bellek %;Disk %;İşlemci °C;Ekran kartı °C;Fan;Okuma B/sn;Yazma B/sn\r\n");
        foreach (var s in Snapshot())
            sb.AppendJoin(';', s.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), F(s.Cpu), F(s.Gpu), F(s.Ram), F(s.Disk),
                F(s.CpuTemp), F(s.GpuTemp), F(s.Fan), ((long)s.DiskReadBytes).ToString(CultureInfo.InvariantCulture),
                ((long)s.DiskWriteBytes).ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        return sb.ToString();

        // Ölçülemeyen değer boş bırakılır; 0 yazmak yanıltıcı olurdu.
        static string F(Reading r) => r.Value?.ToString("0.0", Common.Tr.Culture) ?? "";
    }
}

public enum AlertKind { CpuTemp, GpuTemp, Ram, Cpu }

public sealed record Alert(AlertKind Kind, string Title, string Message);

/// <summary>
/// Eşik aşımını ancak belirli süre devam ederse bildirir ve aynı uyarıyı bekleme süresi dolmadan tekrarlamaz.
/// </summary>
public sealed class AlertEvaluator(TimeSpan? sustain = null, TimeSpan? cooldown = null)
{
    private readonly TimeSpan _sustain = sustain ?? TimeSpan.FromSeconds(10);
    private readonly TimeSpan _cooldown = cooldown ?? TimeSpan.FromMinutes(10);
    private readonly Dictionary<AlertKind, DateTime> _since = [];
    private readonly Dictionary<AlertKind, DateTime> _lastFired = [];

    public IEnumerable<Alert> Evaluate(MetricSample s, Settings.AppSettings settings)
    {
        var alerts = new List<Alert>();
        if (!settings.NotificationsEnabled) return alerts;
        if (settings.TemperatureAlerts)
        {
            Check(AlertKind.CpuTemp, s.CpuTemp, settings.CpuTempLimit, "İşlemci sıcaklığı yüksek", "°C", "Hava kanallarını ve fanı kontrol et.");
            Check(AlertKind.GpuTemp, s.GpuTemp, settings.GpuTempLimit, "Ekran kartı sıcaklığı yüksek", "°C", "Hava kanallarını ve fanı kontrol et.");
        }
        if (settings.UsageAlerts)
        {
            Check(AlertKind.Ram, s.Ram, settings.RamLimit, "Bellek kullanımı yüksek", "%", "Kullanmadığın uygulamaları kapatabilirsin.");
            Check(AlertKind.Cpu, s.Cpu, settings.CpuLoadLimit, "İşlemci kullanımı yüksek", "%", "Performans sayfasından hangi uygulamanın kullandığına bakabilirsin.");
        }
        return alerts;

        void Check(AlertKind kind, Reading reading, int limit, string title, string unit, string advice)
        {
            // Tahmini değerle (ör. ACPI bölgesi) sıcaklık alarmı verilmez.
            if (reading.Kind != ReadingKind.Measured || reading.Value < limit) { _since.Remove(kind); return; }
            if (!_since.TryGetValue(kind, out var since)) { _since[kind] = since = s.Time; }
            if (s.Time - since < _sustain) return;
            if (_lastFired.TryGetValue(kind, out var fired) && s.Time - fired < _cooldown) return;
            _lastFired[kind] = s.Time;
            alerts.Add(new Alert(kind, title, $"{reading.Format(unit)} (sınır: {limit}). {advice}"));
        }
    }
}
