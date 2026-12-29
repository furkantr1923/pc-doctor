using PcDoctor.Core.Security;

namespace PcDoctor.App.ViewModels;

public sealed partial class SecurityViewModel : PageViewModel
{
    public SecurityViewModel(Host host, IShell shell) : base(host, shell, "security", "Güvenlik Merkezi", "Microsoft Defender ve Windows korumalarının durumu", "ShieldCheck")
        => Tabs = ["Durum", "Tarama", "Dosya inceleme", "Karantina"];

    [ObservableProperty] private IReadOnlyList<SecurityCheck> _checks = [];
    [ObservableProperty] private string _headline = "Denetleniyor…";
    [ObservableProperty] private Severity _headlineSeverity = Severity.Information;
    [ObservableProperty] private string _scanResult = "";
    [ObservableProperty] private Severity _scanSeverity = Severity.Information;
    [ObservableProperty] private IReadOnlyList<ThreatEntry> _threats = [];
    [ObservableProperty] private string _threatText = "";
    [ObservableProperty] private FileInspection? _inspection;
    [ObservableProperty] private IReadOnlyList<KeyValue> _fileFacts = [];
    [ObservableProperty] private string _verdict = "";
    [ObservableProperty] private Severity _verdictSeverity;
    [ObservableProperty] private IReadOnlyList<QuarantineItem> _quarantine = [];

    public override async Task EnterAsync()
    {
        Quarantine = Host.Quarantine.List();
        if (Checks.Count == 0) await Refresh();
    }

    [RelayCommand]
    private Task Refresh() => RunAsync("Güvenlik durumu okunuyor…", async _ =>
    {
        var o = await Host.Security.GetOverviewAsync();
        Checks = o.Checks.OrderByDescending(c => c.Severity).ToList();
        var bad = o.Checks.Count(c => c.Severity >= Severity.Warning);
        (Headline, HeadlineSeverity) = bad > 0 ? ($"{bad} konu ilgini bekliyor", o.Worst)
            : o.Defender.Available || o.OtherAntivirus.Count > 0 ? ("Koruman etkin", Severity.Normal) : ("Defender durumu okunamadı", Severity.Information);
        var (threats, error) = await SecurityService.ThreatHistoryAsync();
        Threats = threats;
        ThreatText = error is not null ? "Tehdit geçmişi okunamadı: " + error : threats.Count == 0 ? "Defender'ın kayıtlı tehdit geçmişi boş ya da yönetici izni gerekiyor." : $"{threats.Count} kayıt";
    });

