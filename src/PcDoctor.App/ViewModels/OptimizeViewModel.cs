namespace PcDoctor.App.ViewModels;

public sealed partial class SuggestionRow(Optimization item) : ObservableObject { public Optimization Item { get; } = item; [ObservableProperty] private bool _isSelected = item.Recommended; }
public sealed record StartupRow(StartupItem Item, string? Hint);

public sealed partial class OptimizeViewModel : PageViewModel
{
    public OptimizeViewModel(Host host, IShell shell) : base(host, shell, "optimize", "Performans", "Kanıta dayalı, geri alınabilir iyileştirmeler", "Rocket")
        => Tabs = ["Öneriler", "Başlangıç", "Kaynak kullanımı", "Güç ve Windows", "Değişiklikler"];

    // Çalışma biçimi
    public int Mode
    {
        get => (int)Host.Settings.Current.OptimizationMode;
        set { if (value < 0) return; Host.Settings.Current.OptimizationMode = (OptimizationMode)value; Host.Settings.Save(); OnPropertyChanged(); OnPropertyChanged(nameof(ModeText)); OnPropertyChanged(nameof(IsManual)); OnPropertyChanged(nameof(IsControlled)); OnPropertyChanged(nameof(IsAutomatic)); }
    }
    public string[] Modes { get; } = ["El ile", "Denetimli", "Otomatik bakım"];
    public bool IsManual => Mode == 0;
    public bool IsControlled => Mode == 1;
    public bool IsAutomatic => Mode == 2;
    public string ModeText => Mode switch
    {
        0 => "Her iyileştirmeyi tek tek inceler, tek tek uygularsın.",
        1 => "Düşük riskli öneriler birlikte seçilir; listeyi bir kez onaylarsın, hepsi değişiklik günlüğüne yazılır.",
        _ => "Zamanlanmış bakım yalnızca denetler ve onayladığın güvenli geçici dosyaları temizler. Windows ayarlarını senden habersiz değiştirmez.",
    };

    [ObservableProperty] private IReadOnlyList<SuggestionRow> _suggestions = [];
    [ObservableProperty] private string _suggestionText = "";
    [ObservableProperty] private IReadOnlyList<StartupRow> _startup = [];
    [ObservableProperty] private string _startupText = "";
    [ObservableProperty] private IReadOnlyList<ProcessUsage> _processes = [];
    [ObservableProperty] private string _processText = "";
    [ObservableProperty] private IReadOnlyList<PowerPlan> _plans = [];
    [ObservableProperty] private IReadOnlyList<SettingStatus> _settings = [];
    [ObservableProperty] private IReadOnlyList<ChangeRecord> _changes = [];
    private bool _loaded;

