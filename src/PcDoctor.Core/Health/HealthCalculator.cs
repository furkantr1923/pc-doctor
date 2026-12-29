using PcDoctor.Core.Models;

namespace PcDoctor.Core.Health;

public sealed record CategoryScore(HealthCategory Category, int Score, Severity Worst, int FindingCount);

public sealed record HealthScore(int Overall, Severity Status, IReadOnlyList<CategoryScore> Categories)
{
    public string Summary => Status switch
    {
        Severity.Critical => "Acil ilgilenilmesi gereken sorun var",
        Severity.Warning => "Bazı konular ilgini bekliyor",
        _ when Overall >= 90 => "Bilgisayarın iyi durumda",
        _ => "Küçük iyileştirmeler yapılabilir",
    };
}

/// <summary>
/// Bulgulardan 0–100 arası bir puan HESAPLAR. Bu bir donanım ölçümü değildir;
/// yalnızca gerçekten kontrol edilen kategoriler puana katılır.
/// </summary>
public static class HealthCalculator
{
    public static int Penalty(Severity s) => s switch
    {
        Severity.Critical => 45,
        Severity.Warning => 18,
        Severity.Information => 3,
        _ => 0,
    };

    private static double Weight(HealthCategory c) => c switch
    {
        HealthCategory.Storage or HealthCategory.Security => 1.5,
        HealthCategory.System => 1.25,
        HealthCategory.Startup or HealthCategory.Network => 0.75,
        _ => 1.0,
    };

    public static HealthScore? Calculate(IEnumerable<Finding> findings)
    {
        var categories = findings.Where(f => f.Checked).GroupBy(f => f.Category).OrderBy(g => g.Key).Select(g => new CategoryScore(
            g.Key,
            Math.Max(0, 100 - g.Sum(f => Penalty(f.Severity))),
            g.Max(f => f.Severity),
            g.Count(f => f.Severity >= Severity.Warning))).ToList();
        if (categories.Count == 0) return null;

        var overall = categories.Sum(c => c.Score * Weight(c.Category)) / categories.Sum(c => Weight(c.Category));
        var worst = categories.Max(c => c.Worst);
        // Tek bir kritik bulgu, iyi kategorilerin ortalaması altında kaybolmasın.
        if (worst == Severity.Critical) overall = Math.Min(overall, 59);
        else if (worst == Severity.Warning) overall = Math.Min(overall, 89);
        return new HealthScore((int)Math.Round(overall), worst, categories);
    }
}