    [RelayCommand] private Task QuickScan() => Scan(ScanKind.Quick, null, "Hızlı tarama", "Zararlıların en çok bulunduğu konumlar taranır; genellikle 2–10 dakika sürer.");
    [RelayCommand] private Task FullScan() => Scan(ScanKind.Full, null, "Tam tarama", "Bütün dosyalar taranır; saatler sürebilir ve bilgisayarı yavaşlatabilir. İstediğinde iptal edebilirsin.");
    [RelayCommand]
    private async Task CustomScan()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Taranacak klasörü seç" };
        if (d.ShowDialog() == true) await Scan(ScanKind.Custom, d.FolderName, "Klasör taraması", d.FolderName + " taranacak.");
    }

    private async Task Scan(ScanKind kind, string? path, string title, string text)
    {
        if (!await Shell.ConfirmAsync(new(title + " başlasın mı?", "Taramayı Microsoft Defender yapar. " + text, "Defender bir tehdit bulursa kendi ayarlarına göre engeller ve Windows Güvenliği'nde gösterir.", RiskLevel.None, "Taramayı başlat"))) return;
        await RunAsync(title + " sürüyor…", async ct =>
        {
            (ScanSeverity, ScanResult) = await Host.Security.ScanAsync(kind, path, ct);
            Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Security, title, ScanResult, 0, ScanSeverity <= Severity.Information));
            Shell.Toast(ScanResult, ScanSeverity);
        });
    }

    [RelayCommand]
    private async Task PickFile()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "İncelenecek dosyayı seç", CheckFileExists = true, DereferenceLinks = false };
        if (d.ShowDialog() == true) await Inspect(d.FileName);
    }

    public Task Inspect(string path) => RunAsync("Dosya inceleniyor (çalıştırılmadan)…", async ct =>
    {
        var r = await Task.Run(() => Host.Inspector.InspectAsync(path, ct), ct);
        Inspection = r;
        FileFacts =
        [
            new("Konum", r.Path), new("Boyut", Tr.Bytes(r.Size)), new("Gerçek türü", r.DetectedType), new("Değiştirilme", Tr.DateTime(r.Modified)), new("SHA-256", r.Sha256),
            new("Dijital imza", r.Signature.State switch { SignatureState.Valid => "Geçerli" + (r.Signature.Publisher is { } p ? " · " + p : ""), SignatureState.Unsigned => "Yok", SignatureState.Invalid => "Geçersiz", SignatureState.NotApplicable => "Bu tür için geçerli değil", _ => "Doğrulanamadı" }),
            .. r.Metadata,
        ];
        VerdictSeverity = r.Signs.Count == 0 ? Severity.Normal : r.Signs.Max(s => s.Severity);
        Verdict = VerdictSeverity switch { Severity.Critical => "Belirgin şüpheli özellikler var", Severity.Warning => "Dikkat edilmesi gereken özellikler var", _ => "Belirgin şüpheli özellik görülmedi" };
    });

    [RelayCommand] private Task ScanFile() => Inspection is { } i ? Scan(ScanKind.Custom, i.Path, "Dosya taraması", Path.GetFileName(i.Path) + " taranacak.") : Task.CompletedTask;

    [RelayCommand]
    private async Task QuarantineFile()
    {
        if (Inspection is not { } i) return;
        if (!await Shell.ConfirmAsync(new("Dosya karantinaya alınsın mı?", "Dosya bulunduğu yerden kaldırılır ve çalıştırılamayacak biçimde ayrı bir klasörde saklanır.", "Bu dosyayı kullanan program çalışmayabilir.", RiskLevel.Medium, "Karantinaya al", [i.Path], "Karantina sekmesinden özgün konumuna geri yükleyebilirsin.", true))) return;
        await RunAsync("Karantinaya alınıyor…", async ct =>
        {
            var r = await Host.Quarantine.AddAsync(i.Path, Verdict, ct);
            Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Security, "Karantina", r.Message, 0, r.Success));
            Report(r);
            if (r.Success) { Inspection = null; Quarantine = Host.Quarantine.List(); }
        });
    }

    [RelayCommand]
    private async Task RestoreQuarantine(QuarantineItem? item)
    {
        if (item is null || !await Shell.ConfirmAsync(new($"“{item.FileName}” geri yüklensin mi?", "Dosya özgün konumuna döner ve yeniden çalıştırılabilir olur.", "Zararlıysa bilgisayarını etkileyebilir. Yalnızca güvendiğin dosyayı geri yükle.", RiskLevel.Medium, "Geri yükle", [item.OriginalPath], Danger: true))) return;
        await RunAsync("Geri yükleniyor…", async ct => { Report(await Host.Quarantine.RestoreAsync(item.Id, ct)); Quarantine = Host.Quarantine.List(); });
    }

    [RelayCommand]
    private async Task PurgeQuarantine(QuarantineItem? item)
    {
        if (item is null || !await Shell.ConfirmAsync(new($"“{item.FileName}” kalıcı silinsin mi?", "Karantinadaki kopya silinir.", $"{Tr.Bytes(item.Size)} alan açılır.", RiskLevel.Medium, "Kalıcı sil", [item.OriginalPath], "Geri alınamaz.", true))) return;
        Report(Host.Quarantine.Purge(item.Id));
        Quarantine = Host.Quarantine.List();
    }
}
