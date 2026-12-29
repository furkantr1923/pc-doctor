using System.Net;
using System.Text.RegularExpressions;

namespace PcDoctor.Core.Common;

public static partial class Validation
{
    [GeneratedRegex(@"^(?=.{1,253}$)([a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)*[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?$")]
    private static partial Regex HostPattern();

    /// <summary>Ping ve DNS testinde kullanıcı girdisini denetler; adres biçimindeki metinden ana bilgisayar adını ayıklar.</summary>
    public static bool TryHost(string? input, out string host)
    {
        host = (input ?? "").Trim();
        if (host.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(host, UriKind.Absolute, out var uri)) host = uri.Host;
        if (IPAddress.TryParse(host, out _)) return true;
        try { host = new System.Globalization.IdnMapping().GetAscii(host); } catch (ArgumentException) { return false; }
        return HostPattern().IsMatch(host);
    }

    /// <summary>
    /// Kayıt defterindeki kaldırma/başlangıç komutunu program ve bağımsız değişken olarak ayırır.
    /// Komut asla kabuk (cmd) üzerinden çalıştırılmaz.
    /// </summary>
    public static (string Program, string Arguments)? SplitCommand(string? command, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var text = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
        if (text.Length == 0) return null;
        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end < 2 ? null : (text[1..end], text[(end + 1)..].Trim());
        }
        // Tırnaksız ve boşluklu yollar: ".exe" ile biten ve diskte bulunan ilk parçayı bul.
        for (var i = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase))
        {
            var end = i + 4;
            if (end < text.Length && text[end] != ' ') continue;
            if (fileExists(text[..end])) return (text[..end], text[end..].Trim());
        }
        var space = text.IndexOf(' ');
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].Trim());
    }
}
