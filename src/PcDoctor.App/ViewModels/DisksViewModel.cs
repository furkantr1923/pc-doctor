using System.Text.Json;

namespace PcDoctor.App.ViewModels;

public sealed record DiskCard(PhysicalDisk Disk, string Size, IReadOnlyList<KeyValue> Smart, bool HasSmart, bool CanDetail);
public sealed record VolumeRow(VolumeInfo Volume, string Title, string Text, double Percent, Severity Severity);

public sealed partial class DisksViewModel : PageViewModel
{
    public DisksViewModel(Host host, IShell shell) : base(host, shell, "disk", "Diskler", "SMART değerleri, doluluk ve bakım", "HardDrive") { }

    private Dictionary<int, SmartInfo>? _elevated;
    [ObservableProperty] private IReadOnlyList<DiskCard> _disks = [];
    [ObservableProperty] private IReadOnlyList<VolumeRow> _volumes = [];
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private IReadOnlyList<Finding> _advice = [];

    public override Task EnterAsync() => Load();

    [RelayCommand]
    private Task Load() => RunAsync("Diskler okunuyor…", async _ =>
    {
        var disks = await Host.Disks.GetDisksAsync(_elevated);
        Disks = disks.Select(d => new DiskCard(d, d.Size is { } s ? Tr.Bytes(s) : "Kapasite bilinmiyor", SmartRows(d.Smart), d.Smart is not null, d.Smart is null)).ToList();
        Note = disks.Count == 0 ? "Fiziksel disk bilgisi alınamadı. Sanal makinelerde ve bazı RAID denetleyicilerinde bu normaldir." : "";
        Volumes = DiskHealthService.Volumes().Select(v => new VolumeRow(v, $"{v.Letter} {v.Label}", $"{Tr.Bytes(v.Free)} boş / {Tr.Bytes(v.Total)} · {v.Format}", v.UsedPercent, v.UsedPercent > 95 ? Severity.Critical : v.UsedPercent > 88 ? Severity.Warning : Severity.Normal)).ToList();
        Advice = BuildAdvice(disks);
    });

    internal static List<KeyValue> SmartRows(SmartInfo? s)
    {
        const string na = Reading.UnsupportedText;
        if (s is null) return [];
        return
        [
            new("Sıcaklık", s.TemperatureC is { } t ? $"{Tr.Number(t)} °C" : na),
            new("Kalan ömür", s.RemainingLife is { } l ? $"{Tr.Percent(l)} (bildirilen aşınma {Tr.Percent(s.PercentUsed!.Value)})" : na),
            new("Yedek alan", s.AvailableSpare is { } a ? Tr.Percent(a) : na),
            new("Çalışma süresi", s.PowerOnHours is { } h ? $"{Tr.Number(h)} saat" : na),
            new("Açılma sayısı", s.PowerCycles is { } c ? Tr.Number(c) : na),
            new("Ani kapanma", s.UnsafeShutdowns is { } u ? Tr.Number(u) : na),
            new("Ortam hatası", s.MediaErrors is { } m ? Tr.Number(m) : na),
            new("Toplam yazılan", s.BytesWritten is { } w ? Tr.Bytes(w) : na),
            new("Kritik uyarı", s.CriticalWarning switch { true => "Var", false => "Yok", _ => na }),
            new("Kaynak", s.Source),
        ];
    }

    private static List<Finding> BuildAdvice(List<PhysicalDisk> disks)
    {
        Finding F(string t, string d, Severity s = Severity.Information) => new(t, HealthCategory.Storage, t, d, s);
        var list = new List<Finding>();
        foreach (var d in disks.Where(d => d.Health >= Severity.Warning)) list.Add(F($"{d.Model}: {d.HealthText}", "Önemli dosyalarını hemen başka bir yere yedekle.", d.Health));
        foreach (var d in disks.Where(d => d.Smart?.MediaErrors > 0)) list.Add(F($"{d.Model}: {d.Smart!.MediaErrors} ortam hatası", "Sayı artıyorsa disk yıpranıyor olabilir; yedek al ve izle.", Severity.Warning));
        if (disks.Any(d => d.Kind == "SSD")) list.Add(F("SSD'yi birleştirme (defrag) ile yorma", "Windows SSD'lere kendiliğinden TRIM uygular. “İyileştir” düğmesi de SSD'de yalnızca TRIM çalıştırır."));
        list.Add(F("%10–15 boş alan bırak", "Dolu SSD yavaşlar, Windows güncellemeleri başarısız olabilir."));
        return list;
    }

    [RelayCommand]
    private async Task ReadDetails()
    {
        if (!await Shell.ConfirmAsync(new("Ayrıntılı disk bilgisi oku", "SATA disklerin sıcaklık ve aşınma bilgisi yalnızca yönetici izniyle okunabilir.", "Yalnızca okuma yapılır, diske yazılmaz.", RiskLevel.None, "Oku"))) return;
        await RunAsync("Ayrıntılı bilgi okunuyor…", async ct =>
        {
            var r = await Host.Elevation.RunAsync(AdminTask.Reliability, ct: ct);
            if (r.Data is not null) _elevated = JsonSerializer.Deserialize<Dictionary<int, SmartInfo>>(r.Data);
            Report(r);
        });
        await Load();
    }

    [RelayCommand]
    private async Task Optimize(VolumeRow? row)
    {
        if (row is null) return;
        if (!await Shell.ConfirmAsync(new($"{row.Volume.Letter} sürücüsü iyileştirilsin mi?", "Windows'un kendi “Sürücüleri İyileştir” aracı çalışır ve ortama uygun işlemi seçer: SSD'de TRIM, HDD'de birleştirme.", "SSD'de saniyeler, HDD'de saatler sürebilir. Dosyalar silinmez.", RiskLevel.Low, "İyileştir"))) return;
        await RunAsync($"{row.Volume.Letter} iyileştiriliyor…", async ct =>
        {
            var r = await Host.Elevation.RunAsync(AdminTask.OptimizeDrive, new Dictionary<string, string> { ["letter"] = row.Volume.Letter }, ct: ct);
            Host.History.Add(new HistoryEntry(DateTime.Now, HistoryKind.Optimization, $"{row.Volume.Letter} sürücü iyileştirme", r.Message, 0, r.Success));
            Report(r);
        });
    }

    [RelayCommand] private void FindLarge(VolumeRow? row) { if (row is null) return; ((MainViewModel)Shell).Pages.OfType<CleanupViewModel>().Single().Folder = row.Volume.Letter + "\\"; Shell.Navigate("cleanup", "Depolama analizi"); }
}
