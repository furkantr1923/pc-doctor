using System.Windows.Threading;

namespace PcDoctor.App.ViewModels;

public sealed record NavGroup(string Title, IReadOnlyList<PageViewModel> Pages);
public sealed partial class ToastItem(string message, Severity severity) : ObservableObject { public string Message { get; } = message; public Severity Severity { get; } = severity; }

public sealed partial class DialogViewModel(ConfirmRequest request) : ObservableObject
{
    private readonly TaskCompletionSource<bool> _result = new();
    public ConfirmRequest Request { get; } = request;
    public Task<bool> Result => _result.Task;
    [RelayCommand] private void Accept() => _result.TrySetResult(true);
    [RelayCommand] private void Reject() => _result.TrySetResult(false);
}

public sealed partial class MainViewModel : ObservableObject, IShell
{
    private readonly Host _host;

    public MainViewModel(Host host)
    {
        _host = host;
        Live = new LiveMetrics(host.Monitor, host.Settings, Dispatcher.CurrentDispatcher);
        Dashboard = new DashboardViewModel(host, this, Live);
        Groups =
        [
            new("İzle", [Dashboard, new HardwareViewModel(host, this, Live), new HealthViewModel(host, this), new DiagnosticsViewModel(host, this)]),
            new("Bakım", [new CleanupViewModel(host, this), new OptimizeViewModel(host, this), new DriversViewModel(host, this), new DisksViewModel(host, this)]),
            new("Koru ve test et", [new SecurityViewModel(host, this), new GamingViewModel(host, this, Live), new NetworkViewModel(host, this)]),
            new("Uygulama", [new ReportsViewModel(host, this), new SettingsViewModel(host, this), new AboutViewModel(host, this)]),
        ];
        Pages = Groups.SelectMany(g => g.Pages).ToList();
        _current = Dashboard;
    }

    public LiveMetrics Live { get; }
    public DashboardViewModel Dashboard { get; }
    public IReadOnlyList<NavGroup> Groups { get; }
    public IReadOnlyList<PageViewModel> Pages { get; }
    public ObservableCollection<ToastItem> Toasts { get; } = [];
    public string WindowTitle => ElevationService.IsElevated ? "PC Doctor (Yönetici)" : "PC Doctor";

    [ObservableProperty] private PageViewModel _current;
    [ObservableProperty] private DialogViewModel? _dialog;

    /// <summary>Otomatik testte onay pencerelerini yanıtlamak için.</summary>
    public Func<ConfirmRequest, bool>? AutoAnswer { get; set; }

    partial void OnCurrentChanged(PageViewModel? oldValue, PageViewModel newValue)
    {
        oldValue?.Leave();
        _ = EnterAsync(newValue);
    }

    public async Task EnterAsync(PageViewModel page)
    {
        try { await page.EnterAsync(); }
        catch (Exception ex) { _host.Log.Error("Sayfa açılamadı: " + page.Key, ex); Toast("Sayfa verileri yüklenemedi: " + ex.Message, Severity.Warning); }
    }

    [RelayCommand] private void Go(PageViewModel page) => Current = page;

    public void Navigate(string page, string? tab = null)
    {
        if (Pages.FirstOrDefault(p => p.Key == page) is not { } target) return;
        Current = target;
        if (tab is not null) target.OpenTab(tab);
    }

    public void OpenAction(string key)
    {
        switch (key)
        {
            case "services": ProcessRunner.Open("services.msc"); break;
            case "update": ProcessRunner.Open("ms-settings:windowsupdate"); break;
            case "devices": ProcessRunner.Open("devmgmt.msc"); break;
            default:
                if (Pages.Any(p => p.Key == key)) Navigate(key);
                // Yalnızca uygulamanın içinde tanımlı adres türleri açılır.
                else if (key.StartsWith("https://", StringComparison.Ordinal) || key.StartsWith("ms-settings:", StringComparison.Ordinal) || key.StartsWith("windowsdefender:", StringComparison.Ordinal))
                    if (!ProcessRunner.Open(key)) Toast("Windows bu sayfayı açamadı.", Severity.Warning);
                break;
        }
    }

    public async Task<bool> ConfirmAsync(ConfirmRequest request)
    {
        if (AutoAnswer is not null) return AutoAnswer(request);
        if (Dialog is not null) return false;
        Dialog = new DialogViewModel(request);
        try { return await Dialog.Result; } finally { Dialog = null; }
    }

    public async void Toast(string message, Severity severity = Severity.Normal)
    {
        var item = new ToastItem(message, severity);
        if (Toasts.Count >= 4) Toasts.RemoveAt(0);
        Toasts.Add(item);
        await Task.Delay(severity >= Severity.Warning ? 9000 : 5000);
        Toasts.Remove(item);
    }

    [RelayCommand] private void CloseToast(ToastItem item) => Toasts.Remove(item);
}
