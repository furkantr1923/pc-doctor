using PcDoctor.Core.Cleanup;
using PcDoctor.Core.Storage;

namespace PcDoctor.App.ViewModels;

public sealed partial class CleanupRow(CleanupCategory category, bool locked, Action changed) : ObservableObject
{
    public CleanupCategory Category { get; } = category;
    public bool Locked { get; } = locked;
    public CleanupPreview? Preview { get; private set; }
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _size = "—";
    [ObservableProperty] private string _detail = locked ? "Yönetici izni gerekiyor" : "";
    partial void OnIsSelectedChanged(bool value) => changed();
    public void Set(CleanupPreview? p, bool running)
    {
        Preview = p;
        Size = p is null ? "—" : Tr.Bytes(p.TotalBytes);
        Detail = p is null ? "" : $"{Tr.Number(p.Items.Count)} dosya" + (running ? " · tarayıcı açık, kullanımdakiler atlanır" : "") + (p.Inaccessible > 0 ? $" · {p.Inaccessible} klasöre erişilemedi" : "");
    }
}

public sealed partial class DuplicateRow(string name, FileEntry file, int group) : ObservableObject
{
    public string Name { get; } = name;
    public FileEntry File { get; } = file;
    public int Group { get; } = group;
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class CleanupViewModel : PageViewModel
{
    public CleanupViewModel(Host host, IShell shell) : base(host, shell, "cleanup", "Temizlik", "Önce gösterir, sonra sorar, sonra siler", "Cleanup")
        => Tabs = ["Geçici dosyalar", "Depolama analizi", "Kopya dosyalar", "Uygulamalar", "Geçmiş"];

    // --- Geçici dosyalar ---
    [ObservableProperty] private IReadOnlyList<CleanupRow> _rows = [];
    [ObservableProperty] private string _total = "—";
    [ObservableProperty] private string _totalDetail = "Neyin silinebileceğini görmek için tara.";
    [ObservableProperty] private bool _scanned;
    [ObservableProperty] private string _recycleBin = "—";
    [ObservableProperty] private bool _recycleBinFull;
    [ObservableProperty] private string _lastResult = "";
    [ObservableProperty] private IReadOnlyList<string> _skipped = [];

    public override Task EnterAsync()
    {
        if (Rows.Count == 0) BuildRows();
        ShowRecycleBin();
        ShowHistory();
        return Task.CompletedTask;
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Tab) && Tab == 3 && Apps.Count == 0 && !IsBusy) _ = LoadApps();
        if (e.PropertyName == nameof(Tab) && Tab == 4) ShowHistory();
    }

    private void BuildRows()
    {
        var s = Host.Settings.Current;
        Rows = CleanupCatalog.Build(s.TempFileMinAgeHours).Select(c => new CleanupRow(c, c.RequiresAdmin && !IsElevated, UpdateTotal) { IsSelected = c.DefaultSelected && !(c.RequiresAdmin && !IsElevated) }).ToList();
        Scanned = false;
    }

    private void ShowRecycleBin()
    {
        var bin = PcDoctor.Windows.Services.RecycleBin.Query();
        RecycleBin_ = bin;
        RecycleBin = bin is null ? Reading.UnsupportedText : bin.Value.Items == 0 ? "Boş" : $"{Tr.Bytes(bin.Value.Bytes)}, {Tr.Number(bin.Value.Items)} öğe";
        RecycleBinFull = bin is { Items: > 0 };
    }
    private (long Bytes, long Items)? RecycleBin_ { get; set; }

    private void UpdateTotal()
    {
        if (!Scanned) return;
        var on = Rows.Where(r => r is { IsSelected: true, Preview: not null }).ToList();
        Total = Tr.Bytes(on.Sum(r => r.Preview!.TotalBytes));
        TotalDetail = $"{Tr.Number(on.Sum(r => r.Preview!.Items.Count))} dosya seçili. Hiçbir şey henüz silinmedi.";
    }

    [RelayCommand]
    private Task ScanTemp() => RunAsync("Geçici dosyalar taranıyor…", async ct =>
    {
        BuildRows();
        LastResult = "";
        Skipped = [];
        var i = 0;
        foreach (var row in Rows)
        {
            Progress = 100.0 * i++ / Rows.Count;
            BusyText = row.Category.Title;
            if (row.Locked) continue;
            row.Set(await Task.Run(() => Host.Cleanup.Scan(row.Category, ct), ct), CleanupCatalog.IsRunning(row.Category));
        }
        Scanned = true;
        UpdateTotal();
    });

    [RelayCommand]
    private async Task CleanTemp()
    {
        var selected = Rows.Where(r => r is { IsSelected: true, Preview.Items.Count: > 0 }).ToList();
        if (selected.Count == 0) { Shell.Toast(Scanned ? "Silinecek dosya seçilmedi." : "Önce tarama yap.", Severity.Information); return; }
        var bytes = selected.Sum(r => r.Preview!.TotalBytes);
        if (!await Shell.ConfirmAsync(new("Seçilen geçici dosyalar silinsin mi?",
                "Aşağıdaki dosyalar kalıcı olarak silinir, Geri Dönüşüm Kutusu'na gitmez. Kullanımda olanlar atlanır.",
                $"Yaklaşık {Tr.Bytes(bytes)} alan açılır.", RiskLevel.Low, "Sil",
                selected.Select(r => $"{r.Category.Title}: {Tr.Number(r.Preview!.Items.Count)} dosya, {r.Size}").ToList(), "Geri alınamaz; yalnızca yeniden oluşturulabilen dosyalar listelenir.", true))) return;
        await RunAsync("Siliniyor…", async ct =>
        {
            long freed = 0;
            int deleted = 0, skipped = 0;
            var samples = new List<string>();
            for (var i = 0; i < selected.Count; i++)
            {
                var row = selected[i];
                BusyText = row.Category.Title;
                var index = i;
                var r = await Task.Run(() => Host.Cleanup.Delete(row.Preview!, new Progress<double>(p => Progress = 100.0 * (index + p) / selected.Count), ct));
                (freed, deleted, skipped) = (freed + r.FreedBytes, deleted + r.Deleted, skipped + r.Skipped);
                samples.AddRange(r.SkippedSamples);
                Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Cleanup, row.Category.Title, $"{r.Deleted} dosya silindi, {r.Skipped} atlandı", r.FreedBytes));
                if (r.Cancelled) break;
            }
            Host.Settings.Current.LastCleanup = DateTime.Now;
            Host.Settings.Save();
            LastResult = $"{Tr.Number(deleted)} dosya silindi, {Tr.Bytes(freed)} alan açıldı." + (skipped > 0 ? $" {Tr.Number(skipped)} dosya atlandı." : "");
            Skipped = samples.Take(40).ToList();
            Shell.Toast(LastResult);
            foreach (var row in Rows.Where(r => !r.Locked)) row.Set(await Task.Run(() => Host.Cleanup.Scan(row.Category, CancellationToken.None)), CleanupCatalog.IsRunning(row.Category));
            UpdateTotal();
            ShowHistory();
        });
    }

    [RelayCommand]
    private async Task EmptyBin()
    {
        if (RecycleBin_ is not { Items: > 0 } bin) return;
        if (!await Shell.ConfirmAsync(new("Geri Dönüşüm Kutusu boşaltılsın mı?", $"Kutudaki {Tr.Number(bin.Items)} öğe kalıcı olarak silinir. İçinde geri almak isteyebileceğin dosya olup olmadığına önce bak.",
                $"{Tr.Bytes(bin.Bytes)} alan açılır.", RiskLevel.Medium, "Boşalt", Undo: "Geri alınamaz.", Danger: true))) return;
        await RunAsync("Geri Dönüşüm Kutusu boşaltılıyor…", async _ =>
        {
            var ok = await Task.Run(PcDoctor.Windows.Services.RecycleBin.Empty);
            if (ok) Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Cleanup, "Geri Dönüşüm Kutusu", $"{bin.Items} öğe silindi", bin.Bytes));
            Shell.Toast(ok ? $"Kutu boşaltıldı, {Tr.Bytes(bin.Bytes)} alan açıldı." : "Windows kutuyu boşaltamadı.", ok ? Severity.Normal : Severity.Warning);
            ShowRecycleBin();
        });
    }

    [RelayCommand] private static void OpenBin() => ProcessRunner.Open("explorer.exe", "shell:RecycleBinFolder");

    // --- Depolama analizi ---
    [ObservableProperty] private string _folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    [ObservableProperty] private StorageReport? _analysis;
    [ObservableProperty] private string _analysisText = "Bir klasör ya da sürücü seçip analiz et. Hiçbir dosya değiştirilmez.";
    [ObservableProperty] private IReadOnlyList<TypeBar> _types = [];
    public sealed record TypeBar(string Name, string Size, string Count, double Percent);

    [RelayCommand]
    private void PickFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Analiz edilecek klasörü seç", InitialDirectory = Directory.Exists(Folder) ? Folder : "" };
        if (d.ShowDialog() == true) Folder = d.FolderName;
    }

    [RelayCommand]
    private Task Analyze() => RunAsync("Klasörler taranıyor…", async ct =>
    {
        if (!Directory.Exists(Folder)) { Shell.Toast("Klasör bulunamadı.", Severity.Warning); return; }
        var progress = new Progress<ScanProgress>(p => BusyText = $"{Tr.Number(p.Files)} dosya, {Tr.Bytes(p.Bytes)} · {p.Current}");
        var r = await Task.Run(() => Host.Analyzer.Analyze(Folder, progress: progress, ct: ct), ct);
        Analysis = r;
        Types = r.Types.Take(9).Select(t => new TypeBar(t.Name, Tr.Bytes(t.Size), $"{Tr.Number(t.Count)} dosya", r.TotalBytes > 0 ? 100.0 * t.Size / r.TotalBytes : 0)).ToList();
        AnalysisText = $"{Tr.Number(r.FileCount)} dosya, {Tr.Number(r.FolderCount)} klasör, toplam {Tr.Bytes(r.TotalBytes)}" + (r.Inaccessible > 0 ? $" · izin olmadığı için {Tr.Number(r.Inaccessible)} klasör atlandı" : "");
    });

    [RelayCommand]
    private async Task RecycleFile(FileEntry? file)
    {
        if (file is null || !await ConfirmRecycle([file])) return;
        await Recycle([file]);
    }

    private Task<bool> ConfirmRecycle(IReadOnlyList<FileEntry> files) => Shell.ConfirmAsync(new(
        files.Count == 1 ? "Dosya Geri Dönüşüm Kutusu'na taşınsın mı?" : $"{files.Count} dosya Geri Dönüşüm Kutusu'na taşınsın mı?",
        "PC Doctor bu dosyalara ihtiyacın olup olmadığını bilemez. Emin olmadığın dosyayı silme.",
        $"{Tr.Bytes(files.Sum(f => f.Size))}; alan, kutuyu boşalttığında açılır.", RiskLevel.Medium, "Kutuya taşı", files.Select(f => f.Path).ToList(), "Geri Dönüşüm Kutusu'ndan geri yükleyebilirsin.", true));

    private async Task<List<FileEntry>> Recycle(IReadOnlyList<FileEntry> files)
    {
        var done = new List<FileEntry>();
        var errors = new List<string>();
        await RunAsync("Taşınıyor…", async ct =>
        {
            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                BusyText = f.Name;
                var error = await Task.Run(() => PcDoctor.Windows.Services.RecycleBin.Send(f.Path));
                if (error is null) { done.Add(f); Host.Log.Info("Geri Dönüşüm Kutusu'na taşındı: " + f.Path); } else errors.Add($"{f.Name}: {error}");
            }
        });
        if (done.Count > 0) Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Cleanup, "Geri Dönüşüm Kutusu'na taşıma", $"{done.Count} dosya", done.Sum(f => f.Size)));
        Shell.Toast(errors.Count == 0 ? $"{done.Count} dosya kutuya taşındı." : "Taşınamayan: " + string.Join("; ", errors.Take(3)), errors.Count == 0 ? Severity.Normal : Severity.Warning);
        if (Analysis is { } a) Analysis = a with { LargeFiles = a.LargeFiles.Except(done).ToList(), OldFiles = a.OldFiles.Except(done).ToList() };
        Duplicates = Duplicates.Where(d => !done.Contains(d.File)).ToList();
        ShowRecycleBin();
        return done;
    }

    // --- Kopya dosyalar ---
    [ObservableProperty] private IReadOnlyList<DuplicateRow> _duplicates = [];
    [ObservableProperty] private string _duplicateText = "1 MB ve üzeri dosyaların içeriği karşılaştırılır; yalnızca birebir aynı olanlar listelenir.";

    [RelayCommand]
    private Task FindDuplicates() => RunAsync("Dosyalar karşılaştırılıyor…", async ct =>
    {
        if (!Directory.Exists(Folder)) { Shell.Toast("Klasör bulunamadı.", Severity.Warning); return; }
        var groups = await Task.Run(() => Host.Analyzer.FindDuplicatesAsync(Folder, progress: new Progress<ScanProgress>(p => BusyText = p.Current), ct: ct), ct);
        Duplicates = groups.Take(300).SelectMany((g, i) => g.Files.OrderBy(f => f.LastWrite).Select(f => new DuplicateRow($"Grup {i + 1}", f, i))).ToList();
        DuplicateText = groups.Count == 0 ? "Birebir aynı dosya bulunmadı." : $"{groups.Count} grup, fazladan {Tr.Bytes(groups.Sum(g => g.WastedBytes))} yer kaplıyor. Her gruptan en az bir kopya kalmak zorundadır.";
    });

    [RelayCommand]
    private void SelectExtraCopies() { foreach (var g in Duplicates.GroupBy(d => d.Group)) foreach (var (d, i) in g.Select((d, i) => (d, i))) d.IsSelected = i > 0; }

    [RelayCommand]
    private async Task RecycleDuplicates()
    {
        var selected = Duplicates.Where(d => d.IsSelected).ToList();
        if (selected.Count == 0) { Shell.Toast("Dosya seçilmedi.", Severity.Information); return; }
        if (Duplicates.GroupBy(d => d.Group).Any(g => g.All(d => d.IsSelected))) { Shell.Toast("Bir grubun bütün kopyaları seçilmiş. Her gruptan en az birini bırak.", Severity.Warning); return; }
        var files = selected.Select(s => s.File).ToList();
        if (await ConfirmRecycle(files)) await Recycle(files);
    }

    // --- Uygulamalar ---
    private IReadOnlyList<InstalledApp> _allApps = [];
    [ObservableProperty] private IReadOnlyList<InstalledApp> _apps = [];
    [ObservableProperty] private string _appSearch = "";
    [ObservableProperty] private string _appText = "";
    partial void OnAppSearchChanged(string value) => FilterApps();
    private void FilterApps() => Apps = _allApps.Where(a => a.Name.Contains(AppSearch, StringComparison.CurrentCultureIgnoreCase) || a.Publisher.Contains(AppSearch, StringComparison.CurrentCultureIgnoreCase)).ToList();

    [RelayCommand]
    private Task LoadApps() => RunAsync("Uygulamalar listeleniyor…", async _ =>
    {
        _allApps = await InstalledApps.ListAsync();
        AppText = $"{_allApps.Count} uygulama. Boyutlar, uygulamaların Windows'a bildirdiği değerlerdir. Mağaza uygulamaları Windows Ayarları'nda listelenir.";
        FilterApps();
    });

    [RelayCommand]
    private async Task Uninstall(InstalledApp? app)
    {
        if (app is null) return;
        if (await Shell.ConfirmAsync(new($"“{app.Name}” kaldırılsın mı?", "Programın kendi kaldırma sihirbazı açılacak; son onayı orada vereceksin.", "Program ve sihirbazda seçtiğin verileri silinir.", RiskLevel.Medium, "Sihirbazı aç", Undo: "Yeniden kurarak geri yükleyebilirsin.")))
            Report(InstalledApps.Uninstall(app));
    }

    // --- Geçmiş ---
    [ObservableProperty] private IReadOnlyList<HistoryEntry> _history = [];
    private void ShowHistory() => History = Host.History.Read(HistoryKind.Cleanup);
}