    public override async Task EnterAsync()
    {
        OnPropertyChanged(nameof(Mode));
        Changes = Host.Journal.Items;
        if (!_loaded) { _loaded = true; await Refresh(); }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Tab) && Tab == 2 && Processes.Count == 0 && !IsBusy) _ = LoadProcesses();
    }

    [RelayCommand] private Task Refresh() => RunAsync("Sistem inceleniyor…", _ => LoadAsync());

    private async Task LoadAsync()
    {
        var list = await Host.Performance.AnalyzeAsync();
        Suggestions = list.OrderByDescending(o => o.Recommended).Select(o => new SuggestionRow(o)).ToList();
        SuggestionText = list.Count(o => o.Recommended) is var n and > 0 ? $"{n} öneri var. Hepsi geri alınabilir." : "Önerilecek bir değişiklik yok; ayarların iyi görünüyor.";
        var items = await Host.Startup.ListAsync();
        Startup = items.Select(i => new StartupRow(i, i.Missing ? "Program diskte yok" : PerformanceService.OptionalReason(i) is not null ? "İsteğe bağlı" : null)).ToList();
        StartupText = $"{items.Count(i => i.Enabled)} açık, {items.Count(i => !i.Enabled)} kapalı. Kapatmak programı silmez; Görev Yöneticisi'nden de geri açabilirsin.";
        Plans = await Task.Run(PowerPlans.List);
        Settings = PerformanceService.WindowsSettings();
        Changes = Host.Journal.Items;
    }

    [RelayCommand]
    private async Task Apply(SuggestionRow? row)
    {
        if (row is null) return;
        var o = row.Item;
        if (!await Shell.ConfirmAsync(new(o.Title + "?", o.Explanation, o.Impact, o.Risk, "Uygula", Undo: "“Değişiklikler” sekmesinden geri alabilirsin."))) return;
        await RunAsync(o.Title, async _ => { await ApplyOne(o, toast: true); await LoadAsync(); });
    }

    [RelayCommand]
    private async Task ApplySelected()
    {
        var list = Suggestions.Where(s => s.IsSelected && s.Item.Risk <= RiskLevel.Low).Select(s => s.Item).ToList();
        if (list.Count == 0) { Shell.Toast("Uygulanacak öneri seçilmedi.", Severity.Information); return; }
        if (!await Shell.ConfirmAsync(new($"{list.Count} iyileştirme uygulansın mı?", "Seçtiğin düşük riskli değişiklikler sırayla uygulanır.", "Her birinin etkisi önerinin altında yazıyor.", RiskLevel.Low, "Uygula",
                list.Select(o => o.Title).ToList(), "Her değişiklik ayrı ayrı geri alınabilir."))) return;
        await RunAsync("İyileştirmeler uygulanıyor…", async ct =>
        {
            var ok = 0;
            for (var i = 0; i < list.Count; i++) { ct.ThrowIfCancellationRequested(); Progress = 100.0 * i / list.Count; BusyText = list[i].Title; if (await ApplyOne(list[i], toast: false)) ok++; }
            Shell.Toast($"{ok}/{list.Count} iyileştirme uygulandı.", ok == list.Count ? Severity.Normal : Severity.Warning);
            await LoadAsync();
        });
    }

    private async Task<bool> ApplyOne(Optimization o, bool toast)
    {
        var r = await Host.Performance.ApplyAsync(o);
        Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Optimization, o.Title, r.Message, 0, r.Success));
        if (toast) Report(r);
        return r.Success;
    }

    [RelayCommand]
    private async Task ToggleStartup(StartupRow? row)
    {
        if (row is null) return;
        var i = row.Item;
        if (i.Enabled && !await Shell.ConfirmAsync(new($"“{i.Name}” Windows ile açılmasın mı?", $"Yayıncı: {i.Publisher}. Komut: {i.Command}", "Açılış hafifler. Program silinmez, istediğinde kendin açarsın. Güvenlik ya da dokunmatik yüzey yazılımıysa açık bırak.",
                RiskLevel.Low, "Kapat", Undo: "Buradan ya da Görev Yöneticisi'nden yeniden açabilirsin."))) return;
        await RunAsync("Başlangıç ayarı değiştiriliyor…", async _ => { Report(await Host.Startup.SetEnabledAsync(i.Source, i.Name, !i.Enabled)); await LoadAsync(); });
    }

    [RelayCommand]
    private Task LoadProcesses() => RunAsync("Uygulamalar bir saniye ölçülüyor…", async ct =>
    {
        Processes = await PerformanceService.TopProcessesAsync(ct: ct);
        ProcessText = $"{Tr.DateTime(DateTime.Now)} ölçümü. Aynı adlı süreçler birleştirildi. Belleğin dolu olması tek başına sorun değildir: Windows boş belleği önbellek olarak kullanır, bu yüzden “RAM boşaltma” sunulmaz.";
    });

    [RelayCommand]
    private async Task SetPlan(PowerPlan? plan)
    {
        if (plan is null || plan.Active) return;
        if (!await Shell.ConfirmAsync(new($"Güç planı “{plan.Name}” olsun mu?", "Windows'un güç planı değiştirilir.", plan.Id == PowerPlans.High ? "İşlemci hızını yüksek tutar: daha çok ısı, fan sesi ve pil tüketimi. Oyunlarda etkisi genellikle azdır." : plan.Id == PowerPlans.Saver ? "Pil ömrü uzar, işlemci yavaşlar." : "Gerektiğinde hızlanır, boşta enerji tasarrufu yapar. Çoğu kullanım için en doğrusudur.", RiskLevel.Low, "Değiştir", Undo: "“Değişiklikler” sekmesinden geri alabilirsin."))) return;
        Report(Host.Performance.SetPowerPlan(plan.Id));
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Revert(ChangeRecord? c)
    {
        if (c is null || c.Reverted) return;
        await RunAsync("Geri alınıyor…", async _ => { Report(await Host.Performance.RevertAsync(c)); await LoadAsync(); });
    }

    [RelayCommand]
    private async Task RestorePoint()
    {
        if (!await Shell.ConfirmAsync(new("Sistem geri yükleme noktası oluştur", "Windows'un kendi Sistem Geri Yükleme özelliği kullanılır. Yönetici izni istenecek.", "Bir sorun olursa Windows ayarlarını bu ana döndürebilirsin. Birkaç yüz MB yer kaplayabilir.", RiskLevel.None, "Oluştur"))) return;
        await RunAsync("Geri yükleme noktası oluşturuluyor…", async ct => Report(await Host.Elevation.RunAsync(AdminTask.RestorePoint, ct: ct)));
    }
    [RelayCommand] private void GoSchedule() => Shell.Navigate("settings", "Zamanlanmış bakım");
}
