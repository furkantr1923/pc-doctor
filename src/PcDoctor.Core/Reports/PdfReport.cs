using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PdfSharp.Fonts;

namespace PcDoctor.Core.Reports;

/// <summary>PDF yazı tipini uygulamanın kendi kaynaklarından verir; sistemde kurulu yazı tipine bağımlı değildir.</summary>
public sealed class ReportFonts(byte[] regular, byte[] semiBold) : IFontResolver
{
    public const string Family = "Rapor";
    public byte[]? GetFont(string faceName) => faceName == "bold" ? semiBold : regular;
    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? "bold" : "regular");
    public static void Register(byte[] regular, byte[] semiBold) => GlobalFontSettings.FontResolver ??= new ReportFonts(regular, semiBold);
}

public static class PdfReport
{
    private static readonly Color Ink = new(21, 32, 36), Muted = new(91, 107, 114), Line = new(221, 229, 231), Accent = new(11, 122, 84);
    private const double PageWidthCm = 17.0;

    public static void Save(ReportDocument doc, string path)
    {
        var renderer = new PdfDocumentRenderer { Document = Build(doc) };
        renderer.RenderDocument();
        renderer.PdfDocument.Info.Title = doc.Title;
        renderer.PdfDocument.Info.Creator = "PC Doctor " + doc.AppVersion;
        renderer.PdfDocument.Save(path);
    }

    private static Document Build(ReportDocument doc)
    {
        var d = new Document();
        var normal = d.Styles[StyleNames.Normal]!;
        normal.Font.Name = ReportFonts.Family;
        normal.Font.Size = 9.5;
        normal.Font.Color = Ink;

        var page = d.AddSection();
        page.PageSetup = d.DefaultPageSetup.Clone();
        page.PageSetup.PageFormat = PageFormat.A4;
        page.PageSetup.LeftMargin = page.PageSetup.RightMargin = "2cm";
        page.PageSetup.TopMargin = "2cm";
        page.PageSetup.BottomMargin = "2cm";

        var footer = page.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 8;
        footer.Format.Font.Color = Muted;
        footer.Format.Alignment = ParagraphAlignment.Right;
        footer.AddText("PC Doctor · Sayfa ");
        footer.AddPageField();
        footer.AddText(" / ");
        footer.AddNumPagesField();

        var head = page.AddTable();
        head.AddColumn(Unit.FromCentimeter(12.5));
        head.AddColumn(Unit.FromCentimeter(4.5)).Format.Alignment = ParagraphAlignment.Right;
        var hr = head.AddRow();
        hr.Borders.Bottom.Width = 2;
        hr.Borders.Bottom.Color = Accent;
        hr.BottomPadding = 8;
        var title = hr.Cells[0].AddParagraph(doc.Title);
        title.Format.Font.Size = 20;
        title.Format.Font.Bold = true;
        var meta = hr.Cells[0].AddParagraph($"{doc.Machine} · {Tr.DateTime(doc.Generated)} · PC Doctor {doc.AppVersion}");
        meta.Format.Font.Color = Muted;
        if (doc.Score is { } score)
        {
            var s = hr.Cells[1].AddParagraph(score + " / 100");
            s.Format.Font.Size = 20; s.Format.Font.Bold = true; s.Format.Font.Color = Accent;
            var t = hr.Cells[1].AddParagraph(doc.ScoreText ?? "");
            t.Format.Font.Size = 8.5; t.Format.Font.Color = Muted;
        }

        foreach (var section in doc.Sections)
        {
            var h = page.AddParagraph(section.Title);
            h.Format.Font.Size = 13;
            h.Format.Font.Bold = true;
            h.Format.SpaceBefore = 16;
            h.Format.SpaceAfter = 5;
            h.Format.KeepWithNext = true;
            h.Format.OutlineLevel = OutlineLevel.Level1;
            foreach (var block in section.Blocks) Write(page, block);
        }

        var note = page.AddParagraph(ReportDocument.Footnote);
        note.Format.SpaceBefore = 16;
        note.Format.Font.Size = 8;
        note.Format.Font.Color = Muted;
        return d;
    }

    private static void Write(Section page, ReportBlock block)
    {
        switch (block)
        {
            case ParagraphBlock p:
                page.AddParagraph(p.Text).Format.SpaceAfter = 6;
                break;
            case KeyValueBlock kv when kv.Items.Count > 0:
                var t = NewTable(page, [1, 2]);
                foreach (var i in kv.Items)
                {
                    var r = t.AddRow();
                    r.Cells[0].AddParagraph(Break(i.Key)).Format.Font.Color = Muted;
                    r.Cells[1].AddParagraph(Break(i.Value));
                }
                Space(page);
                break;
            case TableBlock tb:
                var table = NewTable(page, tb.Widths);
                var head = table.AddRow();
                head.HeadingFormat = true;
                for (var i = 0; i < tb.Headers.Count; i++)
                {
                    var c = head.Cells[i].AddParagraph(tb.Headers[i]);
                    c.Format.Font.Bold = true;
                    c.Format.Font.Color = Muted;
                }
                foreach (var row in tb.Rows)
                {
                    var r = table.AddRow();
                    for (var i = 0; i < row.Count; i++) r.Cells[i].AddParagraph(Break(row[i]));
                }
                Space(page);
                break;
            case FindingsBlock f:
                var ft = NewTable(page, [1.1, 7]);
                foreach (var i in f.Items)
                {
                    var r = ft.AddRow();
                    var label = r.Cells[0].AddParagraph(i.Severity.Label());
                    label.Format.Font.Bold = true;
                    label.Format.Font.Color = ColorOf(i.Severity);
                    r.Cells[1].AddParagraph(Break(i.Title)).Format.Font.Bold = true;
                    r.Cells[1].AddParagraph(Break(i.Detail)).Format.Font.Color = Muted;
                    if (i.Recommendation is not null) r.Cells[1].AddParagraph("Öneri: " + Break(i.Recommendation));
                }
                Space(page);
                break;
        }
    }

    private static Table NewTable(Section page, IReadOnlyList<double> widths)
    {
        var table = page.AddTable();
        table.Borders.Bottom.Width = 0.5;
        table.Borders.Bottom.Color = Line;
        table.TopPadding = table.BottomPadding = 2.5;
        var sum = widths.Sum();
        foreach (var w in widths) table.AddColumn(Unit.FromCentimeter(PageWidthCm * w / sum));
        return table;
    }

    private static void Space(Section page) => page.AddParagraph().Format.Font.Size = 4;

    /// <summary>MigraDoc boşluksuz uzun metni (dosya yolu gibi) bölemez; ayraçlardan sonra bölünebilir nokta ekle.</summary>
    private static string Break(string s)
    {
        if (!s.Split(' ').Any(w => w.Length > 34)) return s;
        var sb = new System.Text.StringBuilder(s.Length + 16);
        var run = 0;
        foreach (var ch in s)
        {
            sb.Append(ch);
            run = ch == ' ' ? 0 : run + 1;
            if (ch is '\\' or '/' or '_' or '-' or '.' || run >= 30) { sb.Append('\u200B'); run = 0; }
        }
        return sb.ToString();
    }

    private static Color ColorOf(Severity s) => s switch
    {
        Severity.Normal => Accent,
        Severity.Information => new Color(23, 79, 134),
        Severity.Warning => new Color(150, 95, 0),
        _ => new Color(178, 36, 22),
    };
}
