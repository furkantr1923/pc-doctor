using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;

namespace PcDoctor.Windows.Services;

public sealed record PingSummary(string Host, int Sent, int Received, double? Average, long? Min, long? Max, double? Jitter, string? Error)
{
    public int LossPercent => Sent == 0 ? 0 : 100 * (Sent - Received) / Sent;
}
public sealed record SpeedResult(double? DownloadMbps, double? UploadMbps, double? LatencyMs, long BytesUsed, string? Error);

/// <summary>Ağ testleri. Uygulama yalnızca kullanıcı bir teste bastığında ağa çıkar.</summary>
public sealed class NetworkService : IDisposable
{
    public const string SpeedHost = "speed.cloudflare.com", PublicIpHost = "api.ipify.org";
    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, MaxConnectionsPerServer = 8, ConnectTimeout = TimeSpan.FromSeconds(8) }) { Timeout = Timeout.InfiniteTimeSpan };

    public NetworkService() => _http.DefaultRequestHeaders.UserAgent.ParseAdd("PC-Doctor/1.0");

    public static async Task<PingSummary> PingAsync(string host, int count = 6, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var times = new List<long>();
        string? error = null;
        var sent = 0;
        using var ping = new Ping();
        for (; sent < count && !ct.IsCancellationRequested; )
        {
            sent++;
            try
            {
                var r = await ping.SendPingAsync(host, TimeSpan.FromSeconds(2), cancellationToken: ct);
                if (r.Status == IPStatus.Success) { times.Add(r.RoundtripTime); progress?.Report($"{r.Address}: {r.RoundtripTime} ms"); }
                else progress?.Report(r.Status == IPStatus.TimedOut ? "Yanıt zaman aşımına uğradı" : $"Yanıt yok ({r.Status})");
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) when (ex is PingException or SocketException or PlatformNotSupportedException) { error = (ex.InnerException ?? ex).Message; progress?.Report("Hata: " + error); break; }
            if (sent < count) try { await Task.Delay(300, ct); } catch (OperationCanceledException) { break; }
        }
        double? jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : null;
        return new(host, sent, times.Count, times.Count > 0 ? times.Average() : null, times.Count > 0 ? times.Min() : null, times.Count > 0 ? times.Max() : null, jitter, error);
    }

    public static async Task<(IPAddress[] Addresses, long Ms, string? Error)> ResolveAsync(string host, CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            var a = await Dns.GetHostAddressesAsync(host, limit.Token);
            return (a, clock.ElapsedMilliseconds, a.Length == 0 ? "Adres bulunamadı" : null);
        }
        catch (SocketException ex) { return ([], clock.ElapsedMilliseconds, ex.SocketErrorCode == SocketError.HostNotFound ? "Böyle bir ad yok" : "DNS sunucusuna ulaşılamadı"); }
        catch (OperationCanceledException) { return ([], clock.ElapsedMilliseconds, ct.IsCancellationRequested ? "İptal edildi" : "DNS yanıt vermedi"); }
    }

    /// <summary>Windows'un kendi bağlantı denetim adresini kullanır (msftconnecttest.com).</summary>
    public async Task<(bool Online, string Detail)> ConnectivityAsync(CancellationToken ct = default)
    {
        if (!NetworkInterface.GetIsNetworkAvailable()) return (false, "Etkin ağ bağlantısı yok.");
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            using var r = await _http.GetAsync("http://www.msftconnecttest.com/connecttest.txt", limit.Token);
            var text = await r.Content.ReadAsStringAsync(limit.Token);
            return text.Contains("Microsoft Connect Test", StringComparison.Ordinal) ? (true, "İnternete erişim var.")
                : (false, "Ağa bağlısın ama internet yerine başka bir sayfa yanıt verdi (otel/kafe giriş sayfası olabilir).");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return (false, "Ağa bağlısın ama internete ulaşılamıyor."); }
    }

    /// <summary>Yerelden internete doğru adım adım denetler; ilk kırılan halka sorunun yerini gösterir.</summary>
    public async Task<List<Finding>> DiagnoseAsync(CancellationToken ct = default)
    {
        var list = new List<Finding>();
        void Add(string id, Severity s, string title, string detail, string? rec = null) => list.Add(new Finding(id, HealthCategory.Network, title, detail, s, rec));
        var active = Hardware.SystemInfoService.ReadAdapters().FirstOrDefault(a => a.Up && a.Gateway != "—") ?? Hardware.SystemInfoService.ReadAdapters().FirstOrDefault(a => a.Up);
        if (active is null) { Add("net-adapter", Severity.Critical, "Bağlı ağ bağdaştırıcısı yok", "Kablo takılı değil ya da Wi-Fi bağlı değil.", "Wi-Fi'ı aç ya da kabloyu denetle."); return list; }
        Add("net-adapter", Severity.Normal, "Ağ bağdaştırıcısı", $"{active.Name} · {active.Type} · {active.Speed}");
        if (active.Addresses.Split(", ").Any(a => a.StartsWith("169.254.", StringComparison.Ordinal)))
            Add("net-dhcp", Severity.Critical, "Modemden IP alınamadı", "Bilgisayar kendine geçici adres (169.254.x.x) vermiş.", "Modemi yeniden başlat.");

        if (active.Gateway.Split(", ")[0] is var gw && IPAddress.TryParse(gw, out _))
        {
            var p = await PingAsync(gw, 3, ct: ct);
            Add("net-gateway", p.Received > 0 ? Severity.Normal : Severity.Information, "Modem / yönlendirici", p.Received > 0 ? $"{gw} yanıt veriyor, ortalama {Tr.Number(p.Average ?? 0, 1)} ms (yerel ağ)." : $"{gw} ping'e yanıt vermiyor. Bazı modemler ping'i kapalı tutar.");
        }
        var dns = await ResolveAsync("www.microsoft.com", ct);
        Add("net-dns", dns.Error is null ? Severity.Normal : Severity.Critical, "Ad çözümleme (DNS)", dns.Error is null ? $"{dns.Ms} ms içinde yanıtlandı." : dns.Error, dns.Error is null ? null : "DNS sunucusunu denetle ya da modemi yeniden başlat.");
        var (online, text) = await ConnectivityAsync(ct);
        Add("net-internet", online ? Severity.Normal : Severity.Critical, "İnternet erişimi", text, online ? null : "Modemdeki internet ışığını ve faturayı denetle; sorun sürerse servis sağlayıcını ara.");
        return list;
    }

    /// <summary>Genel IP yalnızca kullanıcı onay verdiyse dış hizmete sorulur.</summary>
    public async Task<(string? Ip, string? Error)> PublicIpAsync(CancellationToken ct = default)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            var text = (await _http.GetStringAsync($"https://{PublicIpHost}", limit.Token)).Trim();
            return IPAddress.TryParse(text, out _) ? (text, null) : (null, "Hizmet beklenmeyen bir yanıt verdi.");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return (null, "Dış hizmete ulaşılamadı."); }
    }

    public async Task<SpeedResult> SpeedTestAsync(IProgress<(string Stage, double Mbps, double Fraction)>? progress = null, CancellationToken ct = default)
    {
        long used = 0;
        try
        {
            var latencies = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                var clock = Stopwatch.StartNew();
                using var r = await _http.GetAsync($"https://{SpeedHost}/__down?bytes=0", ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
                if (i > 0) latencies.Add(clock.Elapsed.TotalMilliseconds); // ilki bağlantı kurulumunu içerir
            }
            var latency = latencies.Order().ElementAt(latencies.Count / 2);
            var down = await MeasureAsync("İndirme", async (add, token) =>
            {
                using var r = await _http.GetAsync($"https://{SpeedHost}/__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, token);
                r.EnsureSuccessStatusCode();
                await using var s = await r.Content.ReadAsStreamAsync(token);
                var buffer = new byte[64 * 1024];
                int n;
                while ((n = await s.ReadAsync(buffer, token)) > 0) add(n);
            });
            var up = await MeasureAsync("Yükleme", async (add, token) =>
            {
                using var content = new ByteArrayContent(new byte[2_000_000]);
                using var r = await _http.PostAsync($"https://{SpeedHost}/__up", content, token);
                r.EnsureSuccessStatusCode();
                add(2_000_000);
            });
            return new(down, up, latency, used, down is null ? "Ölçüm için yeterli veri alınamadı." : null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new(null, null, null, used, "Test iptal edildi."); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException or IOException) { return new(null, null, null, used, "Hız testi sunucusuna ulaşılamadı."); }

        async Task<double?> MeasureAsync(string stage, Func<Action<long>, CancellationToken, Task> work)
        {
            const double seconds = 7, warmup = 1.5;
            const long cap = 250_000_000;
            long total = 0, atWarmup = 0;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(seconds));
            var clock = Stopwatch.StartNew();
            var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested && Interlocked.Read(ref total) < cap)
                    try { await work(n => Interlocked.Add(ref total, n), stop.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return; }
            }, CancellationToken.None)).ToArray();
            var all = Task.WhenAll(workers);
            double warmAt = 0;
            while (!all.IsCompleted)
            {
                await Task.WhenAny(all, Task.Delay(200, CancellationToken.None));
                var t = clock.Elapsed.TotalSeconds;
                var bytes = Interlocked.Read(ref total);
                if (warmAt == 0 && t >= warmup) (warmAt, atWarmup) = (t, bytes); // TCP hızlanma süresi ölçüme katılmaz
                var rate = warmAt > 0 && t - warmAt > 0.3 ? (bytes - atWarmup) * 8 / (t - warmAt) / 1e6 : bytes * 8 / Math.Max(t, 0.2) / 1e6;
                progress?.Report((stage, rate, Math.Min(1, t / seconds)));
            }
            used += total;
            ct.ThrowIfCancellationRequested();
            await all;
            var span = clock.Elapsed.TotalSeconds;
            return total == 0 ? null : warmAt > 0 && span - warmAt > 0.5 && total > atWarmup ? (total - atWarmup) * 8 / (span - warmAt) / 1e6 : total * 8 / span / 1e6;
        }
    }

    public void Dispose() => _http.Dispose();
}
