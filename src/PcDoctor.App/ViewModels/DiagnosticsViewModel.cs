using System.Text;

namespace PcDoctor.App.ViewModels;

public sealed partial class DiagnosticsViewModel : PageViewModel
{
    private IReadOnlyList<Finding> _all = [];

    public DiagnosticsViewModel(Host host, IShell shell) : base(host, shell, "diagnostics", "Sistem Tanılama", "14 denetim, açıklamalı sonuçlar ve onarım araçları", "Diagnostics")
        => Tabs = ["Bulgular", "Onarım araçları", "Hata kayıtları", "Hizmetler"];

    [ObservableProperty] private IReadOnlyList<Finding> _findings = [];
    [ObservableProperty] private string _header = "Henüz tarama yapılmadı";
    [ObservableProperty] private string _counts = "Taramayı başlattığında bulgular burada listelenir.";
    [ObservableProperty] private int _filter;
    [ObservableProperty] private string _console = "";
    [ObservableProperty] private string _toolResult = "";
    [ObservableProperty] private Severity _toolSeverity;
    [ObservableProperty] private IReadOnlyList<EventGroup> _events = [];
    [ObservableProperty] private string _eventNote = "";
    [ObservableProperty] private IReadOnlyList<ServiceEntry> _services = [];
    [ObservableProperty] private string _serviceNote = "";
    [ObservableProperty] private bool _onlyThirdParty = true;
    private IReadOnlyList<ServiceEntry> _allServices = [];

    public string[] Filters { get; } = ["Tümü", "Kritik", "Uyarı", "Bilgi", "Normal"];

    partial void OnFilterChanged(int value) => ApplyFilter();
    partial void OnOnlyThirdPartyChanged(bool value) => FilterServices();

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != nameof(Tab)) return;
        if (Tab == 2 && Events.Count == 0) _ = LoadEvents();
        if (Tab == 3 && _allServices.Count == 0) _ = LoadServices();
    }

    public override Task EnterAsync()
    {
        if (_all.Count == 0 && Host.Diagnostics.Last is { } r) Show(r, "Son tam tarama");
        return Task.CompletedTask;
    }

    public void Show(DiagnosticResult r, string name)
    {
        _all = r.Findings;
        Header = $"{name} · {Tr.DateTime(r.Time)}";
        int C(Severity s) => r.Findings.Count(f => f.Severity == s);
        Counts = $"{C(Severity.Critical)} kritik, {C(Severity.Warning)} uyarı, {C(Severity.Information)} bilgi, {C(Severity.Normal)} normal";
        Filter = 0;
        ApplyFilter();
    }

    private void ApplyFilter() => Findings = Filter == 0 ? _all : _all.Where(f => f.Severity == (Severity)(4 - Filter)).ToList();

    [RelayCommand]
    private Task Scan() => RunAsync("Tarama başlıyor…", async ct =>
        Show(await Host.Diagnostics.RunAsync(DiagnosticScope.Full, new Progress<DiagnosticProgress>(p => { Progress = 100.0 * p.Done / p.Total; BusyText = p.Current; }), ct), "Tam tarama"));

    [RelayCommand]
    private async Task Tool(string name)
    {
        var (task, request) = name switch
        {
            "sfc" => (AdminTask.SfcVerify, Ask("Sistem dosyalarını denetle (SFC)", "Windows'un kendi SFC aracı korunan sistem dosyalarını denetler.", "Hiçbir dosya değiştirilmez. 5–20 dakika sürebilir.", RiskLevel.None)),
            "sfc-fix" => (AdminTask.SfcRepair, Ask("Sistem dosyalarını onar (SFC)", "Bozuk bulunan korunan Windows dosyaları sağlam kopyalarıyla değiştirilir.", "Kişisel dosyalar etkilenmez. 5–30 dakika sürebilir, yeniden başlatma gerekebilir.", RiskLevel.Low)),
            "dism" => (AdminTask.DismScan, Ask("Bileşen deposunu denetle (DISM)", "SFC'nin onarımda kullandığı Windows bileşen deposunun sağlam olup olmadığına bakar.", "Hiçbir şey değiştirilmez. 5–15 dakika sürebilir.", RiskLevel.None)),
            _ => (AdminTask.DismRepair, Ask("Bileşen deposunu onar (DISM)", "Bozuk bileşenler Windows Update üzerinden yeniden indirilir.", "Kişisel dosyalar etkilenmez. İnternet kullanır, 10–40 dakika sürebilir.", RiskLevel.Low)),
        };
        if (!await Shell.ConfirmAsync(request)) return;
        Console = "";
        ToolResult = "";
        await RunAsync(request.Title + " çalışıyor…", async ct =>
        {
            var sb = new StringBuilder();
            var r = await Host.Elevation.RunAsync(task, null, new Progress<string>(t => { sb.Append(t.Replace("\0", "")); Console = sb.Length > 20000 ? sb.ToString()[^20000..] : sb.ToString(); }), ct);
            if (r.Output.Length > 0) Console = r.Output.Replace("\0", "");
            (ToolResult, ToolSeverity) = (r.Message, r.Severity);
            Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Diagnostic, request.Title, r.Message, 0, r.Success));
        });

        static ConfirmRequest Ask(string t, string e, string i, RiskLevel r) => new(t, e, i + " Windows yönetici izni isteyecek.", r, "Başlat");
    }

    [RelayCommand]
    private Task LoadEvents() => RunAsync("Sistem günlüğü okunuyor…", async _ =>
    {
        var (items, error) = await EventLogService.SystemErrorsAsync();
        Events = items;
        EventNote = error is not null ? "Sistem günlüğü okunamadı: " + error : items.Count == 0 ? "Son 7 günde hata kaydı yok." : "Son 7 gün, kaynağa göre gruplanmış. Az sayıda hata kaydı her Windows'ta görülür.";
    });

    [RelayCommand]
    private Task LoadServices() => RunAsync("Hizmetler okunuyor…", async _ =>
    {
        var (items, error) = await PerformanceService.ServicesAsync();
        _allServices = items;
        ServiceNote = error is not null ? "Hizmetler okunamadı: " + error : "PC Doctor hizmet kapatmaz: yanlış hizmeti kapatmak Windows'u bozabilir. Değişiklik yapmak istersen Windows'un kendi Hizmetler penceresini aç.";
        FilterServices();
    });

    private void FilterServices() => Services = OnlyThirdParty ? _allServices.Where(s => !s.IsMicrosoft || s.StoppedUnexpectedly).ToList() : _allServices;
}
