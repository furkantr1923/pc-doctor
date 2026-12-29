using PcDoctor.Core.Storage;

namespace PcDoctor.Core.Tests;

public sealed class StorageTests : TempDir
{
    [Fact]
    public void Analyze_totals_folders_types_and_old_files()
    {
        Write("k/a/film.mkv", 5000, ageDays: 500);
        Write("k/a/b/foto.jpg", 2000);
        Write("k/not.txt", 10);
        var r = new StorageAnalyzer().Analyze(Path.Combine(Dir, "k"), oldFileMinSize: 1000);
        Assert.Equal((7010L, 3), (r.TotalBytes, r.FileCount));
        Assert.Equal("film.mkv", r.LargeFiles[0].Name);
        Assert.Equal((7000L, 2), (r.LargeFolders[0].Size, r.LargeFolders[0].FileCount));
        Assert.Equal("Video", r.Types[0].Name);
        Assert.Single(r.OldFiles);
    }

    [Fact]
    public void Analyze_keeps_only_top_n()
    {
        for (var i = 1; i <= 30; i++) Write($"k/{i}.bin", i * 10);
        var r = new StorageAnalyzer().Analyze(Path.Combine(Dir, "k"), top: 5);
        Assert.Equal([300, 290, 280, 270, 260], r.LargeFiles.Select(f => f.Size));
    }

    [Fact]
    public void Analyze_handles_very_deep_and_wide_folders()
    {
        var path = Path.Combine(Dir, "d");
        for (var i = 0; i < 60; i++) path = Path.Combine(path, "k");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "x.txt"), "abc");
        for (var i = 0; i < 3000; i++) File.WriteAllText(Path.Combine(Dir, "d", $"f{i}.txt"), "1");
        var r = new StorageAnalyzer().Analyze(Path.Combine(Dir, "d"));
        Assert.Equal((3001, 3003L), (r.FileCount, r.TotalBytes));
    }

    [Fact]
    public void Analyze_can_be_cancelled() =>
        Assert.Throws<OperationCanceledException>(() => new StorageAnalyzer().Analyze(Dir, ct: new CancellationToken(true)));

    [Fact]
    public async Task Duplicates_need_identical_content_not_just_size_or_name()
    {
        Write("k/a.bin", 200_000, fill: 7);
        Write("k/kopya/b.bin", 200_000, fill: 7);
        Write("k/ayni-boyut.bin", 200_000, fill: 8);
        var tail = Write("k/son-bayt-farkli.bin", 200_000, fill: 7);
        var bytes = File.ReadAllBytes(tail); bytes[^1] = 9; File.WriteAllBytes(tail, bytes);
        var groups = await new StorageAnalyzer().FindDuplicatesAsync(Path.Combine(Dir, "k"), minSize: 1000);
        var g = Assert.Single(groups);
        Assert.Equal(2, g.Files.Count);
        Assert.Equal(200_000, g.WastedBytes);
        Assert.DoesNotContain(g.Files, f => f.Name.Contains("farkli"));
    }

    [Theory]
    [InlineData("a.MP4", "Video")]
    [InlineData("a.pak", "Oyun ve paket verisi")]
    [InlineData("a", "Diğer")]
    public void File_groups(string name, string group) => Assert.Equal(group, FileTypes.GroupOf(name));
}
