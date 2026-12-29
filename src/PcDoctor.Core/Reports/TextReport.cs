using System.Text;
using PcDoctor.Core.Common;

namespace PcDoctor.Core.Reports;

public static class TextReport
{
    private const int Width = 92;

    public static string Render(ReportDocument doc)
    {
        var sb = new StringBuilder();
        sb.AppendLine(new string('=', Width)).AppendLine("  " + doc.Title.ToUpper(Tr.Culture)).AppendLine(new string('=', Width));
        sb.AppendLine($"  Bilgisayar : {doc.Machine}").AppendLine($"  Tarih      : {Tr.DateTime(doc.Generated)}").AppendLine($"  Sürüm      : PC Doctor {doc.AppVersion}");
        if (doc.Score is { } score) sb.AppendLine($"  Sağlık     : {score}/100 — {doc.ScoreText}");
        foreach (var section in doc.Sections)
        {
            sb.AppendLine().AppendLine(section.Title.ToUpper(Tr.Culture)).AppendLine(new string('-', Width));
            foreach (var block in section.Blocks) Write(sb, block);
        }
        sb.AppendLine().AppendLine(new string('-', Width));
        Wrap(sb, ReportDocument.Footnote, "");
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, ReportBlock block)
    {
        switch (block)
        {
            case ParagraphBlock p: Wrap(sb, p.Text, "  "); break;
            case KeyValueBlock kv:
                var w = Math.Min(34, kv.Items.Count == 0 ? 0 : kv.Items.Max(i => i.Key.Length));
                foreach (var i in kv.Items) sb.AppendLine($"  {i.Key.PadRight(w)} : {i.Value}");
                break;
            case FindingsBlock f:
                foreach (var i in f.Items)
                {
                    sb.AppendLine($"  [{i.Severity.Label().ToUpper(Tr.Culture)}] {i.Title}");
                    Wrap(sb, i.Detail, "      ");
                    if (i.Recommendation is not null) Wrap(sb, "Öneri: " + i.Recommendation, "      ");
                }
                break;
            case TableBlock t:
                var sum = t.Widths.Sum();
                var widths = t.Widths.Select(x => Math.Max(6, (int)((Width - 2 - 2 * t.Widths.Count) * x / sum))).ToArray();
                void Row(IReadOnlyList<string> cells) =>
                    sb.AppendLine(("  " + string.Join("  ", cells.Select((c, i) => Fit(c, widths[i])))).TrimEnd());
                Row(t.Headers);
                Row(widths.Select(x => new string('·', x)).ToArray());
                foreach (var r in t.Rows) Row(r);
                break;
        }
        sb.AppendLine();
    }

    private static string Fit(string s, int w)
    {
        s = s.ReplaceLineEndings(" ");
        return s.Length <= w ? s.PadRight(w) : s[..(w - 1)] + "…";
    }

    private static void Wrap(StringBuilder sb, string text, string indent)
    {
        var line = new StringBuilder(indent);
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length + word.Length + 1 > Width && line.Length > indent.Length) { sb.AppendLine(line.ToString().TrimEnd()); line.Clear().Append(indent); }
            line.Append(word).Append(' ');
        }
        if (line.Length > indent.Length) sb.AppendLine(line.ToString().TrimEnd());
    }
}
