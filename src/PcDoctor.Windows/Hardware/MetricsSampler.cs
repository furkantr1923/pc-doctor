using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Monitoring;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Hardware;

public interface IMetricsSampler : IDisposable
{
    MetricSample Sample();
}

/// <summary>Canlı ölçümler. Sayaçlar bir kez açılır ve yeniden kullanılır; her örnek birkaç milisaniye sürer.</summary>
public sealed class MetricsSampler : IMetricsSampler
{
    private const string CpuUtility = @"\Processor Information(_Total)\% Processor Utility";
    private const string CpuPerformance = @"\Processor Information(_Total)\% Processor Performance";
    private const string DiskIdle = @"\PhysicalDisk(_Total)\% Idle Time";
    private const string DiskRead = @"\PhysicalDisk(_Total)\Disk Read Bytes/sec";
    private const string DiskWrite = @"\PhysicalDisk(_Total)\Disk Write Bytes/sec";
    private const string GpuEngines = @"\GPU Engine(*)\Utilization Percentage";
    private const string NetDown = @"\Network Interface(*)\Bytes Received/sec";
    private const string NetUp = @"\Network Interface(*)\Bytes Sent/sec";
    private const string Thermal = @"\Thermal Zone Information(*)\Temperature";

    private readonly Pdh _pdh = new();
    private readonly Nvml _nvml = new();
    private readonly ChipSensors _chip;
    private readonly int? _baseMhz = Reg.Int(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz");
    private readonly Lock _gate = new();
    private long _idle, _total;
    private bool _first = true, _disposed;

    public MetricsSampler(bool elevated, IAppLog? log = null)
    {
        foreach (var c in new[] { CpuUtility, CpuPerformance, DiskIdle, DiskRead, DiskWrite, NetDown, NetUp, Thermal }) _pdh.Add(c);
        if (!_nvml.Available) _pdh.Add(GpuEngines);
        _chip = new ChipSensors(elevated, needGpu: !_nvml.Available, log);
        _pdh.Collect();
        CpuFromTimes();
    }

    public MetricSample Sample()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _pdh.Collect();
            var fallbackCpu = CpuFromTimes();
            var cpu = _pdh.Value(CpuUtility) is { } u && !_first ? Reading.Measured(Math.Clamp(u, 0, 100), "Windows performans sayacı") : fallbackCpu;
            _first = false;

            var mem = new Native.MemoryStatusEx { Length = (uint)Marshal.SizeOf<Native.MemoryStatusEx>() };
            var memOk = Native.GlobalMemoryStatusEx(ref mem) && mem.TotalPhys > 0;
            var nv = _nvml.Read();
            var chip = _chip.Read();

            return new MetricSample(DateTime.Now,
                cpu,
                nv?.Usage is { } gu ? Reading.Measured(gu, "NVIDIA NVML") : GpuFromEngines(),
                memOk ? Reading.Measured(100.0 * (mem.TotalPhys - mem.AvailPhys) / mem.TotalPhys, "Windows") : Reading.Unsupported(),
                _pdh.Value(DiskIdle) is { } idle ? Reading.Measured(Math.Clamp(100 - idle, 0, 100), "Windows performans sayacı") : Reading.Unsupported(),
                chip.CpuTemp is { } ct ? Reading.Measured(ct, "İşlemci sensörü") : ThermalZone(),
                nv?.Temperature is { } gt ? Reading.Measured(gt, "NVIDIA NVML") : chip.GpuTemp is { } g ? Reading.Measured(g, "Ekran kartı sensörü") : Reading.Unsupported("Ekran kartı sıcaklık bilgisi vermiyor"),
                chip.FanRpm is { } rpm ? Reading.Measured(rpm, "rpm") : nv?.FanPercent is { } fp ? Reading.Measured(fp, "%") : Reading.Unsupported("Fan hızı bu donanımda okunamıyor"),
                _baseMhz is { } mhz && _pdh.Value(CpuPerformance) is { } perf and > 0 ? Reading.Estimated(mhz * perf / 100, "Taban hız × performans oranı") : Reading.Unsupported(),
                nv is { MemoryUsed: { } used, MemoryTotal: { } total and > 0 } ? Reading.Measured(100.0 * used / total, "NVIDIA NVML") : Reading.Unsupported(),
                memOk ? mem.TotalPhys - mem.AvailPhys : 0,
                memOk ? mem.TotalPhys : 0,
                _pdh.Value(DiskRead) ?? 0, _pdh.Value(DiskWrite) ?? 0,
                _pdh.Values(NetDown).Sum(v => v.Value), _pdh.Values(NetUp).Sum(v => v.Value));
        }
    }

    private Reading CpuFromTimes()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return Reading.Unsupported();
        var total = kernel + user; // kernel süresi boşta kalmayı da içerir
        var (di, dt) = (idle - _idle, total - _total);
        var first = _total == 0;
        (_idle, _total) = (idle, total);
        return first || dt <= 0 ? Reading.Unsupported() : Reading.Measured(Math.Clamp(100.0 * (dt - di) / dt, 0, 100), "Windows");
    }

    /// <summary>Görev Yöneticisi gibi: her motorun kullanımını süreçler arasında topla, en yoğun motoru göster.</summary>
    private Reading GpuFromEngines()
    {
        var values = _pdh.Values(GpuEngines);
        if (values.Count == 0) return Reading.Unsupported("Ekran kartı kullanım sayacı yok");
        var busiest = values.GroupBy(v => v.Name[Math.Max(0, v.Name.IndexOf("_luid", StringComparison.Ordinal))..]).Max(g => g.Sum(x => x.Value));
        return Reading.Measured(Math.Clamp(busiest, 0, 100), "Windows performans sayacı");
    }

    /// <summary>ACPI termal bölgesi kasanın bir noktasını gösterir, işlemcinin kendisi değildir; bu yüzden TAHMİN olarak işaretlenir.</summary>
    private Reading ThermalZone()
    {
        var zones = _pdh.Values(Thermal).Select(v => v.Value - 273.15).Where(c => c is > 15 and < 120).ToList();
        return zones.Count > 0 ? Reading.Estimated(zones.Max(), "ACPI termal bölgesi (işlemci sensörü değil)")
            : Reading.Unsupported("İşlemci sensörü için yönetici izni ve PawnIO sürücüsü gerekir");
    }

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; _pdh.Dispose(); _nvml.Dispose(); _chip.Dispose(); }
    }
}
