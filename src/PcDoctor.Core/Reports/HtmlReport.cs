using System.Net;
using System.Text;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;

namespace PcDoctor.Core.Reports;

/// <summary>Dış kaynağa bağlanmayan, tek dosyalık HTML rapor.</summary>
public static class HtmlReport
{
    private const string Css = """
        :root{--bg:#f6f8f8;--card:#fff;--ink:#152024;--mut:#5b6b72;--line:#dde5e7;--ac:#0b7a54}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.55 "IBM Plex Sans","Segoe UI",system-ui,sans-serif}
        main{max-width:920px;margin:0 auto;padding:40px 24px 64px}header{display:flex;justify-content:space-between;align-items:flex-end;gap:24px;border-bottom:3px solid var(--ac);padding-bottom:18px}
        h1{font-size:28px;margin:0 0 4px}h2{font-size:18px;margin:34px 0 10px}.meta{color:var(--mut)}.score{text-align:right;font-size:40px;font-weight:600;line-height:1;color:var(--ac)}
        .score small{display:block;font-size:13px;font-weight:400;color:var(--mut);margin-top:6px}section>div,section>table,section>p{background:var(--card);border:1px solid var(--line);border-radius:8px;margin:0 0 12px}
        section>p{padding:12px 16px}table{width:100%;border-collapse:collapse;font-size:14px;overflow:hidden}th,td{text-align:left;padding:8px 14px;border-bottom:1px solid var(--line);vertical-align:top;overflow-wrap:anywhere}
        th{color:var(--mut);font-weight:600}tr:last-child td{border-bottom:0}.kv td:first-child{color:var(--mut);width:36%}.f{padding:12px 16px;border-bottom:1px solid var(--line)}.f:last-child{border:0}
        .f p{margin:4px 0 0;color:var(--mut)}.b{font-size:12px;font-weight:600;border-radius:4px;padding:2px 8px;margin-right:8px}.s0{background:#d9f2e6;color:#0b5c40}.s1{background:#dcebfb;color:#174f86}.s2{background:#fdeecb;color:#7a4d00}.s3{background:#fbdcd8;color:#8f1d12}
        footer{color:var(--mut);font-size:13px;margin-top:28px}@media print{body{background:#fff}section{break-inside:avoid}}
        """;

    public static string Render(ReportDocument doc)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"tr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>")
          .Append(E(doc.Title)).Append("</title><style>").Append(Css).Append("</style></head><body><main><header><div><h1>").Append(E(doc.Title))
          .Append("</h1><div class=\"meta\">").Append(E(doc.Machine)).Append(" · ").Append(E(Tr.DateTime(doc.Generated))).Append(" · PC Doctor ").Append(E(doc.AppVersion)).Append("</div></div>");
        if (doc.Score is { } s) sb.Append("<div class=\"score\">").Append(s).Append("<small>").Append(E(doc.ScoreText ?? "")).Append("</small></div>");
        sb.Append("</header>");
        foreach (var section in doc.Sections)
        {
            sb.Append("<section><h2>").Append(E(section.Title)).Append("</h2>");
            foreach (var block in section.Blocks) Write(sb, block);
            sb.Append("</section>");
        }
        return sb.Append("<footer>").Append(E(ReportDocument.Footnote)).Append("</footer></main></body></html>").ToString();
    }

    private static void Write(StringBuilder sb, ReportBlock block)
    {
        switch (block)
        {
            case ParagraphBlock p: sb.Append("<p>").Append(E(p.Text)).Append("</p>"); break;
            case KeyValueBlock kv:
                sb.Append("<table class=\"kv\">");
                foreach (var i in kv.Items) sb.Append("<tr><td>").Append(E(i.Key)).Append("</td><td>").Append(E(i.Value)).Append("</td></tr>");
                sb.Append("</table>");
                break;
            case TableBlock t:
                sb.Append("<table><thead><tr>");
                foreach (var h in t.Headers) sb.Append("<th>").Append(E(h)).Append("</th>");
                sb.Append("</tr></thead><tbody>");
                foreach (var r in t.Rows) { sb.Append("<tr>"); foreach (var c in r) sb.Append("<td>").Append(E(c)).Append("</td>"); sb.Append("</tr>"); }
                sb.Append("</tbody></table>");
                break;
            case FindingsBlock f:
                sb.Append("<div>");
                foreach (var i in f.Items)
                {
                    sb.Append("<div class=\"f\"><span class=\"b s").Append((int)i.Severity).Append("\">").Append(i.Severity.Label()).Append("</span><b>").Append(E(i.Title)).Append("</b><p>").Append(E(i.Detail)).Append("</p>");
                    if (i.Recommendation is not null) sb.Append("<p>Öneri: ").Append(E(i.Recommendation)).Append("</p>");
                    sb.Append("</div>");
                }
                sb.Append("</div>");
                break;
        }
    }

    // Dosya adı, sürücü adı gibi dış kaynaklı metinler HTML olarak yorumlanmasın.
    private static string E(string s) => WebUtility.HtmlEncode(s);
}
