namespace PcDoctor.App.ViewModels;

public abstract partial class PageViewModel(Host host, IShell shell, string key, string title, string subtitle, string icon) : ObservableObject
{
    private CancellationTokenSource? _cts;

    protected Host Host { get; } = host;
    protected IShell Shell { get; } = shell;
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public string Icon { get; } = icon;
    public bool IsElevated => ElevationService.IsElevated;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] private bool _isBusy;
    [ObservableProperty] private string _busyText = "";
    /// <summary>0–100; belirsizse -1.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIndeterminate))] private double _progress = -1;
    [ObservableProperty] private string[] _tabs = [];
    [ObservableProperty] private int _tab;

    public bool IsIdle => !IsBusy;
    public bool IsIndeterminate => Progress < 0;

    /// <summary>Sayfa her açıldığında çağrılır; pahalı işler sayfa açılmadan yapılmaz.</summary>
    public virtual Task EnterAsync() => Task.CompletedTask;
    public virtual void Leave() { }
    public virtual void OpenTab(string tab) { var i = Array.IndexOf(Tabs, tab); if (i >= 0) Tab = i; }

    /// <summary>İşi iptal edilebilir çalıştırır, hatayı yakalayıp kullanıcıya bildirir. Aynı anda tek iş çalışır.</summary>
    protected async Task<bool> RunAsync(string text, Func<CancellationToken, Task> work)
    {
        if (IsBusy) return false;
        _cts = new CancellationTokenSource();
        BusyText = text;
        Progress = -1;
        IsBusy = true;
        try { await work(_cts.Token); return true; }
        catch (OperationCanceledException) { Shell.Toast("İşlem iptal edildi.", Severity.Information); }
        catch (Exception ex)
        {
            Host.Log.Error($"{Key}: {text}", ex);
            Shell.Toast("İşlem tamamlanamadı: " + ex.Message, Severity.Warning);
        }
        finally { IsBusy = false; _cts.Dispose(); _cts = null; }
        return false;
    }

    protected void Report(OperationResult r) => Shell.Toast(r.Message, r.Success ? Severity.Normal : r.Cancelled ? Severity.Information : Severity.Warning);
    protected void Report(AdminResult r) => Shell.Toast(r.Message, r.Success ? r.Severity : r.Cancelled ? Severity.Information : Severity.Warning);

    [RelayCommand] private void Cancel() { try { _cts?.Cancel(); } catch (ObjectDisposedException) { } }
    [RelayCommand] private void OpenAction(string? action) { if (action is not null) Shell.OpenAction(action); }
    [RelayCommand] private void Reveal(string? path) { if (path is not null) ProcessRunner.Reveal(path); }

    [RelayCommand]
    private async Task RestartElevated()
    {
        if (!await Shell.ConfirmAsync(new("Yönetici olarak yeniden başlat", "PC Doctor kapanıp yönetici izniyle yeniden açılacak. Windows senden onay isteyecek.",
                "İşlemci sıcaklığı, FPS ölçümü, Windows geçici dosyaları gibi yetki isteyen özellikler açılır.", RiskLevel.Low, "Yeniden başlat"))) return;
        if (ElevationService.RestartElevated(Key)) ((App)System.Windows.Application.Current).ExitCompletely();
        else Shell.Toast("Yönetici izni verilmedi.", Severity.Information);
    }
}
