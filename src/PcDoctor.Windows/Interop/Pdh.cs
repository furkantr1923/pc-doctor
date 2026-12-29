using System.Runtime.InteropServices;

namespace PcDoctor.Windows.Interop;

/// <summary>
/// Windows performans sayaçları (PDH). İngilizce sayaç adları kullanılır, böylece Türkçe Windows'ta da çalışır.
/// </summary>
internal sealed class Pdh : IDisposable
{
    private const uint FormatDouble = 0x200, NoCap = 0x8000, MoreData = 0x800007D2;

    [StructLayout(LayoutKind.Explicit)] private struct CounterValue { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }
    [StructLayout(LayoutKind.Sequential)] private struct CounterItem { public IntPtr Name; public CounterValue Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);

    private readonly Dictionary<string, IntPtr> _counters = [];
    private IntPtr _query;
    private IntPtr _buffer;
    private uint _bufferSize;

    public Pdh()
    {
        try { if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) _query = IntPtr.Zero; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { _query = IntPtr.Zero; }
    }

    public bool Add(string path)
    {
        if (_query == IntPtr.Zero) return false;
        try { if (PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out var c) != 0) return false; _counters[path] = c; return true; }
        catch (EntryPointNotFoundException) { return false; }
    }

    public void Collect() { if (_query != IntPtr.Zero && _counters.Count > 0) PdhCollectQueryData(_query); }

    public double? Value(string path) =>
        _counters.TryGetValue(path, out var c) && PdhGetFormattedCounterValue(c, FormatDouble | NoCap, IntPtr.Zero, out var v) == 0
        && v.Status <= 1 && double.IsFinite(v.Value) ? v.Value : null;

    /// <summary>Joker (*) içeren sayacın bütün örneklerini döndürür.</summary>
    public List<(string Name, double Value)> Values(string path)
    {
        var list = new List<(string, double)>();
        if (!_counters.TryGetValue(path, out var c)) return list;
        var size = _bufferSize;
        var status = PdhGetFormattedCounterArrayW(c, FormatDouble | NoCap, ref size, out var count, _buffer);
        if (status == MoreData)
        {
            _buffer = _buffer == IntPtr.Zero ? Marshal.AllocHGlobal((int)size) : Marshal.ReAllocHGlobal(_buffer, (nint)size);
            _bufferSize = size;
            status = PdhGetFormattedCounterArrayW(c, FormatDouble | NoCap, ref size, out count, _buffer);
        }
        if (status != 0) return list;
        var step = Marshal.SizeOf<CounterItem>();
        for (var i = 0; i < count; i++)
        {
            var item = Marshal.PtrToStructure<CounterItem>(_buffer + i * step);
            if (item.Value.Status <= 1 && double.IsFinite(item.Value.Value)) list.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value.Value));
        }
        return list;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
        _query = _buffer = IntPtr.Zero;
        _counters.Clear();
    }
}
