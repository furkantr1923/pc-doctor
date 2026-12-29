using PcDoctor.Core.Common;

namespace PcDoctor.Core.Cleanup;

/// <summary>Temizlenebilecek bir konum türü. Yalnızca burada açıkça tanımlanan kökler temizlenebilir.</summary>
public sealed record CleanupCategory(
    string Id,
    string Title,
    string Description,
    string Reason,
    IReadOnlyList<string> Roots,
    TimeSpan MinAge,
    bool RequiresAdmin = false,
    string Pattern = "*",
    bool Recursive = true,
    bool DefaultSelected = true,
    bool AllowAutomatic = false,
    IReadOnlyList<string>? BlockingProcesses = null);

public sealed record CleanupItem(string Path, string Root, long Size, DateTime LastWrite);

public sealed record CleanupPreview(CleanupCategory Category, IReadOnlyList<CleanupItem> Items, int Inaccessible)
{
    public long TotalBytes { get; } = Items.Sum(i => i.Size);
}

public sealed record CleanupResult(int Deleted, long FreedBytes, int Skipped, IReadOnlyList<string> SkippedSamples, bool Cancelled);

/// <summary>
/// Önce listeler, sonra (yalnızca çağıran onay aldıysa) siler. Kilitli dosyalar atlanır,
/// bağlantılar takip edilmez, listeden sonra değişen dosyaya dokunulmaz.
/// </summary>
public sealed class CleanupEngine(IAppLog? log = null, Func<DateTime>? clock = null)
{
    private readonly Func<DateTime> _now = clock ?? (() => DateTime.Now);

    public CleanupPreview Scan(CleanupCategory category, CancellationToken ct = default)
    {
        var items = new List<CleanupItem>();
        var inaccessible = 0;
        var limit = _now() - category.MinAge;
        foreach (var root in category.Roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root) || IsLink(root)) continue;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out var folder))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var info = new DirectoryInfo(folder);
                    foreach (var file in info.EnumerateFiles(category.Pattern))
                    {
                        if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        // Yeni oluşturulmuş dosya, süren bir kurulumun parçası olabilir.
                        var newest = file.LastWriteTime > file.CreationTime ? file.LastWriteTime : file.CreationTime;
                        if (newest > limit) continue;
                        items.Add(new CleanupItem(file.FullName, root, file.Length, file.LastWriteTime));
                    }
                    if (!category.Recursive) continue;
                    foreach (var sub in info.EnumerateDirectories())
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(sub.FullName);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { inaccessible++; }
            }
        }
        return new CleanupPreview(category, items.OrderByDescending(i => i.Size).ToList(), inaccessible);
    }

    public CleanupResult Delete(CleanupPreview preview, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        int deleted = 0, skipped = 0, done = 0;
        long freed = 0;
        var samples = new List<string>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cancelled = false;

        foreach (var item in preview.Items)
        {
            if (ct.IsCancellationRequested) { cancelled = true; break; }
            var reason = TryDelete(preview.Category, item);
            if (reason is null)
            {
                deleted++;
                freed += item.Size;
                if (Path.GetDirectoryName(item.Path) is { } parent && PathGuard.IsInside(parent, item.Root)) folders.Add(parent);
            }
            else
            {
                skipped++;
                if (samples.Count < 20) samples.Add($"{item.Path} — {reason}");
            }
            if (++done % 50 == 0) progress?.Report((double)done / preview.Items.Count);
        }

        RemoveEmptyFolders(folders, preview.Category);
        progress?.Report(1);
        log?.Info($"Temizlik [{preview.Category.Id}]: {deleted} dosya silindi, {Tr.Bytes(freed)} boşaldı, {skipped} dosya atlandı.");
        return new CleanupResult(deleted, freed, skipped, samples, cancelled);
    }

    private static string? TryDelete(CleanupCategory category, CleanupItem item)
    {
        if (!category.Roots.Contains(item.Root, StringComparer.OrdinalIgnoreCase) || !PathGuard.IsInside(item.Path, item.Root))
            return "izin verilen klasörün dışında";
        try
        {
            var file = new FileInfo(item.Path);
            if (!file.Exists) return "artık yok";
            if (PathGuard.CrossesLink(item.Path, item.Root)) return "bağlantı içeriyor";
            if (file.Length != item.Size || file.LastWriteTime != item.LastWrite) return "listelendikten sonra değişmiş";
            if (file.IsReadOnly) return "salt okunur";
            file.Delete();
            return null;
        }
        catch (UnauthorizedAccessException) { return "izin yok"; }
        catch (IOException) { return "kullanımda"; }
    }

    private static void RemoveEmptyFolders(IEnumerable<string> folders, CleanupCategory category)
    {
        // Yalnızca içinden dosya sildiğimiz ve tamamen boş kalan alt klasörler kaldırılır; kök asla silinmez.
        foreach (var start in folders.OrderByDescending(f => f.Length))
        {
            var root = category.Roots.FirstOrDefault(r => PathGuard.IsInside(start, r));
            if (root is null) continue;
            for (var folder = start; folder is not null && PathGuard.IsInside(folder, root); folder = Path.GetDirectoryName(folder))
            {
                try
                {
                    if (!Directory.Exists(folder)) continue;
                    if (Directory.EnumerateFileSystemEntries(folder).Any()) break;
                    Directory.Delete(folder, recursive: false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { break; }
            }
        }
    }

    private static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }
}
