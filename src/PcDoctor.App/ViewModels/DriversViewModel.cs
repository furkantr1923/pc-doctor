namespace PcDoctor.App.ViewModels;

public sealed partial class DriversViewModel : PageViewModel
{
    public DriversViewModel(Host host, IShell shell) : base(host, shell, "drivers", "Sürücüler", "Kurulu sürücüler, sorunlu aygıtlar, yedekleme", "Puzzle") { }

    private IReadOnlyList<DriverEntry> _all = [];
    [ObservableProperty] private IReadOnlyList<DriverEntry> _drivers = [];
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _onlyProblems;
    [ObservableProperty] private string _summary = "Sürücü listesi okunuyor…";
    [ObservableProperty] private Severity _summarySeverity = Severity.Information;
    [ObservableProperty] private IReadOnlyList<PendingUpdate> _updates = [];
    [ObservableProperty] private string _updateText = "Windows Update'in bu bilgisayar için önerdiği sürücüleri sorar. Yalnızca listeler; kurulumu Windows Update yapar.";
    public OfficialLink[] Links => DriverService.Links;

    partial void OnSearchChanged(string value) => Filter();
    partial void OnOnlyProblemsChanged(bool value) => Filter();
    private void Filter() => Drivers = _all.Where(d => (!OnlyProblems || d.Severity >= Severity.Warning)
        && (Search.Length == 0 || d.Device.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || d.Manufacturer.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || d.Class.Contains(Search, StringComparison.CurrentCultureIgnoreCase))).ToList();

    public override Task EnterAsync() => _all.Count == 0 ? Load() : Task.CompletedTask;

    [RelayCommand]
    private Task Load() => RunAsync("Sürücüler okunuyor, 10–30 saniye sürebilir…", async _ =>
    {
        var (items, error) = await DriverService.ListAsync();
        _all = items;
        var bad = items.Count(d => d.Severity >= Severity.Warning);
        (Summary, SummarySeverity) = items.Count == 0 ? ("Sürücü listesi alınamadı" + (error is null ? "" : ": " + error), Severity.Information)
            : bad == 0 ? ($"{items.Count} sürücü listelendi, sorunlu aygıt yok", Severity.Normal) : ($"{bad} aygıt sorun bildiriyor", items.Max(d => d.Severity));
        Filter();
    });

    [RelayCommand]
    private Task CheckUpdates() => RunAsync("Windows Update'e soruluyor…", async _ =>
    {
        var u = await UpdateService.GetAsync(online: true);
        Updates = u.Pending?.Where(p => p.IsDriver).ToList() ?? [];
        UpdateText = u.Error is not null ? "Windows Update yanıt vermedi: " + u.Error : Updates.Count == 0 ? "Windows Update bu bilgisayar için bekleyen sürücü önermiyor. Üreticinin sitesinde daha yeni bir sürüm olabilir; yeni olması tek başına kurman gerektiği anlamına gelmez." : $"{Updates.Count} sürücü öneriliyor. Kurmak için Windows Update'i aç.";
    });

    [RelayCommand]
    private async Task Backup()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Yedeğin kaydedileceği klasörü seç" };
        if (d.ShowDialog() != true) return;
        var folder = Path.Combine(d.FolderName, $"Surucu-Yedegi-{DateTime.Now:yyyyMMdd-HHmm}");
        if (!await Shell.ConfirmAsync(new("Sürücüler yedeklensin mi?", "Windows'un pnputil aracı, sonradan yüklenmiş sürücü paketlerini seçtiğin klasöre kopyalar. Yönetici izni istenecek.", "Sürücüler değişmez. Yedek 1–4 GB yer kaplayabilir.", RiskLevel.None, "Yedekle", [folder]))) return;
        Directory.CreateDirectory(folder);
        await RunAsync("Sürücüler dışa aktarılıyor…", async ct =>
        {
            var r = await Host.Drivers.BackupAsync(folder, null, ct);
            if (!r.Success && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Driver, "Sürücü yedeği", r.Message, 0, r.Success));
            Report(r);
        });
    }

    [RelayCommand]
    private async Task Restore()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Sürücü yedeği klasörünü seç" };
        if (d.ShowDialog() != true) return;
        if (!await Shell.ConfirmAsync(new("Sürücüler geri yüklensin mi?", "Klasördeki sürücü paketleri Windows'a eklenir ve uyan aygıtlara kurulur. Windows her paketin imzasını denetler. Yalnızca bu bilgisayarda aldığın yedeği kullan.",
                "Ekran kısa süre kararabilir, yeniden başlatma gerekebilir.", RiskLevel.Medium, "Geri yükle", [d.FolderName], "Önce geri yükleme noktası oluşturman önerilir (Performans sayfası).", true))) return;
        await RunAsync("Sürücüler geri yükleniyor…", async ct =>
        {
            var r = await Host.Drivers.RestoreAsync(d.FolderName, null, ct);
            Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Driver, "Sürücü geri yükleme", r.Message, 0, r.Success));
            Report(r);
        });
    }
}
