using System.Security.Cryptography;

namespace PcDoctor.Core.Storage;

public sealed record FileEntry(string Path, long Size, DateTime LastWrite)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}
public sealed record FolderEntry(string Path, long Size, int FileCount);
public sealed record TypeGroup(string Name, long Size, int Count);
public sealed record DuplicateGroup(string Hash, long Size, IReadOnlyList<FileEntry> Files)
{
    public long WastedBytes => Size * (Files.Count - 1);
}
public sealed record StorageReport(
    string Root, long TotalBytes, int FileCount, int FolderCount, int Inaccessible,
    IReadOnlyList<FileEntry> LargeFiles, IReadOnlyList<FolderEntry> LargeFolders,
    IReadOnlyList<TypeGroup> Types, IReadOnlyList<FileEntry> OldFiles);
public sealed record ScanProgress(int Files, long Bytes, string Current);

public static class FileTypes
{
    private static readonly Dictionary<string, string> Map = Build(
        ("Video", "mp4 mkv avi mov wmv webm m4v flv ts mpg mpeg"),
        ("Fotoğraf ve görsel", "jpg jpeg png gif bmp webp heic tif tiff raw cr2 nef svg psd ico"),
        ("Müzik ve ses", "mp3 wav flac aac ogg m4a wma opus"),
        ("Belge", "pdf doc docx xls xlsx ppt pptx txt rtf odt ods csv md epub"),
        ("Arşiv", "zip rar 7z tar gz bz2 xz cab"),
        ("Disk kalıbı", "iso img vhd vhdx vmdk qcow2 wim esd"),
        ("Program ve kitaplık", "exe dll msi msix appx sys ocx"),
        ("Oyun ve paket verisi", "pak ucas utoc vpk bsa ba2 rpf forge wad bundle assets"),
        ("Veritabanı ve günlük", "db sqlite mdb accdb log etl dmp"),
        ("Kod ve yapılandırma", "cs js py java cpp h html css json xml yml yaml ini"));

    private static Dictionary<string, string> Build(params (string Name, string Ext)[] groups)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, ext) in groups) foreach (var e in ext.Split(' ')) map["." + e] = name;
        return map;
    }

    public static string GroupOf(string path) => Map.GetValueOrDefault(Path.GetExtension(path), "Diğer");
}

/// <summary>Disk kullanımını tek geçişte, özyinelemesiz ve bağlantıları takip etmeden çözümler.</summary>
public sealed class StorageAnalyzer(Func<DateTime>? clock = null)
{
    private readonly Func<DateTime> _now = clock ?? (() => DateTime.Now);

