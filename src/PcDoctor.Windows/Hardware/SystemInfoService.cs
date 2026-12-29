using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Hardware;

public sealed record CpuInfo(string Name, string Manufacturer, int? Cores, int Threads, int? BaseMhz);
public sealed record GpuInfo(string Name, string Manufacturer, long? MemoryBytes, string? DriverVersion, DateTime? DriverDate);
public sealed record BoardInfo(string Manufacturer, string Model, string BiosVersion, DateTime? BiosDate);
public sealed record MemoryModule(string Slot, long Capacity, long? SpeedMhz, string? Manufacturer);
public sealed record AdapterInfo(string Name, string Description, string Type, bool Up, string Speed, string Addresses, string Gateway, string Dns);
public sealed record HardwareInfo(
    CpuInfo Cpu, IReadOnlyList<GpuInfo> Gpus, long MemoryBytes, IReadOnlyList<MemoryModule> Modules, BoardInfo Board,
    string Windows, string WindowsBuild, string Architecture, string Hostname, DateTime? InstallDate, IReadOnlyList<AdapterInfo> Adapters);

/// <summary>Donanım kimliği. Önce WMI, olmazsa kayıt defteri; ikisi de yoksa "Desteklenmiyor".</summary>
public sealed class SystemInfoService
{
    private const string CurrentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string Bios = @"HARDWARE\DESCRIPTION\System\BIOS";
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string NA = Reading.UnsupportedText;

    private Task<HardwareInfo>? _cached;

