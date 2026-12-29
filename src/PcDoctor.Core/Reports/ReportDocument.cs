using PcDoctor.Core.Models;

namespace PcDoctor.Core.Reports;

[Flags]
public enum ReportSections
{
    None = 0, Hardware = 1, Health = 2, Storage = 4, Performance = 8, Security = 16,
    Diagnostics = 32, Cleanup = 64, Optimization = 128, Warnings = 256, All = 511,
}

public enum ReportFormat { Pdf, Html, Txt }

public abstract record ReportBlock;
public sealed record ParagraphBlock(string Text) : ReportBlock;
public sealed record KeyValueBlock(IReadOnlyList<KeyValue> Items) : ReportBlock;
/// <param name="Widths">Sütunların göreli genişlikleri.</param>
public sealed record TableBlock(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<double> Widths) : ReportBlock;
public sealed record FindingsBlock(IReadOnlyList<Finding> Items) : ReportBlock;

public sealed record ReportSection(string Title, IReadOnlyList<ReportBlock> Blocks);

public sealed record ReportDocument(string Title, string Machine, DateTime Generated, string AppVersion, int? Score, string? ScoreText, IReadOnlyList<ReportSection> Sections)
{
    public const string Footnote =
        "“≈” işareti tahmini değeri, “Desteklenmiyor” ise donanımın bu bilgiyi vermediğini gösterir. " +
        "Sağlık puanı bulgulardan hesaplanır, donanım ölçümü değildir.";
}
