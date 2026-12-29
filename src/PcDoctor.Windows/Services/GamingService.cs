using System.Diagnostics;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using PcDoctor.Core.Common;
using PcDoctor.Core.Monitoring;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

public sealed record GameProcess(int Pid, string Name, string Title, string? Path, string Basis);

/// <summary>Oyun algılama: yalnızca pencere bilgisi ve dosya yolu okunur, oyunun belleğine dokunulmaz.</summary>
public static class GameDetector
{
    private static readonly string[] Libraries = [@"\steamapps\common\", @"\Epic Games\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\Riot Games\", @"\EA Games\", @"\Origin Games\", @"\Ubisoft Game Launcher\games\", @"\Rockstar Games\"];
    private static readonly string[] Launchers = ["steam", "steamwebhelper", "epicgameslauncher", "riotclientservices", "riotclientux", "eadesktop", "upc", "galaxyclient", "launcher", "crashhandler", "unitycrashhandler64", "easyanticheat"];
    private static readonly string[] NotGames = ["explorer", "applicationframehost", "searchhost", "shellexperiencehost", "startmenuexperiencehost", "lockapp", "pcdoctor", "chrome", "msedge", "firefox", "brave", "opera", "vlc", "powerpnt", "devenv", "code"];

    internal static bool IsInGameLibrary(string? path) => path is not null && Libraries.Any(l => path.Contains(l, StringComparison.OrdinalIgnoreCase));

    public static List<GameProcess> Detect()
    {
        var list = new List<GameProcess>();
        var fullscreen = FullScreenProcess();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    var name = p.ProcessName;
                    if (NotGames.Contains(name, StringComparer.OrdinalIgnoreCase) || Launchers.Any(l => name.Equals(l, StringComparison.OrdinalIgnoreCase))) continue;
                    var path = Native.ProcessPath(p.Id);
                    var basis = IsInGameLibrary(path) ? "Oyun kitaplığı klasöründe" : p.Id == fullscreen ? "Tam ekran çalışıyor" : null;
                    if (basis is not null) list.Add(new GameProcess(p.Id, name, string.IsNullOrWhiteSpace(p.MainWindowTitle) ? name : p.MainWindowTitle, path, basis));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        return list.OrderByDescending(g => IsInGameLibrary(g.Path)).ToList();
    }

    private static int FullScreenProcess()
    {
        var window = Native.GetForegroundWindow();
        if (window == IntPtr.Zero || !Native.GetWindowRect(window, out var r)) return 0;
        var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfo>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(window, 2), ref info)) return 0;
        var m = info.Monitor;
        if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return 0;
        Native.GetWindowThreadProcessId(window, out var pid);
        return pid;
    }
}

/// <summary>
/// FPS ölçümü: Windows olay izleme (ETW) üzerinden DirectX'in "kare sunuldu" olaylarını sayar.
/// Oyuna kod enjekte edilmez. Yönetici izni gerekir. Vulkan/OpenGL oyunlarda olay gelmeyebilir; o zaman değer gösterilmez.
/// </summary>
public sealed class FpsMonitor(IAppLog log) : IDisposable
{
    private const string SessionName = "PCDoctor-FPS";
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int MaxFrames = 400_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<ulong, List<double>> _chains = [];
    private TraceEventSession? _session;
    private Task? _pump;
    private int _pid;

    public bool Running => _session is not null;

    public string? Start(int pid)
    {
        if (Running) return null;
        if (!ElevationService.IsElevated) return "FPS ölçümü için PC Doctor'un yönetici olarak çalışması gerekiyor.";
        _pid = pid;
        lock (_gate) _chains.Clear();
        try
        {
            _session = new TraceEventSession(SessionName) { StopOnDispose = true, BufferSizeMB = 16 };
            _session.EnableProvider(Dxgi, TraceEventLevel.Informational, ulong.MaxValue, new TraceEventProviderOptions { EventIDsToEnable = [42, 55] });
            _session.EnableProvider(D3D9, TraceEventLevel.Informational, ulong.MaxValue, new TraceEventProviderOptions { EventIDsToEnable = [1] });
            _session.Source.AllEvents += OnEvent;
            var source = _session.Source;
            _pump = Task.Factory.StartNew(() => { try { source.Process(); } catch (Exception ex) { log.Error("FPS izleme durdu", ex); } }, TaskCreationOptions.LongRunning);
            log.Info($"FPS ölçümü başladı (süreç {pid})");
            return null;
        }
        catch (Exception ex)
        {
            log.Error("FPS ölçümü başlatılamadı", ex);
            _session?.Dispose();
            _session = null;
            return "Windows olay izleme başlatılamadı: " + ex.Message;
        }
    }

    private void OnEvent(TraceEvent e)
    {
        if (e.ProcessID != _pid) return;
        var dxgi = e.ProviderGuid == Dxgi;
        if (dxgi ? (int)e.ID is not (42 or 55) : e.ProviderGuid != D3D9 || (int)e.ID != 1) return;
        var size = e.PointerSize;
        if (e.EventDataLength < size + 4) return;
        var data = e.EventData();
        if (dxgi && (BitConverter.ToUInt32(data, size) & 1) != 0) return; // DXGI_PRESENT_TEST: ekrana kare göndermez
        var chain = size == 8 ? BitConverter.ToUInt64(data) : BitConverter.ToUInt32(data);
        lock (_gate)
        {
            if (!_chains.TryGetValue(chain, out var list)) _chains[chain] = list = new List<double>(4096);
            if (list.Count < MaxFrames) list.Add(e.TimeStampRelativeMSec);
        }
    }

    /// <param name="lastMs">Yalnızca son bu kadar milisaniyeyi özetle (canlı gösterim); 0 ise tamamını.</param>
    public FrameSummary? Summary(double lastMs = 0)
    {
        List<double> frames;
        lock (_gate)
        {
            // Katman (overlay) pencereleri ayrı zincir kullanır; en çok kare sunan zincir oyunun kendisidir.
            var main = _chains.Values.MaxBy(c => c.Count);
            if (main is null || main.Count == 0) return null;
            var from = lastMs > 0 ? main.FindLastIndex(t => t < main[^1] - lastMs) + 1 : 0;
            frames = main.GetRange(from, main.Count - from);
        }
        return FrameStatistics.Summarize(frames);
    }

    public FrameSummary? Stop()
    {
        var summary = Summary();
        var session = _session;
        _session = null;
        session?.Dispose();
        try { _pump?.Wait(2000); } catch (AggregateException) { }
        if (session is not null) log.Info("FPS ölçümü bitti");
        return summary;
    }

    public void Dispose() => Stop();
}
