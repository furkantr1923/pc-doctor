namespace PcDoctor.Core.Cleanup;

/// <summary>
/// Silme işlemlerinin son güvenlik kapısı. Bir yolun silinebilir olup olmadığına yalnızca burası karar verir.
/// </summary>
public sealed class PathGuard
{
    private static readonly HashSet<string> ProtectedRootFiles = new(StringComparer.OrdinalIgnoreCase)
        { "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "DumpStack.log.tmp" };

    private static readonly string[] ProtectedDriveFolders =
        ["$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "EFI", "$WinREAgent", "Config.Msi", "PerfLogs"];

    private readonly string[] _protected;

    public PathGuard(IEnumerable<string> protectedFolders) =>
        _protected = protectedFolders.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Clean).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string Clean(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary><paramref name="path"/> gerçekten <paramref name="root"/> klasörünün İÇİNDE mi? ("C:\Temp2", "C:\Temp" içinde sayılmaz.)</summary>
    public static bool IsInside(string path, string root)
    {
        string full, cleanRoot;
        try { full = Clean(path); cleanRoot = Clean(root); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        var prefix = Path.EndsInDirectorySeparator(cleanRoot) ? cleanRoot : cleanRoot + Path.DirectorySeparatorChar;
        return full.Length > prefix.Length && full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows'a, kurulu programlara ya da önyüklemeye ait bir yol mu?</summary>
    public bool IsProtected(string path)
    {
        string full;
        try { full = Clean(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return true; }

        var drive = Path.GetPathRoot(full) ?? "";
        var relative = full.Length > drive.Length ? full[drive.Length..] : "";
        if (relative.Length == 0) return true; // sürücünün kendisi
        var first = relative.Split(Path.DirectorySeparatorChar, 2)[0];
        if (ProtectedDriveFolders.Contains(first, StringComparer.OrdinalIgnoreCase)) return true;
        if (!relative.Contains(Path.DirectorySeparatorChar) && ProtectedRootFiles.Contains(first)) return true;
        return _protected.Any(p => string.Equals(full, p, StringComparison.OrdinalIgnoreCase) || IsInside(full, p));
    }

    /// <summary>Dosya ile kök arasında başka yere yönlendiren bir bağlantı (junction/symlink) var mı?</summary>
    public static bool CrossesLink(string path, string root)
    {
        var cleanRoot = Clean(root);
        for (var current = Clean(path); current.Length > cleanRoot.Length; current = Path.GetDirectoryName(current)!)
        {
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
            if (Path.GetDirectoryName(current) is null) break;
        }
        return false;
    }
}