    public StorageReport Analyze(string root, int top = 100, long oldFileMinSize = 10 * 1024 * 1024, int oldDays = 365,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        root = Path.GetFullPath(root);
        var large = new PriorityQueue<FileEntry, long>();
        var old = new PriorityQueue<FileEntry, long>();
        var types = new Dictionary<string, (long Size, int Count)>();
        var nodes = new List<(string Path, int Parent, long Size, int Files)>();
        var pending = new Stack<(string Path, int Parent)>();
        pending.Push((root, -1));
        long total = 0;
        int files = 0, inaccessible = 0;
        var oldLimit = _now().AddDays(-oldDays);

        while (pending.TryPop(out var next))
        {
            ct.ThrowIfCancellationRequested();
            var index = nodes.Count;
            long size = 0;
            var count = 0;
            try
            {
                foreach (var entry in new DirectoryInfo(next.Path).EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is DirectoryInfo dir) { pending.Push((dir.FullName, index)); continue; }
                    var file = (FileInfo)entry;
                    var length = file.Length;
                    size += length;
                    count++;
                    var group = FileTypes.GroupOf(file.Name);
                    var t = types.GetValueOrDefault(group);
                    types[group] = (t.Size + length, t.Count + 1);
                    var item = new FileEntry(file.FullName, length, file.LastWriteTime);
                    Keep(large, item, top);
                    if (length >= oldFileMinSize && file.LastWriteTime < oldLimit) Keep(old, item, top);
                    if ((++files & 1023) == 0) progress?.Report(new ScanProgress(files, total + size, next.Path));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { inaccessible++; }
            total += size;
            nodes.Add((next.Path, next.Parent, size, count));
        }

        // Alt klasör boyutlarını üst klasörlere topla (çocuklar her zaman listede sonra gelir).
        for (var i = nodes.Count - 1; i > 0; i--)
        {
            var n = nodes[i];
            var p = nodes[n.Parent];
            nodes[n.Parent] = p with { Size = p.Size + n.Size, Files = p.Files + n.Files };
        }

        progress?.Report(new ScanProgress(files, total, root));
        return new StorageReport(root, total, files, nodes.Count, inaccessible,
            Drain(large),
            nodes.Skip(1).OrderByDescending(n => n.Size).Take(top).Select(n => new FolderEntry(n.Path, n.Size, n.Files)).ToList(),
            types.Select(t => new TypeGroup(t.Key, t.Value.Size, t.Value.Count)).OrderByDescending(t => t.Size).ToList(),
            Drain(old));

        static void Keep(PriorityQueue<FileEntry, long> q, FileEntry e, int top)
        {
            if (q.Count < top) q.Enqueue(e, e.Size);
            else if (top > 0 && q.TryPeek(out _, out var min) && e.Size > min) q.DequeueEnqueue(e, e.Size);
        }
        static List<FileEntry> Drain(PriorityQueue<FileEntry, long> q) =>
            q.UnorderedItems.Select(x => x.Element).OrderByDescending(x => x.Size).ToList();
    }

    /// <summary>
    /// Kopya bulma üç aşamalı: aynı boyut → ilk 64 KB aynı → tüm içeriğin SHA-256 özeti aynı.
    /// Yalnızca bit düzeyinde aynı olan dosyalar kopya sayılır; isim benzerliği kullanılmaz.
    /// </summary>
    public async Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(string root, long minSize = 1024 * 1024,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var bySize = new Dictionary<long, List<FileEntry>>();
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        var seen = 0;
        while (pending.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is DirectoryInfo d) { pending.Push(d.FullName); continue; }
                    var f = (FileInfo)entry;
                    if (f.Length < minSize) continue;
                    if (!bySize.TryGetValue(f.Length, out var list)) bySize[f.Length] = list = [];
                    list.Add(new FileEntry(f.FullName, f.Length, f.LastWriteTime));
                    if ((++seen & 255) == 0) progress?.Report(new ScanProgress(seen, 0, folder));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        }

        var result = new List<DuplicateGroup>();
        foreach (var sameSize in bySize.Values.Where(l => l.Count > 1))
        {
            foreach (var samePrefix in await GroupByHash(sameSize, 64 * 1024))
                foreach (var same in await GroupByHash(samePrefix.Files, long.MaxValue))
                    result.Add(new DuplicateGroup(same.Hash, same.Files[0].Size, same.Files));
            ct.ThrowIfCancellationRequested();
        }
        return result.OrderByDescending(g => g.WastedBytes).ToList();

        async Task<List<(string Hash, List<FileEntry> Files)>> GroupByHash(List<FileEntry> files, long limit)
        {
            var map = new Dictionary<string, List<FileEntry>>();
            foreach (var f in files)
            {
                progress?.Report(new ScanProgress(seen, f.Size, f.Path));
                if (await HashAsync(f.Path, limit, ct) is not { } hash) continue;
                if (!map.TryGetValue(hash, out var l)) map[hash] = l = [];
                l.Add(f);
            }
            return map.Where(m => m.Value.Count > 1).Select(m => (m.Key, m.Value)).ToList();
        }
    }

    public static async Task<string?> HashAsync(string path, long limit, CancellationToken ct)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 128 * 1024, FileOptions.SequentialScan | FileOptions.Asynchronous);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[128 * 1024];
            var left = limit;
            while (left > 0)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct);
                if (read == 0) break;
                sha.AppendData(buffer, 0, read);
                left -= read;
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
