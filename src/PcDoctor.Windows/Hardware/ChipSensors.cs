using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using PcDoctor.Core.Common;

namespace PcDoctor.Windows.Hardware;

/// <summary>
/// LibreHardwareMonitor üzerinden işlemci sıcaklığı ve fan hızı. İşlemcinin iç sensörü yalnızca imzalı bir çekirdek
/// sürücüsüyle (PawnIO) ve yönetici izniyle okunabilir. PC Doctor bu sürücüyü kendiliğinden KURMAZ; yoksa "Desteklenmiyor" gösterir.
/// </summary>
internal sealed class ChipSensors : IDisposable
{
    private readonly Computer? _computer;
    private readonly IAppLog? _log;

    public static bool DriverInstalled { get { try { return PawnIo.IsInstalled; } catch (Exception) { return false; } } }

    public ChipSensors(bool elevated, bool needGpu, IAppLog? log)
    {
        _log = log;
        var chip = elevated && DriverInstalled;
        if (!chip && !needGpu) return;
        try
        {
            _computer = new Computer { IsCpuEnabled = chip, IsMotherboardEnabled = chip, IsGpuEnabled = needGpu };
            _computer.Open();
        }
        catch (Exception ex) { log?.Error("Sensör kitaplığı açılamadı", ex); _computer = null; }
    }

    public (double? CpuTemp, double? GpuTemp, double? FanRpm) Read()
    {
        if (_computer is null) return default;
        try
        {
            double? cpu = null, gpu = null, fan = null;
            foreach (var hw in _computer.Hardware)
            {
                hw.Update();
                foreach (var sub in hw.SubHardware) sub.Update();
                var sensors = hw.Sensors.Concat(hw.SubHardware.SelectMany(s => s.Sensors)).ToList();
                if (hw.HardwareType == HardwareType.Cpu)
                {
                    var temps = sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 150 && !s.Name.Contains("Distance")).ToList();
                    cpu = (temps.FirstOrDefault(s => s.Name.Contains("Package") || s.Name.Contains("Tctl")) ?? temps.MaxBy(s => s.Value))?.Value;
                }
                else if (hw.HardwareType is HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuNvidia)
                    gpu ??= sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 150)?.Value;
                fan ??= sensors.Where(s => s.SensorType == SensorType.Fan && s.Value is > 0).MaxBy(s => s.Value)?.Value;
            }
            return (cpu, gpu, fan);
        }
        catch (Exception ex) { _log?.Error("Sensör okunamadı", ex); return default; }
    }

    public void Dispose() { try { _computer?.Close(); } catch (Exception) { } }
}
