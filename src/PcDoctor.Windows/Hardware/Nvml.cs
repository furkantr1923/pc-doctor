using System.Runtime.InteropServices;
using System.Text;

namespace PcDoctor.Windows.Hardware;

public sealed record NvidiaReading(string Name, string? Driver, uint? Temperature, uint? Usage, uint? FanPercent, ulong? MemoryUsed, ulong? MemoryTotal);

/// <summary>NVIDIA sürücüsüyle gelen resmî NVML kitaplığı. Yönetici izni ya da ek sürücü gerektirmez.</summary>
internal sealed class Nvml : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlShutdown();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetName(IntPtr device, [Out] byte[] name, uint length);
    [DllImport("nvml.dll")] private static extern int nvmlSystemGetDriverVersion([Out] byte[] version, uint length);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint value);

    private readonly IntPtr _device;
    private readonly string _name = "NVIDIA", _driver = "";

    static Nvml() => NativeLibrary.SetDllImportResolver(typeof(Nvml).Assembly, (name, _, _) =>
    {
        // Kitaplık yalnızca sistemin güvenilir klasörlerinden yüklenir (DLL yerleştirme saldırısına karşı).
        if (name != "nvml.dll") return IntPtr.Zero;
        foreach (var path in new[]
        {
            Path.Combine(Environment.SystemDirectory, "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
        })
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle)) return handle;
        throw new DllNotFoundException("nvml.dll");
    });

    public bool Available { get; }

    public Nvml()
    {
        try
        {
            if (nvmlInit_v2() != 0) return;
            if (nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0) return;
            var buffer = new byte[96];
            if (nvmlDeviceGetName(_device, buffer, 96) == 0) _name = Text(buffer);
            Array.Clear(buffer);
            if (nvmlSystemGetDriverVersion(buffer, 80) == 0) _driver = Text(buffer);
            Available = true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    private static string Text(byte[] b) => Encoding.ASCII.GetString(b, 0, Math.Max(0, Array.IndexOf(b, (byte)0)));

    public NvidiaReading? Read()
    {
        if (!Available) return null;
        uint? temp = nvmlDeviceGetTemperature(_device, 0, out var t) == 0 && t is > 0 and < 150 ? t : null;
        uint? use = nvmlDeviceGetUtilizationRates(_device, out var u) == 0 ? u.Gpu : null;
        uint? fan = nvmlDeviceGetFanSpeed(_device, out var f) == 0 ? f : null;
        var hasMem = nvmlDeviceGetMemoryInfo(_device, out var m) == 0;
        return new(_name, _driver.Length > 0 ? _driver : null, temp, use, fan, hasMem ? m.Used : null, hasMem ? m.Total : null);
    }

    public void Dispose() { if (Available) nvmlShutdown(); }
}
