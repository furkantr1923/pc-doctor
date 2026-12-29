using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Reports;
using PcDoctor.Windows.Hardware;

namespace PcDoctor.Windows.Services;

/// <summary>Ekrandaki gerçek verilerden rapor belgesi oluşturur.</summary>
public sealed class ReportBuilder(SystemInfoService info, DiskHealthService disks, DiagnosticsService diagnostics, SecurityService security, MonitorService monitor, HistoryStore history, ChangeJournal journal, string version)
{
    public async Task<ReportDocument> BuildAsync(ReportSections sections, bool includeHostname, CancellationToken ct = default)
    {
        var list = new List<ReportSection>();
        var hw = await info.GetAsync();
        var last = diagnostics.Last;
        bool Has(ReportSections s) => (sections & s) != 0;

        if (Has(ReportSections.Health) && last?.Score is { } score)
            list.Add(new("Sistem sağlığı", [new ParagraphBlock($"Son tam tarama: {Tr.DateTime(last.Time)}. Genel puan {score.Overall}/100 — {score.Summary}."),
                new TableBlock(["Alan", "Puan", "Durum", "Uyarı sayısı"], score.Categories.Select(c => (IReadOnlyList<string>)[c.Category.Label(), c.Score.ToString(), c.Worst.Label(), c.FindingCount.ToString()]).ToList(), [3, 1, 1.5, 1.5])]));
        else if (Has(ReportSections.Health))
            list.Add(new("Sistem sağlığı", [new ParagraphBlock("Henüz tam tarama yapılmadı.")]));

        if (Has(ReportSections.Warnings))
        {
            var w = last?.Findings.Where(f => f.Severity >= Severity.Warning).ToList() ?? [];
            list.Add(new("Tespit edilen uyarılar", [w.Count > 0 ? new FindingsBlock(w) : new ParagraphBlock(last is null ? "Tarama yapılmadığı için uyarı listesi yok." : "Son taramada uyarı bulunmadı.")]));
        }

        if (Has(ReportSections.Hardware)) list.Add(HardwareSection(hw));

        if (Has(ReportSections.Storage))
        {
            var physical = await disks.GetDisksAsync();
            list.Add(new("Depolama sağlığı",
            [
                physical.Count == 0 ? new ParagraphBlock("Fiziksel disk bilgisi alınamadı.") : new TableBlock(["Sürücü", "Tür", "Durum", "Kalan ömür", "Sıcaklık"],
                    physical.Select(d => (IReadOnlyList<string>)[d.Model, $"{d.Kind} / {d.Bus}", d.HealthText, d.Smart?.RemainingLife is { } l ? Tr.Percent(l) : Reading.UnsupportedText, d.Smart?.TemperatureC is { } t ? $"{Tr.Number(t)} °C" : Reading.UnsupportedText]).ToList(), [3.2, 1.4, 2, 1.6, 1.6]),
                new TableBlock(["Bölüm", "Toplam", "Boş", "Doluluk"], DiskHealthService.Volumes().Select(v => (IReadOnlyList<string>)[$"{v.Letter} {v.Label}", Tr.Bytes(v.Total), Tr.Bytes(v.Free), Tr.Percent(v.UsedPercent)]).ToList(), [3, 1.5, 1.5, 1.2]),
            ]));
        }

        if (Has(ReportSections.Performance)) list.Add(PerformanceSection());

        if (Has(ReportSections.Security))
        {
            var o = await security.GetOverviewAsync();
            list.Add(new("Güvenlik durumu", [new TableBlock(["Denetim", "Durum", "Değerlendirme"], o.Checks.Select(c => (IReadOnlyList<string>)[c.Title, c.State, c.Severity.Label()]).ToList(), [3, 2.5, 1.5])]));
        }

        if (Has(ReportSections.Diagnostics))
            list.Add(new("Tanılama sonuçları", [last is { Findings.Count: > 0 } ? new FindingsBlock(last.Findings) : new ParagraphBlock("Henüz tarama yapılmadı.")]));

        if (Has(ReportSections.Cleanup)) list.Add(HistorySection("Temizlik geçmişi", HistoryKind.Cleanup, "Kayıtlı temizlik işlemi yok."));

        if (Has(ReportSections.Optimization))
            list.Add(new("İyileştirme geçmişi", [journal.Items.Count == 0 ? new ParagraphBlock("Yapılmış bir iyileştirme yok.")
                : new TableBlock(["Tarih", "Değişiklik", "Önce", "Sonra", "Durum"], journal.Items.Take(40).Select(c => (IReadOnlyList<string>)[Tr.DateTime(c.Time), c.Title, c.Previous, c.Next, c.Reverted ? "Geri alındı" : "Etkin"]).ToList(), [1.8, 3, 1.3, 1.3, 1.2])]));

        ct.ThrowIfCancellationRequested();
        return new ReportDocument("Bilgisayar Sağlık Raporu", includeHostname ? hw.Hostname : "Bu bilgisayar", DateTime.Now, version, last?.Score?.Overall, last?.Score?.Summary, list);
    }

