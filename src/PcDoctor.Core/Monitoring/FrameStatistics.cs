namespace PcDoctor.Core.Monitoring;

public sealed record FrameSummary(double AverageFps, double OnePercentLowFps, double AverageFrameMs, double P99FrameMs, int Frames, TimeSpan Duration);

/// <summary>Kare zaman damgalarından (ms) FPS istatistiği hesaplar.</summary>
public static class FrameStatistics
{
    public static FrameSummary? Summarize(IReadOnlyList<double> timestampsMs)
    {
        if (timestampsMs.Count < 3) return null;
        var times = new List<double>(timestampsMs.Count - 1);
        for (var i = 1; i < timestampsMs.Count; i++)
        {
            var d = timestampsMs[i] - timestampsMs[i - 1];
            if (d > 0) times.Add(d);
        }
        if (times.Count < 2) return null;
        var total = times.Sum();
        times.Sort();
        var p99 = times[Math.Min(times.Count - 1, (int)Math.Ceiling(times.Count * 0.99) - 1)];
        // %1 düşük: en yavaş %1'lik karelerin ortalama FPS karşılığı (toplam süre / kare sayısı üzerinden).
        var slowest = times.Skip(times.Count - Math.Max(1, times.Count / 100)).ToList();
        return new FrameSummary(1000.0 * times.Count / total, 1000.0 / slowest.Average(), total / times.Count, p99, times.Count + 1, TimeSpan.FromMilliseconds(total));
    }
}
