using PcDoctor.Core.Reports;

namespace PcDoctor.App.ViewModels;

public sealed partial class SectionToggle(string name, ReportSections value) : ObservableObject { public string Name { get; } = name; public ReportSections Value { get; } = value; [ObservableProperty] private bool _isOn = true; }
public sealed record ReportFile(string Name, string Path, string Size, DateTime Date);

public sealed partial class ReportsViewModel : PageViewModel
{
    public ReportsViewModel(Host host, IShell shell) : base(host, shell, "reports", "Raporlar", "PDF, HTML ve TXT sağlık raporu", "Report") { }

    public SectionToggle[] Sections { get; } =
    [
        new("Sistem sağlığı", ReportSections.Health), new("Uyarılar", ReportSections.Warnings), new("Donanım bilgileri", ReportSections.Hardware), new("Depolama sağlığı", ReportSections.Storage), new("Performans", ReportSections.Performance),
        new("Güvenlik durumu", ReportSections.Security), new("Tanılama sonuçları", ReportSections.Diagnostics), new("Temizlik geçmişi", ReportSections.Cleanup), new("İyileştirme geçmişi", ReportSections.Optimization),
    ];
    public string[] Formats { get; } = ["PDF", "HTML", "TXT"];
    [ObservableProperty] private int _format;
    [ObservableProperty] private bool _includeHostname = true;
    [ObservableProperty] private IReadOnlyList<ReportFile> _files = [];
    [ObservableProperty] private string _folder = "";
    [ObservableProperty] private string _scanNote = "";
    [ObservableProperty] private string? _lastPath;

    public override Task EnterAsync()
    {
        Folder = Host.ReportFolder;
        ScanNote = Host.Diagnostics.Last is { } r ? $"Rapor {Tr.DateTime(r.Time)} tarihli taramayı kullanır." : "Henüz tarama yapılmadı; sağlık ve tanılama bölümleri boş kalır.";
        Refresh();
        return Task.CompletedTask;
    }

    private void Refresh()
    {
        try
        {
            Files = Directory.Exists(Folder) ? new DirectoryInfo(Folder).EnumerateFiles("PC-Doctor-Rapor-*").OrderByDescending(f => f.LastWriteTime).Take(50).Select(f => new ReportFile(f.Name, f.FullName, Tr.Bytes(f.Length), f.LastWriteTime)).ToList() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Files = []; }
    }

    [RelayCommand]
    private Task Create() => RunAsync("Rapor hazırlanıyor…", async ct =>
    {
        var sections = Sections.Where(s => s.IsOn).Aggregate(ReportSections.None, (a, s) => a | s.Value);
        if (sections == ReportSections.None) { Shell.Toast("En az bir bölüm seç.", Severity.Information); return; }
        var format = (ReportFormat)Format;
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"PC-Doctor-Rapor-{DateTime.Now:yyyyMMdd-HHmmss}.{Formats[Format].ToLowerInvariant()}");
        var doc = await Host.Reports.BuildAsync(sections, IncludeHostname, ct);
        await Task.Run(() => ReportBuilder.Save(doc, format, path), ct);
        LastPath = path;
        Host.Log.Info("Rapor oluşturuldu: " + path);
        Refresh();
        Shell.Toast("Rapor hazır: " + Path.GetFileName(path));
    });

    [RelayCommand] private void OpenFile(string? path) { if (path is null || !File.Exists(path) || !ProcessRunner.Open(path)) Shell.Toast("Dosya açılamadı.", Severity.Warning); }
    [RelayCommand] private void OpenFolder() { Directory.CreateDirectory(Folder); ProcessRunner.Open(Folder); }
}
