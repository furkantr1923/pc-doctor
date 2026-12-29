using PcDoctor.Core.Common;
using PcDoctor.Core.Health;
using PcDoctor.Core.Models;
using PcDoctor.Core.Monitoring;
using PcDoctor.Core.Settings;

namespace PcDoctor.Core.Tests;

public sealed class MonitoringTests : TempDir
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    [Fact]
    public void Missing_sensor_is_unsupported_never_zero()
    {
        Assert.Equal("Desteklenmiyor", Reading.Unsupported().Format("°C"));
        Assert.Equal("Desteklenmiyor", Reading.Measured(double.NaN).Format("%"));
        Assert.Equal("%42", Reading.Measured(42.4).Format("%"));
        Assert.StartsWith("≈", Reading.Estimated(55).Format("°C"));
    }

    [Fact]
    public void History_is_bounded_and_ordered()
    {
        var h = new MetricHistory(5);
        for (var i = 0; i < 12; i++) h.Add(Sample(T0.AddSeconds(i)));
        Assert.Equal(5, h.Count);
        Assert.Equal([7, 8, 9, 10, 11], h.Snapshot().Select(s => s.Time.Second));
        Assert.Equal([10, 11], h.Snapshot(2).Select(s => s.Time.Second));
    }

    [Fact]
    public void Csv_leaves_unsupported_values_blank()
    {
        var h = new MetricHistory(5);
        h.Add(Sample(T0));
        Assert.Contains("2026-01-01 12:00:00;10,0;;40,0;1,0;;;;1000;2000", h.ToCsv());
    }

    [Fact]
    public void Temperature_alert_needs_sustained_heat_and_respects_cooldown()
    {
        var e = new AlertEvaluator(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5));
        var s = new AppSettings { CpuTempLimit = 90 };
        Reading hot = Reading.Measured(95), cool = Reading.Measured(60);
        Assert.Empty(e.Evaluate(Sample(T0, hot), s));
        Assert.Empty(e.Evaluate(Sample(T0.AddSeconds(5), cool), s));
        Assert.Empty(e.Evaluate(Sample(T0.AddSeconds(8), hot), s));
        Assert.Single(e.Evaluate(Sample(T0.AddSeconds(18), hot), s));
        Assert.Empty(e.Evaluate(Sample(T0.AddSeconds(60), hot), s));
        Assert.Single(e.Evaluate(Sample(T0.AddSeconds(320), hot), s));
    }

    [Fact]
    public void No_alert_from_estimated_or_missing_sensor_or_when_disabled()
    {
        var e = new AlertEvaluator(TimeSpan.Zero);
        Assert.Empty(e.Evaluate(Sample(T0, Reading.Estimated(120)), new AppSettings()));
        Assert.Empty(e.Evaluate(Sample(T0), new AppSettings()));
        Assert.Empty(e.Evaluate(Sample(T0, Reading.Measured(120)), new AppSettings { NotificationsEnabled = false }));
    }

    private static Finding F(HealthCategory c, Severity s) => new("x", c, "", "", s);

    [Fact]
    public void Health_score_rules()
    {
        Assert.Null(HealthCalculator.Calculate([]));
        Assert.Null(HealthCalculator.Calculate([F(HealthCategory.Memory, Severity.Information) with { Checked = false }]));
        Assert.Equal(100, HealthCalculator.Calculate([F(HealthCategory.Memory, Severity.Normal)])!.Overall);
        var critical = HealthCalculator.Calculate([F(HealthCategory.Storage, Severity.Critical), F(HealthCategory.Memory, Severity.Normal), F(HealthCategory.Security, Severity.Normal), F(HealthCategory.System, Severity.Normal)])!;
        Assert.InRange(critical.Overall, 0, 59);
        Assert.Equal(Severity.Critical, critical.Status);
        Assert.InRange(HealthCalculator.Calculate([F(HealthCategory.Network, Severity.Warning), F(HealthCategory.Memory, Severity.Normal)])!.Overall, 60, 89);
        Assert.Equal(0, HealthCalculator.Calculate(Enumerable.Repeat(F(HealthCategory.Drivers, Severity.Critical), 5))!.Overall);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1536, "1,50 KB")]
    [InlineData(17179869184, "16,0 GB")]
    public void Bytes_are_formatted_in_turkish(double v, string expected) => Assert.Equal(expected, Tr.Bytes(v));
}

public sealed class FrameTests
{
    [Fact]
    public void Steady_60_fps() 
    {
        var s = FrameStatistics.Summarize(Enumerable.Range(0, 601).Select(i => i * 1000.0 / 60).ToList())!;
        Assert.Equal(60, s.AverageFps, 1);
        Assert.Equal(60, s.OnePercentLowFps, 1);
        Assert.Equal(16.67, s.AverageFrameMs, 2);
    }

    [Fact]
    public void Stutter_lowers_one_percent_low_more_than_average()
    {
        double t = 0;
        var stamps = Enumerable.Range(0, 1000).Select(i => t += i % 100 == 0 ? 100 : 10).ToList();
        var s = FrameStatistics.Summarize(stamps)!;
        Assert.InRange(s.AverageFps, 85, 95);
        Assert.InRange(s.OnePercentLowFps, 9, 12);
    }

    [Fact] public void Too_few_frames_gives_no_number() => Assert.Null(FrameStatistics.Summarize([1, 2]));
}
