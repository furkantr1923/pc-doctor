using PcDoctor.Core.Health;

namespace PcDoctor.App.ViewModels;

public sealed record CategoryView(string Name, int Score, Severity Severity, string Text, IReadOnlyList<Finding> Findings);

public sealed partial class HealthViewModel : PageViewModel
{
    public HealthViewModel(Host host, IShell shell) : base(host, shell, "health", "PC Sağlığı", "Puanın nereden geldiğini gör", "Health") { }

    [ObservableProperty] private double _score = double.NaN;
    [ObservableProperty] private string _scoreText = "—";
    [ObservableProperty] private string _summary = "Henüz tarama yapılmadı";
    [ObservableProperty] private string _time = "";
    [ObservableProperty] private Severity? _severity;
    [ObservableProperty] private IReadOnlyList<CategoryView> _categories = [];
    [ObservableProperty] private bool _hasScan;

    public override Task EnterAsync() { Show(); return Task.CompletedTask; }

    private void Show()
    {
        if (Host.Diagnostics.Last is not { Score: { } s } r) return;
        HasScan = true;
        (Score, ScoreText, Summary, Severity) = (s.Overall, s.Overall.ToString(), s.Summary, s.Status == Core.Models.Severity.Information ? Core.Models.Severity.Normal : s.Status);
        Time = $"{Tr.DateTime(r.Time)} taraması, {Tr.Duration(r.Duration)} sürdü";
        Categories = s.Categories.OrderBy(c => c.Score).Select(c => new CategoryView(c.Category.Label(), c.Score, c.Worst == Core.Models.Severity.Information ? Core.Models.Severity.Normal : c.Worst,
            c.FindingCount == 0 ? "Uyarı yok" : $"{c.FindingCount} uyarı", r.Findings.Where(f => f.Category == c.Category).ToList())).ToList();
    }

    [RelayCommand]
    private Task Scan() => RunAsync("Tarama başlıyor…", async ct =>
    {
        await Host.Diagnostics.RunAsync(DiagnosticScope.Full, new Progress<DiagnosticProgress>(p => { Progress = 100.0 * p.Done / p.Total; BusyText = p.Current; }), ct);
        Show();
    });

    public static string Explanation => $"Puan bir donanım ölçümü değildir, taramadaki bulgulardan hesaplanır: her alan 100 ile başlar, " +
        $"kritik bulgu {HealthCalculator.Penalty(Core.Models.Severity.Critical)}, uyarı {HealthCalculator.Penalty(Core.Models.Severity.Warning)}, bilgi {HealthCalculator.Penalty(Core.Models.Severity.Information)} puan düşürür. " +
        "Depolama ve güvenlik daha ağırlıklıdır. Kritik bir bulgu varsa genel puan 59’u, uyarı varsa 89’u geçemez. Denetlenemeyen konular puanı etkilemez.";
}
