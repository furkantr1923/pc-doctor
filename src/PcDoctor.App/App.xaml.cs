using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using PcDoctor.App.Controls;
using PcDoctor.App.ViewModels;

namespace PcDoctor.App;

public partial class App : Application
{
    private const string InstanceName = "PCDoctor.TekOrnek", ShowSignal = "PCDoctor.Goster";
    private Mutex? _mutex;
    private EventWaitHandle? _show;
    private Host? _host;
    private MainViewModel? _vm;
    private MainWindow? _window;
    private MiniWindow? _mini;
    private TrayIcon? _tray;
    private DispatcherTimer? _maintenance;

    public bool MiniVisible => _mini is { IsVisible: true };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Tr.Culture;

        // Yönetici izniyle çalışan yardımcı süreç: pencere açmaz, tek görevi yapıp kapanır.
        if (args is ["--elevated", var task, var folder])
        {
            Task.Run(async () => { var code = await ElevationService.HelperMainAsync(task, folder); Dispatcher.Invoke(() => Shutdown(code)); });
            return;
        }

        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("tr-TR")));
        var selfTest = Array.IndexOf(args, "--self-test");
        if (Array.IndexOf(args, "--wait-for") is var w and >= 0 && w + 1 < args.Length && int.TryParse(args[w + 1], out var pid)) WaitForExit(pid);
        if (selfTest < 0 && !ClaimSingleInstance()) { Shutdown(); return; }

        _host = new Host(selfTest >= 0 && selfTest + 1 < args.Length ? new AppPaths(Path.Combine(args[selfTest + 1], "veri")) : AppPaths.Default());
        DispatcherUnhandledException += (_, x) =>
        {
            _host.Log.Error("Beklenmeyen hata", x.Exception);
            _vm?.Toast("Beklenmeyen bir hata oluştu ama uygulama çalışmaya devam ediyor. Ayrıntı günlükte.", Severity.Warning);
            x.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, x) => { _host.Log.Error("Arka plan hatası", x.Exception); x.SetObserved(); };

        var s = _host.Settings.Current;
        ThemeManager.Apply(s.Theme, s.Accent);
        RingGauge.Animate = s.Animations && selfTest < 0;
        Host.RegisterReportFonts();
        _host.Log.Prune();
        _host.Log.Info($"PC Doctor {Host.Version} başladı ({(ElevationService.IsElevated ? "yönetici" : "standart")} yetki)");

        _vm = new MainViewModel(_host);
        _window = new MainWindow(_vm, _host.Settings);
        MainWindow = _window;

        if (selfTest >= 0) { _ = new SelfTest(_host, _vm, _window, args[selfTest + 1]).RunAsync(); return; }

        _tray = new TrayIcon(ShowMain, ShowMini, () => { ShowMain(); _vm.Navigate("dashboard"); _vm.Dashboard.FullScanCommand.Execute(null); }, SetMonitoring, () => _host.Monitor.Running, ExitCompletely);
        _host.Monitor.Alerted += a => Dispatcher.BeginInvoke(() => Notify(a.Title, a.Message, true));
        _host.Monitor.Sampled += x => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _tray?.SetText($"PC Doctor · İşlemci {x.Cpu.Format("%")} · Bellek {x.Ram.Format("%")}"));
        _host.Maintenance.Notify += (t, m) => Dispatcher.BeginInvoke(() => Notify(t, m, false));

        if (!args.Contains("--tray")) ShowMain();
        if (Array.IndexOf(args, "--page") is var p and >= 0 && p + 1 < args.Length) _vm.Navigate(args[p + 1]);
        else _ = _vm.EnterAsync(_vm.Current);
        if (s.MonitoringEnabled) _host.Monitor.Start();
        if (_host.Settings.RecoveredFrom is not null) _vm.Toast("Ayar dosyası bozuktu, varsayılan ayarlar yüklendi. Eski dosya yedeklendi.", Severity.Warning);

        _maintenance = new DispatcherTimer(TimeSpan.FromMinutes(5), DispatcherPriority.Background, async (_, _) => await MaintenanceTick(), Dispatcher);
        _ = AfterStartupAsync();
    }

    /// <summary>Açılışı yavaşlatmamak için isteğe bağlı işler pencere göründükten sonra yapılır.</summary>
    private async Task AfterStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (_host is null) return;
        await MaintenanceTick();
        if (_host.Settings.Current.CheckOnStartup)
            try
            {
                var r = await _host.Diagnostics.RunAsync(DiagnosticScope.Performance);
                if (r.Findings.Count(f => f.Severity >= Severity.Warning) is var n and > 0) Notify("Açılış denetimi", $"{n} konu ilgini bekliyor.", true);
            }
            catch (Exception ex) { _host.Log.Error("Açılış denetimi başarısız", ex); }
        if (_host.Maintenance.Reminder(DateTime.Now) is { } text) Notify("Hatırlatma", text, false);
    }

    private async Task MaintenanceTick()
    {
        try { if (_host is not null) await _host.Maintenance.TickAsync(DateTime.Now); }
        catch (Exception ex) { _host?.Log.Error("Zamanlanmış bakım başarısız", ex); }
    }

    private void Notify(string title, string text, bool warning)
    {
        if (_host?.Settings.Current.NotificationsEnabled != true) return;
        if (_window is { IsVisible: true, IsActive: true }) _vm?.Toast($"{title}: {text}", warning ? Severity.Warning : Severity.Information);
        else _tray?.Notify(title, text, warning);
    }

    private void SetMonitoring(bool on)
    {
        if (_host is null) return;
        _host.Settings.Current.MonitoringEnabled = on;
        _host.Settings.Save();
        if (on) _host.Monitor.Start(); else Task.Run(_host.Monitor.Stop);
    }

    private void ShowMain()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void ShowMini()
    {
        if (_vm is null) return;
        if (_mini is null)
        {
            _mini = new MiniWindow(_vm.Live);
            _mini.Closed += (_, _) => { _mini = null; if (_window is not { IsVisible: true }) _vm.Live.IsVisible = false; };
        }
        _vm.Live.IsVisible = true;
        _mini.Show();
        _mini.Activate();
    }

    public void ExitCompletely()
    {
        _host?.Log.Info("PC Doctor kapandı");
        _maintenance?.Stop();
        _tray?.Dispose();
        _tray = null;
        _mini?.Close();
        if (_window is not null) { _window.AllowClose = true; _window.Close(); }
        _host?.Dispose();
        Shutdown();
    }

    private bool ClaimSingleInstance()
    {
        _mutex = new Mutex(true, InstanceName, out var first);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
        if (!first) { _show.Set(); return false; } // açık olan pencereyi öne getir
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private static void WaitForExit(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(8000); }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
