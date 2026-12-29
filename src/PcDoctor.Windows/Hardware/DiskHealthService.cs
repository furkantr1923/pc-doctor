using System.Text;
using PcDoctor.Core.Models;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Hardware;

public sealed record VolumeInfo(string Letter, string Label, string Format, long Total, long Free)
{
    public long Used => Total - Free;
    public double UsedPercent => Total > 0 ? 100.0 * Used / Total : 0;
}

/// <summary>Sürücünün kendi bildirdiği SMART değerleri. Bildirmediği alanlar null kalır.</summary>
public sealed record SmartInfo(string Source, double? TemperatureC, int? PercentUsed, int? AvailableSpare, long? PowerOnHours,
    long? PowerCycles, long? UnsafeShutdowns, long? MediaErrors, double? BytesWritten, bool? CriticalWarning)
{
    public int? RemainingLife => PercentUsed is { } p ? Math.Clamp(100 - p, 0, 100) : null;
}

public sealed record PhysicalDisk(int Number, string Model, string Kind, string Bus, long? Size, Severity Health, string HealthText, SmartInfo? Smart, string? SmartNote);

public sealed class DiskHealthService
{
    public static List<VolumeInfo> Volumes()
    {
        var list = new List<VolumeInfo>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                list.Add(new VolumeInfo(d.Name.TrimEnd('\\'), string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Yerel Disk" : d.VolumeLabel, d.DriveFormat, d.TotalSize, d.TotalFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    public Task<List<PhysicalDisk>> GetDisksAsync(IReadOnlyDictionary<int, SmartInfo>? elevated = null) => Task.Run(() => GetDisks(elevated));

    private static List<PhysicalDisk> GetDisks(IReadOnlyDictionary<int, SmartInfo>? elevated)
    {
        var rows = Wmi.Query(Wmi.Storage, "SELECT DeviceId, FriendlyName, MediaType, BusType, HealthStatus, Size FROM MSFT_PhysicalDisk");
        var disks = new List<PhysicalDisk>();
        foreach (var r in rows.Rows)
        {
            if (!int.TryParse(r.Str("DeviceId"), out var number)) continue;
            var bus = r.Num("BusType") switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 10 => "SAS", 8 => "RAID", 12 or 13 => "SD kart", 15 or 16 => "Sanal", _ => "Diğer" };
            var kind = r.Num("MediaType") switch { 4 => "SSD", 3 => "HDD", 5 => "SCM", _ => KindFromDevice(number) };
            var (health, text) = r.Num("HealthStatus") switch
            {
                0 => (Severity.Normal, "Sağlıklı"),
                1 => (Severity.Warning, "Uyarı bildiriyor"),
                2 => (Severity.Critical, "Arıza bildiriyor"),
                _ => (Severity.Information, "Sürücü durum bildirmiyor"),
            };
            disks.Add(Complete(new PhysicalDisk(number, r.Str("FriendlyName") ?? "Disk " + number, kind, bus, r.Num("Size"), health, text, null, null), elevated));
        }
        if (disks.Count == 0)
            for (var i = 0; i < 16; i++) // WMI yoksa aygıta doğrudan sor
                if (Describe(i) is { } d) disks.Add(Complete(new PhysicalDisk(i, d.Model, KindFromDevice(i), d.Bus, null, Severity.Information, "Windows durum bilgisi alınamadı", null, null), elevated));
        return disks.OrderBy(d => d.Number).ToList();
    }

    private static PhysicalDisk Complete(PhysicalDisk d, IReadOnlyDictionary<int, SmartInfo>? elevated)
    {
        var smart = ReadNvmeLog(d.Number) ?? elevated?.GetValueOrDefault(d.Number);
        string? note = smart is null ? "Bu sürücü SMART bilgisini standart yolla vermiyor. “Ayrıntılı oku” ile yönetici izni vererek yeniden deneyebilirsin." : null;
        var (health, text) = (d.Health, d.HealthText);
        if (smart is { CriticalWarning: true }) (health, text) = (Severity.Critical, "Sürücü kritik uyarı bildiriyor");
        else if (smart is { PercentUsed: >= 100 } && health < Severity.Critical) (health, text) = (Severity.Warning, "Yazma ömrü dolmuş");
        else if (smart is { PercentUsed: >= 85 } && health < Severity.Warning) (health, text) = (Severity.Warning, "Yazma ömrünün sonuna yaklaşıyor");
        return d with { Smart = smart, SmartNote = note, Health = health, HealthText = text };
    }

    /// <summary>Yönetici izniyle çalışan yardımcı süreçte çağrılır: SATA diskler için Windows güvenilirlik sayaçları.</summary>
    public static Dictionary<int, SmartInfo> ReadReliability()
    {
        var map = new Dictionary<int, SmartInfo>();
        var predict = Wmi.Query(Wmi.Hardware, "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus");
        bool? anyFailure = predict.Rows.Count > 0 ? predict.Rows.Any(r => r.Flag("PredictFailure") == true) : null;
        var rows = Wmi.Query(Wmi.Storage, "SELECT * FROM MSFT_StorageReliabilityCounter").Rows;
        foreach (var r in rows)
        {
            if (!int.TryParse(r.Str("DeviceId"), out var n)) continue;
            double? temp = r.Num("Temperature") is { } t and > 0 and < 120 ? t : null;
            map[n] = new SmartInfo("Windows güvenilirlik sayacı", temp, r.Num("Wear") is { } w and >= 0 and <= 255 ? (int)w : null, null, r.Num("PowerOnHours"),
                r.Num("StartStopCycleCount"), null, r.Num("ReadErrorsUncorrected"), null,
                rows.Count == 1 ? anyFailure : anyFailure == false ? false : null);
        }
        return map;
    }

    // --- Doğrudan aygıt sorguları (0 erişim hakkıyla; yazma yapılamaz) ---

    private static byte[]? Query(int disk, int property, byte[]? extra, int outputSize)
    {
        using var handle = Native.CreateFile($@"\\.\PhysicalDrive{disk}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var input = new byte[Math.Max(12, 8 + (extra?.Length ?? 0))];
        BitConverter.GetBytes(property).CopyTo(input, 0);
        extra?.CopyTo(input, 8);
        var output = new byte[outputSize];
        return Native.DeviceIoControl(handle, 0x002D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, input, input.Length, output, output.Length, out var n, IntPtr.Zero) && n > 0 ? output : null;
    }

    private static string KindFromDevice(int disk) => Query(disk, 7, null, 16) is { } b ? b[8] != 0 ? "HDD" : "SSD" : "Tür bilinmiyor";

    private static (string Model, string Bus)? Describe(int disk)
    {
        if (Query(disk, 0, null, 1024) is not { } b) return null;
        string At(int field) { var o = BitConverter.ToInt32(b, field); if (o <= 0 || o >= b.Length) return ""; var e = Array.IndexOf(b, (byte)0, o); return Encoding.ASCII.GetString(b, o, Math.Max(0, (e < 0 ? b.Length : e) - o)).Trim(); }
        var model = (At(12) + " " + At(16)).Trim();
        return (model.Length > 0 ? model : "Disk " + disk, BitConverter.ToInt32(b, 28) switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", _ => "Diğer" });
    }

    internal const int NvmeHeader = 8, NvmeProtocolData = 40, NvmeLogSize = 512;

    private static SmartInfo? ReadNvmeLog(int disk)
    {
        var request = new byte[NvmeProtocolData + NvmeLogSize];
        // STORAGE_PROTOCOL_SPECIFIC_DATA: NVMe (3), günlük sayfası (2), sağlık günlüğü 0x02
        foreach (var (offset, value) in new[] { (0, 3), (4, 2), (8, 2), (12, 0), (16, NvmeProtocolData), (20, NvmeLogSize) }) BitConverter.GetBytes(value).CopyTo(request, offset);
        return Query(disk, 50, request, NvmeHeader + NvmeProtocolData + NvmeLogSize) is { } b ? ParseNvme(b.AsSpan(NvmeHeader + NvmeProtocolData)) : null;
    }

    /// <summary>NVMe belirtiminin "SMART / Health Information" (0x02) günlüğünü çözümler.</summary>
    internal static SmartInfo? ParseNvme(ReadOnlySpan<byte> log)
    {
        var kelvin = BitConverter.ToUInt16(log[1..]);
        if (kelvin == 0 && log[3] == 0 && log[5] == 0) return null; // boş yanıt
        static long Long(ReadOnlySpan<byte> s) => (long)Math.Min(BitConverter.ToUInt64(s), long.MaxValue);
        return new SmartInfo("NVMe sağlık günlüğü", kelvin is > 200 and < 450 ? kelvin - 273 : null, log[5], log[3], Long(log[128..]),
            Long(log[112..]), Long(log[144..]), Long(log[160..]), Long(log[48..]) * 512_000.0, log[0] != 0);
    }
}
