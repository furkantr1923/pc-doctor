namespace PcDoctor.App.ViewModels;

public sealed partial class NetworkViewModel : PageViewModel
{
    public NetworkViewModel(Host host, IShell shell) : base(host, shell, "network", "Ağ Araçları", "Yerel ağ ve internet testleri", "Network") { }

    [ObservableProperty] private IReadOnlyList<AdapterInfo> _adapters = [];
    [ObservableProperty] private IReadOnlyList<Finding> _results = [];
    [ObservableProperty] private string _hostName = "google.com";
    [ObservableProperty] private string _pingText = "";
    [ObservableProperty] private string _pingLog = "";
    [ObservableProperty] private string _dnsText = "";
    [ObservableProperty] private string _publicIp = "Sorulmadı";
    [ObservableProperty] private string _download = "—";
    [ObservableProperty] private string _upload = "—";
    [ObservableProperty] private string _latency = "—";
    [ObservableProperty] private string _speedText = "Test yaklaşık 15 saniye sürer.";

    public override async Task EnterAsync() => Adapters = await Task.Run(SystemInfoService.ReadAdapters);

    [RelayCommand] private Task Diagnose() => RunAsync("Bağlantı adım adım denetleniyor…", async ct => { Results = await Host.Network.DiagnoseAsync(ct); Adapters = await Task.Run(SystemInfoService.ReadAdapters); });

    [RelayCommand]
    private async Task Ping()
    {
        if (!Validation.TryHost(HostName, out var h)) { Shell.Toast("Geçerli bir adres yaz (ör. google.com ya da 8.8.8.8).", Severity.Warning); return; }
        PingLog = ""; PingText = "";
        await RunAsync($"{h} için ping gönderiliyor…", async ct =>
        {
            var r = await NetworkService.PingAsync(h, 6, new Progress<string>(l => PingLog += l + Environment.NewLine), ct);
            PingText = r.Received == 0 ? $"Yanıt alınamadı.{(r.Error is null ? " Bazı sunucular ping'e bilerek yanıt vermez." : " " + r.Error)}"
                : $"Ortalama {Tr.Number(r.Average!.Value, 1)} ms (en az {r.Min}, en çok {r.Max}) · kayıp {Tr.Percent(r.LossPercent)}{(r.Jitter is { } j ? $" · oynama {Tr.Number(j, 1)} ms" : "")}";
        });
    }

    [RelayCommand]
    private async Task Resolve()
    {
        if (!Validation.TryHost(HostName, out var h)) { Shell.Toast("Geçerli bir adres yaz.", Severity.Warning); return; }
        await RunAsync($"{h} çözümleniyor…", async ct =>
        {
            var r = await NetworkService.ResolveAsync(h, ct);
            DnsText = r.Error is { } e ? $"{e} ({r.Ms} ms)" : $"{r.Ms} ms · {string.Join(", ", r.Addresses.Take(4).Select(a => a.ToString()))}";
        });
    }

    [RelayCommand]
    private async Task AskPublicIp()
    {
        if (!Host.Settings.Current.PublicIpConsent)
        {
            if (!await Shell.ConfirmAsync(new("Genel IP adresi sorulsun mu?", $"Genel IP adresini yalnızca dışarıdaki bir hizmet görebilir. İstek {NetworkService.PublicIpHost} adresine gider; bu hizmet IP adresini görür.", "Başka bir bilgi gönderilmez. Onayını Ayarlar'dan geri alabilirsin.", RiskLevel.None, "Sor"))) return;
            Host.Settings.Current.PublicIpConsent = true;
            Host.Settings.Save();
        }
        await RunAsync("Dış hizmete soruluyor…", async ct => { var (ip, error) = await Host.Network.PublicIpAsync(ct); PublicIp = ip ?? error ?? "—"; });
    }

    [RelayCommand]
    private async Task SpeedTest()
    {
        if (!Host.Settings.Current.SpeedTestConsent)
        {
            if (!await Shell.ConfirmAsync(new("İnternet hız testi", $"Test verisi {NetworkService.SpeedHost} (Cloudflare) ile alınıp gönderilir; hizmet IP adresini görür. Gönderilen veri boş baytlardır, dosyaların gönderilmez.", "Hızına göre 20–500 MB veri harcayabilir. Kotalı bağlantıda (mobil internet) kullanma.", RiskLevel.None, "Testi başlat"))) return;
            Host.Settings.Current.SpeedTestConsent = true;
            Host.Settings.Save();
        }
        (Download, Upload, Latency) = ("…", "…", "…");
        await RunAsync("Hız ölçülüyor…", async ct =>
        {
            var r = await Host.Network.SpeedTestAsync(new Progress<(string Stage, double Mbps, double Fraction)>(p =>
            {
                BusyText = $"{p.Stage} hızı ölçülüyor…";
                Progress = (p.Stage == "İndirme" ? 0 : 50) + p.Fraction * 50;
                if (p.Stage == "İndirme") Download = Tr.Number(p.Mbps, 1); else Upload = Tr.Number(p.Mbps, 1);
            }), ct);
            await Task.Delay(50, CancellationToken.None); // sıradaki ilerleme bildirimi sonucu ezmesin
            Download = r.DownloadMbps is { } d ? Tr.Number(d, 1) : "—";
            Upload = r.UploadMbps is { } u ? Tr.Number(u, 1) : "—";
            Latency = r.LatencyMs is { } l ? Tr.Number(l) + " ms" : "—";
            SpeedText = r.Error ?? $"{Tr.DateTime(DateTime.Now)} · {Tr.Bytes(r.BytesUsed)} veri kullanıldı. Wi-Fi kalitesi ve açık indirmeler sonucu düşürebilir.";
        });
    }
}