    private static ReportSection HardwareSection(HardwareInfo h)
    {
        var kv = new List<KeyValue>
        {
            new("İşlemci", h.Cpu.Name), new("Çekirdek / iş parçacığı", $"{h.Cpu.Cores?.ToString() ?? Reading.UnsupportedText} / {h.Cpu.Threads}"),
            new("Bellek", h.MemoryBytes > 0 ? Tr.Bytes(h.MemoryBytes) : Reading.UnsupportedText),
        };
        kv.AddRange(h.Gpus.Select(g => new KeyValue("Ekran kartı", $"{g.Name}{(g.MemoryBytes is { } m ? ", " + Tr.Bytes(m) : "")}{(g.DriverVersion is { } v ? ", sürücü " + v : "")}")));
        kv.Add(new("Anakart", h.Board.Model == Reading.UnsupportedText ? h.Board.Model : $"{h.Board.Manufacturer} {h.Board.Model}"));
        kv.Add(new("BIOS", h.Board.BiosVersion + (h.Board.BiosDate is { } d ? $" ({Tr.Date(d)})" : "")));
        kv.Add(new("Windows", $"{h.Windows} (derleme {h.WindowsBuild})"));
        kv.Add(new("Açık kalma süresi", Tr.Duration(SystemInfoService.Uptime)));
        return new("Donanım bilgileri", [new KeyValueBlock(kv)]);
    }

    private ReportSection PerformanceSection()
    {
        var samples = monitor.History.Snapshot();
        if (samples.Count == 0) return new("Performans", [new ParagraphBlock("İzleme kapalı olduğu için ölçüm yok.")]);
        IReadOnlyList<string> Row(string name, Func<Core.Monitoring.MetricSample, Reading> pick, string unit)
        {
            var v = samples.Select(pick).Where(r => r.HasValue).ToList();
            if (v.Count == 0) return [name, Reading.UnsupportedText, "—", "—"];
            Reading R(double x) => v[0].Kind == ReadingKind.Estimated ? Reading.Estimated(x) : Reading.Measured(x);
            return [name, v[^1].Format(unit), R(v.Average(x => x.Value!.Value)).Format(unit), R(v.Max(x => x.Value!.Value)).Format(unit)];
        }
        return new("Performans",
        [
            new ParagraphBlock($"{Tr.DateTime(samples[0].Time)} – {Tr.DateTime(samples[^1].Time)} arasında {samples.Count} ölçüm."),
            new TableBlock(["Ölçüm", "Şu an", "Ortalama", "En yüksek"],
                [Row("İşlemci kullanımı", s => s.Cpu, "%"), Row("Ekran kartı kullanımı", s => s.Gpu, "%"), Row("Bellek kullanımı", s => s.Ram, "%"), Row("Disk etkinliği", s => s.Disk, "%"), Row("İşlemci sıcaklığı", s => s.CpuTemp, "°C"), Row("Ekran kartı sıcaklığı", s => s.GpuTemp, "°C")], [3, 1.6, 1.6, 1.6]),
        ]);
    }

    private ReportSection HistorySection(string title, HistoryKind kind, string empty)
    {
        var items = history.Read(kind, 40);
        return new(title, [items.Count == 0 ? new ParagraphBlock(empty) : new TableBlock(["Tarih", "İşlem", "Ayrıntı", "Boşalan"], items.Select(i => (IReadOnlyList<string>)[Tr.DateTime(i.Time), i.Title, i.Detail, i.Bytes > 0 ? Tr.Bytes(i.Bytes) : "—"]).ToList(), [1.7, 2, 3.2, 1.2])]);
    }

    public static void Save(ReportDocument doc, ReportFormat format, string path)
    {
        switch (format)
        {
            case ReportFormat.Pdf: PdfReport.Save(doc, path); break;
            case ReportFormat.Html: File.WriteAllText(path, HtmlReport.Render(doc)); break;
            default: File.WriteAllText(path, TextReport.Render(doc), new System.Text.UTF8Encoding(true)); break;
        }
    }
}
