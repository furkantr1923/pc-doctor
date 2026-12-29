using PcDoctor.Core.Cleanup;

namespace PcDoctor.Core.Tests;

public sealed class CleanupTests : TempDir
{
    private readonly CleanupEngine _engine = new();
    private string Temp => Path.Combine(Dir, "Temp");
    private CleanupCategory Category(string pattern = "*", bool recursive = true) =>
        new("t", "Test", "", "", [Temp], TimeSpan.FromHours(24), Pattern: pattern, Recursive: recursive);

    [Fact]
    public void Scan_lists_old_files_and_keeps_recent_ones()
    {
        Write("Temp/eski.tmp", 500);
        Write("Temp/alt/eski2.tmp", 300);
        Write("Temp/yeni.tmp", 900, ageDays: 0);
        var p = _engine.Scan(Category());
        Assert.Equal(2, p.Items.Count);
        Assert.Equal(800, p.TotalBytes);
    }

    [Fact]
    public void Scan_deletes_nothing()
    {
        var f = Write("Temp/a.tmp");
        _engine.Scan(Category());
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Delete_removes_listed_files_and_empty_subfolders_but_never_the_root()
    {
        Write("Temp/alt/derin/a.tmp", 100);
        var keep = Write("Belgeler/tez.docx");
        var r = _engine.Delete(_engine.Scan(Category()));
        Assert.Equal((1, 100L, 0), (r.Deleted, r.FreedBytes, r.Skipped));
        Assert.False(Directory.Exists(Path.Combine(Temp, "alt")));
        Assert.True(Directory.Exists(Temp));
        Assert.True(File.Exists(keep));
    }

    [Fact]
    public void Delete_refuses_items_outside_the_allowed_root()
    {
        Write("Temp/a.tmp");
        var victim = Write("Belgeler/onemli.docx");
        var info = new FileInfo(victim);
        var forged = new CleanupPreview(Category(), [new CleanupItem(victim, Temp, info.Length, info.LastWriteTime)], 0);
        var r = _engine.Delete(forged);
        Assert.Equal(1, r.Skipped);
        Assert.True(File.Exists(victim));
    }

    [Fact]
    public void Delete_refuses_root_that_is_not_in_the_category()
    {
        var victim = Write("Belgeler/onemli.docx");
        var info = new FileInfo(victim);
        var forged = new CleanupPreview(Category(), [new CleanupItem(victim, Path.Combine(Dir, "Belgeler"), info.Length, info.LastWriteTime)], 0);
        Assert.Equal(1, _engine.Delete(forged).Skipped);
        Assert.True(File.Exists(victim));
    }

    [Fact]
    public void Delete_skips_files_changed_after_the_preview()
    {
        var f = Write("Temp/a.tmp");
        var p = _engine.Scan(Category());
        File.AppendAllText(f, "kullanıcı yeni veri yazdı");
        Assert.Equal(1, _engine.Delete(p).Skipped);
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Links_are_not_followed()
    {
        var victim = Write("Belgeler/onemli.docx");
        Directory.CreateDirectory(Temp);
        try { Directory.CreateSymbolicLink(Path.Combine(Temp, "tuzak"), Path.Combine(Dir, "Belgeler")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Assert.Skip("Bağlantı oluşturma izni yok"); }
        Assert.Empty(_engine.Scan(Category()).Items);
        var info = new FileInfo(victim);
        var forged = new CleanupPreview(Category(), [new CleanupItem(Path.Combine(Temp, "tuzak", "onemli.docx"), Temp, info.Length, info.LastWriteTime)], 0);
        Assert.Equal(1, _engine.Delete(forged).Skipped);
        Assert.True(File.Exists(victim));
    }

    [Fact]
    public void Locked_files_are_skipped_not_fatal()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Dosya kilidi yalnızca Windows'ta silmeyi engeller");
        var locked = Write("Temp/kilitli.tmp");
        Write("Temp/serbest.tmp");
        var p = _engine.Scan(Category());
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = _engine.Delete(p);
            Assert.Equal((1, 1), (r.Deleted, r.Skipped));
        }
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void Read_only_files_are_skipped()
    {
        var f = Write("Temp/a.tmp");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        Assert.Equal(1, _engine.Delete(_engine.Scan(Category())).Skipped);
        File.SetAttributes(f, FileAttributes.Normal);
    }

    [Fact]
    public void Pattern_and_non_recursive_are_respected()
    {
        Write("Temp/thumbcache_96.db");
        Write("Temp/onemli.db");
        Write("Temp/alt/thumbcache_1.db");
        Assert.Single(_engine.Scan(Category("thumbcache_*.db", recursive: false)).Items);
    }

    [Fact]
    public void Missing_root_gives_empty_preview() => Assert.Empty(_engine.Scan(Category()).Items);

    [Fact]
    public void Cancelled_delete_stops_early()
    {
        var f = Write("Temp/a.tmp");
        var r = _engine.Delete(_engine.Scan(Category()), ct: new CancellationToken(true));
        Assert.True(r.Cancelled);
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void IsInside_is_not_fooled_by_prefix_or_dotdot()
    {
        Assert.True(PathGuard.IsInside(Path.Combine(Temp, "a.txt"), Temp));
        Assert.False(PathGuard.IsInside(Temp + "2" + Path.DirectorySeparatorChar + "a.txt", Temp));
        Assert.False(PathGuard.IsInside(Path.Combine(Temp, "..", "Belgeler", "a.txt"), Temp));
        Assert.False(PathGuard.IsInside(Temp, Temp));
    }

    [Fact]
    public void Guard_protects_system_folders_drive_root_and_boot_files()
    {
        var root = Path.GetPathRoot(Dir)!;
        var guard = new PathGuard([Path.Combine(root, "Windows"), Path.Combine(root, "Program Files")]);
        Assert.True(guard.IsProtected(root));
        Assert.True(guard.IsProtected(Path.Combine(root, "Windows", "System32", "kernel32.dll")));
        Assert.True(guard.IsProtected(Path.Combine(root, "windows")));
        Assert.True(guard.IsProtected(Path.Combine(root, "pagefile.sys")));
        Assert.True(guard.IsProtected(Path.Combine(root, "System Volume Information", "x")));
        Assert.False(guard.IsProtected(Path.Combine(root, "Users", "furkan", "Downloads", "a.zip")));
        Assert.False(guard.IsProtected(Path.Combine(root, "Windows Yedek", "a.zip")));
    }
}