    /// <summary>Donanım kimliği oturum boyunca değişmez, bu yüzden bir kez okunur.</summary>
    public Task<HardwareInfo> GetAsync(bool refresh = false) => refresh || _cached is null ? _cached = Task.Run(Read) : _cached;

    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);

    private static HardwareInfo Read()
    {
        var cpu = Task.Run(ReadCpu);
        var gpus = Task.Run(ReadGpus);
        var board = Task.Run(ReadBoard);
        var modules = Task.Run(ReadModules);
        var adapters = Task.Run(ReadAdapters);
        var mem = new Native.MemoryStatusEx { Length = (uint)Marshal.SizeOf<Native.MemoryStatusEx>() };
        Native.GlobalMemoryStatusEx(ref mem);
        var (name, build) = WindowsVersion();
        DateTime? installed = Reg.Int(Registry.LocalMachine, CurrentVersion, "InstallDate") is { } sec and > 0 ? DateTimeOffset.FromUnixTimeSeconds(sec).LocalDateTime : null;
        return new HardwareInfo(cpu.Result, gpus.Result, (long)mem.TotalPhys, modules.Result, board.Result, name, build,
            RuntimeInformation.OSArchitecture switch { Architecture.X64 => "64 bit (x64)", Architecture.Arm64 => "64 bit (ARM64)", var a => a.ToString() },
            Environment.MachineName, installed, adapters.Result);
    }

    public static (string Name, string Build) WindowsVersion()
    {
        var product = Reg.Str(Registry.LocalMachine, CurrentVersion, "ProductName") ?? "Windows";
        var build = Reg.Str(Registry.LocalMachine, CurrentVersion, "CurrentBuildNumber") ?? Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture);
        // Windows 11'de de ProductName "Windows 10" yazar; doğru ayrım derleme numarasıdır.
        if (int.TryParse(build, out var b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        var release = Reg.Str(Registry.LocalMachine, CurrentVersion, "DisplayVersion");
        var ubr = Reg.Int(Registry.LocalMachine, CurrentVersion, "UBR");
        return (release is null ? product : $"{product} {release}", ubr is null ? build : $"{build}.{ubr}");
    }

    private static CpuInfo ReadCpu()
    {
        const string key = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
        var row = Wmi.Query(Wmi.Cim, "SELECT Name, Manufacturer, NumberOfCores, MaxClockSpeed FROM Win32_Processor").First;
        var name = row?.Str("Name") ?? Reg.Str(Registry.LocalMachine, key, "ProcessorNameString") ?? NA;
        var vendor = row?.Str("Manufacturer") ?? Reg.Str(Registry.LocalMachine, key, "VendorIdentifier") ?? NA;
        return new CpuInfo(string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
            vendor switch { "GenuineIntel" => "Intel", "AuthenticAMD" => "AMD", _ => vendor },
            (int?)row?.Num("NumberOfCores"), Environment.ProcessorCount,
            (int?)row?.Num("MaxClockSpeed") ?? Reg.Int(Registry.LocalMachine, key, "~MHz"));
    }

    private static List<GpuInfo> ReadGpus()
    {
        // AdapterRAM 32 bit olduğu için 4 GB üstünü yanlış gösterir; doğru değer sürücü anahtarındaki qwMemorySize'dır.
        var registry = Reg.Sub(Registry.LocalMachine, DisplayClass).Where(s => s.Length == 4 && s.All(char.IsDigit)).Select(s => DisplayClass + "\\" + s)
            .Select(p => (Name: Reg.Str(Registry.LocalMachine, p, "DriverDesc"), Memory: Reg.Get(Registry.LocalMachine, p, "HardwareInformation.qwMemorySize"),
                Vendor: Reg.Str(Registry.LocalMachine, p, "ProviderName"), Version: Reg.Str(Registry.LocalMachine, p, "DriverVersion")))
            .Where(g => g.Name is not null).DistinctBy(g => g.Name).ToList();
        long? MemoryOf(string? name) => registry.FirstOrDefault(r => r.Name == name).Memory switch
        {
            long l and > 0 => l,
            byte[] { Length: 8 } b => BitConverter.ToInt64(b),
            _ => null,
        };

        var wmi = Wmi.Query(Wmi.Cim, "SELECT Name, AdapterCompatibility, AdapterRAM, DriverVersion, DriverDate FROM Win32_VideoController");
        if (wmi.Rows.Count > 0)
            return wmi.Rows.Select(r => new GpuInfo(r.Str("Name") ?? NA, r.Str("AdapterCompatibility") ?? NA,
                MemoryOf(r.Str("Name")) ?? (r.Num("AdapterRAM") is { } m and > 0 and < 4L << 30 ? m : null), r.Str("DriverVersion"), r.Date("DriverDate"))).ToList();
        return registry.Select(r => new GpuInfo(r.Name!, r.Vendor ?? NA, MemoryOf(r.Name), r.Version, null)).ToList();
    }

    private static BoardInfo ReadBoard()
    {
        var board = Wmi.Query(Wmi.Cim, "SELECT Manufacturer, Product FROM Win32_BaseBoard").First;
        var bios = Wmi.Query(Wmi.Cim, "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").First;
        DateTime? date = bios?.Date("ReleaseDate");
        if (date is null && DateTime.TryParseExact(Reg.Str(Registry.LocalMachine, Bios, "BIOSReleaseDate"), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) date = d;
        return new BoardInfo(
            board?.Str("Manufacturer") ?? Reg.Str(Registry.LocalMachine, Bios, "BaseBoardManufacturer") ?? NA,
            board?.Str("Product") ?? Reg.Str(Registry.LocalMachine, Bios, "BaseBoardProduct") ?? NA,
            bios?.Str("SMBIOSBIOSVersion") ?? Reg.Str(Registry.LocalMachine, Bios, "BIOSVersion") ?? NA, date);
    }

    private static List<MemoryModule> ReadModules() =>
        Wmi.Query(Wmi.Cim, "SELECT DeviceLocator, Capacity, ConfiguredClockSpeed, Speed, Manufacturer FROM Win32_PhysicalMemory").Rows
            .Select(r => new MemoryModule(r.Str("DeviceLocator") ?? "Yuva", r.Num("Capacity") ?? 0, r.Num("ConfiguredClockSpeed") ?? r.Num("Speed"), r.Str("Manufacturer"))).ToList();

    public static List<AdapterInfo> ReadAdapters()
    {
        var list = new List<AdapterInfo>();
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); } catch (NetworkInformationException) { return list; }
        foreach (var n in all.Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)))
        {
            string ip = "—", gateway = "—", dns = "—";
            try
            {
                var p = n.GetIPProperties();
                ip = Join(p.UnicastAddresses.Where(a => !a.Address.IsIPv6LinkLocal).Select(a => a.Address.ToString()));
                gateway = Join(p.GatewayAddresses.Select(a => a.Address.ToString()).Where(a => a != "0.0.0.0"));
                dns = Join(p.DnsAddresses.Where(a => !a.IsIPv6SiteLocal).Select(a => a.ToString()));
            }
            catch (Exception ex) when (ex is NetworkInformationException or NotImplementedException or PlatformNotSupportedException) { }
            var up = n.OperationalStatus == OperationalStatus.Up;
            list.Add(new AdapterInfo(n.Name, n.Description,
                n.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Wireless80211 => "Kablosuz (Wi-Fi)",
                    NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => "Kablolu (Ethernet)",
                    NetworkInterfaceType.Ppp => "PPP / VPN",
                    _ => "Diğer",
                }, up, up && n.Speed > 0 ? $"{Tr.Number(n.Speed / 1e6)} Mbit/sn" : "—", ip, gateway, dns));
        }
        return list.OrderByDescending(a => a.Up).ThenByDescending(a => a.Gateway != "—").ToList();

        static string Join(IEnumerable<string> items) => string.Join(", ", items.Distinct()) is { Length: > 0 } s ? s : "—";
    }
}
