using PcDoctor.Core.Common;
using PcDoctor.Core.Monitoring;
using PcDoctor.Core.Settings;
using PcDoctor.Windows.Hardware;

namespace PcDoctor.Windows.Services;

/// <summary>Tek bir arka plan döngüsü bütün ekranları besler; her ekran kendi ölçümünü yapmaz.</summary>
public sealed class MonitorService(SettingsStore settings, Func<IMetricsSampler> createSampler, IAppLog log) : IDisposable
{
    private readonly AlertEvaluator _alerts = new();
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public MetricHistory History { get; } = new(1800);
    public MetricSample? Latest { get; private set; }
    public bool Running => _stop is not null;

    /// <summary>Arka plan iş parçacığında tetiklenir.</summary>
    public event Action<MetricSample>? Sampled;
    public event Action<Alert>? Alerted;
    public event Action? StateChanged;

    public void Start()
    {
        if (_stop is not null) return;
        var cts = _stop = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(cts.Token));
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        var cts = _stop;
        if (cts is null) return;
        _stop = null;
        cts.Cancel();
        try { _loop?.Wait(3000); } catch (AggregateException) { }
        cts.Dispose();
        StateChanged?.Invoke();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        IMetricsSampler sampler;
        try { sampler = createSampler(); }
        catch (Exception ex) { log.Error("İzleme başlatılamadı", ex); return; }
        using (sampler)
        {
            try { await Task.Delay(500, ct); } catch (OperationCanceledException) { return; }
            var failures = 0;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var s = sampler.Sample();
                    Latest = s;
                    History.Add(s);
                    Sampled?.Invoke(s);
                    foreach (var a in _alerts.Evaluate(s, settings.Current)) Alerted?.Invoke(a);
                    failures = 0;
                }
                catch (Exception ex)
                {
                    log.Error("Ölçüm alınamadı", ex);
                    if (++failures >= 5) { log.Error("Art arda 5 hata: izleme durduruldu"); return; }
                }
                try { await Task.Delay(TimeSpan.FromSeconds(settings.Current.RefreshSeconds), ct); } catch (OperationCanceledException) { return; }
            }
        }
    }

    public void Dispose() => Stop();
}
