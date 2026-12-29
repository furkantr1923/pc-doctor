using System.Text;
using PcDoctor.Core.Models;
using PcDoctor.Core.Reports;

namespace PcDoctor.Core.Tests;

public sealed class ReportTests : TempDir
{
    internal static ReportDocument Doc() => new("PC Doctor Sağlık Raporu", "TEST-PC", new DateTime(2026, 12, 29, 10, 0, 0), "1.0.0", 82, "Bazı konular ilgini bekliyor",
    [
        new ReportSection("Donanım", [new KeyValueBlock([new("İşlemci", "Intel Core i7-10750H"), new("Sıcaklık", "Desteklenmiyor")])]),
        new ReportSection("Tanılama", [new FindingsBlock([new Finding("a", HealthCategory.Storage, "Disk dolmak üzere <script>alert(1)</script>", "C: sürücüsünde az yer var. ĞÜŞİÖÇ ğüşıöç", Severity.Warning, "Temizlik yap.")])]),
        new ReportSection("Büyük dosyalar", [new TableBlock(["Dosya", "Boyut"], Enumerable.Range(1, 80).Select(i => (IReadOnlyList<string>)[$@"C:\Users\test\Cok\Uzun\Klasor\Yolu\Burada\dosya_{i}_uzun_bir_ad_ile_devam_ediyor.bin", $"{i} MB"]).ToList(), [4, 1])]),
    ]);

    [Fact]
    public void Text_contains_everything_and_wraps()
    {
        var t = TextReport.Render(Doc());
        Assert.Contains("DONANIM", t);
        Assert.Contains("82/100", t);
        Assert.Contains("[UYARI]", t);
        Assert.Contains("Desteklenmiyor", t);
        Assert.All(t.Split(Environment.NewLine).Where(l => !l.Contains("script")), l => Assert.True(l.Length <= 92, l));
    }

    [Fact]
    public void Html_escapes_foreign_text_and_loads_nothing_external()
    {
        var h = HtmlReport.Render(Doc());
        Assert.DoesNotContain("<script", h);
        Assert.Contains("&lt;script&gt;", h);
        Assert.DoesNotContain("http", h);
        Assert.Contains("lang=\"tr\"", h);
    }

    [Fact]
    public void Pdf_is_written()
    {
        var fonts = Path.Combine(AppContext.BaseDirectory, "Fonts");
        ReportFonts.Register(File.ReadAllBytes(Path.Combine(fonts, "IBMPlexSans-Regular.ttf")), File.ReadAllBytes(Path.Combine(fonts, "IBMPlexSans-SemiBold.ttf")));
        var path = Environment.GetEnvironmentVariable("PCD_PDF_OUT") ?? Path.Combine(Dir, "r.pdf");
        PdfReport.Save(Doc(), path);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 10_000);
    }
}
