using PcDoctor.Core.Cleanup;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Security;

namespace PcDoctor.Core.Tests;

public sealed class SecurityTests : TempDir
{
    private sealed class FakeSignatures(SignatureState state) : ISignatureVerifier { public SignatureInfo Verify(string path) => new(state); }

    private string Pe(string name)
    {
        var b = new byte[2048];
        b[0] = (byte)'M'; b[1] = (byte)'Z'; b[0x3C] = 0x80; b[0x80] = (byte)'P'; b[0x81] = (byte)'E'; b[0x84] = 0x64; b[0x85] = 0x86;
        var p = Path.Combine(Dir, name);
        File.WriteAllBytes(p, b);
        return p;
    }

    private static Task<FileInspection> Inspect(string path, SignatureState s = SignatureState.Valid) => new FileInspector(new FakeSignatures(s)).InspectAsync(path);

    [Fact]
    public async Task Detects_type_hash_and_double_extension()
    {
        var r = await Inspect(Pe("fatura.pdf.exe"));
        Assert.Equal("Windows programı (64 bit)", r.DetectedType);
        Assert.Equal(64, r.Sha256.Length);
        Assert.Contains(r.Signs, s => s is { Id: "double-ext", Severity: Severity.Critical });
    }

    [Fact]
    public async Task Detects_program_disguised_as_image() => Assert.Contains((await Inspect(Pe("tatil.jpg"))).Signs, s => s.Id == "mismatch");

    [Fact]
    public async Task Unsigned_is_only_information_not_an_accusation()
    {
        var r = await Inspect(Pe("arac.exe"), SignatureState.Unsigned);
        Assert.Equal(Severity.Information, r.Signs.Single(s => s.Id == "no-sig").Severity);
    }

    [Fact]
    public async Task Invalid_signature_is_critical() =>
        Assert.Contains((await Inspect(Pe("a.exe"), SignatureState.Invalid)).Signs, s => s.Id == "bad-sig");

    [Fact]
    public async Task Plain_text_is_clean_and_signature_not_applicable()
    {
        var p = Path.Combine(Dir, "not.txt");
        File.WriteAllText(p, "merhaba");
        var r = await Inspect(p);
        Assert.Equal(("Metin dosyası", SignatureState.NotApplicable), (r.DetectedType, r.Signature.State));
        Assert.Empty(r.Signs);
    }

    [Fact] public Task Missing_file_throws() => Assert.ThrowsAsync<FileNotFoundException>(() => Inspect(Path.Combine(Dir, "yok")));

    [Fact]
    public void Entropy_bounds()
    {
        Assert.Equal(0, FileInspector.Entropy(new long[256], 0));
        Assert.Equal(8, FileInspector.Entropy(Enumerable.Repeat(4L, 256).ToArray(), 1024), 3);
    }

    [Fact]
    public async Task Quarantine_roundtrip_restores_content_and_dates()
    {
        var f = Pe("supheli.exe");
        var original = File.ReadAllBytes(f);
        var date = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(f, date);
        var q = new QuarantineStore(Paths, new PathGuard([]));
        Assert.True((await q.AddAsync(f, "test")).Success);
        Assert.False(File.Exists(f));
        var stored = File.ReadAllBytes(Directory.GetFiles(Paths.Quarantine, "*.pcdq").Single());
        Assert.False(stored[0] == 'M' && stored[1] == 'Z'); // çalıştırılamaz
        var item = Assert.Single(q.List());
        Assert.True((await q.RestoreAsync(item.Id)).Success);
        Assert.Equal(original, File.ReadAllBytes(f));
        Assert.Equal(date, File.GetLastWriteTimeUtc(f));
        Assert.Empty(q.List());
    }

    [Fact]
    public async Task Quarantine_refuses_protected_files()
    {
        var f = Write("Windows/System32/onemli.dll");
        var r = await new QuarantineStore(Paths, new PathGuard([Path.Combine(Dir, "Windows")])).AddAsync(f, "x");
        Assert.False(r.Success);
        Assert.True(File.Exists(f));
    }

    [Fact]
    public async Task Restore_never_overwrites_and_detects_tampering()
    {
        var f = Pe("a.exe");
        var q = new QuarantineStore(Paths, new PathGuard([]));
        await q.AddAsync(f, "x");
        var id = q.List()[0].Id;
        File.WriteAllText(f, "yeni dosya");
        Assert.False((await q.RestoreAsync(id)).Success);
        Assert.Equal("yeni dosya", File.ReadAllText(f));
        File.Delete(f);
        var data = Directory.GetFiles(Paths.Quarantine, "*.pcdq").Single();
        var b = File.ReadAllBytes(data); b[10] ^= 0xFF; File.WriteAllBytes(data, b);
        Assert.False((await q.RestoreAsync(id)).Success);
        Assert.False(File.Exists(f));
    }

    [Theory]
    [InlineData("google.com", true)]
    [InlineData("8.8.8.8", true)]
    [InlineData("https://example.com/yol?x=1", true)]
    [InlineData("::1", true)]
    [InlineData("a & calc.exe", false)]
    [InlineData("-n 1000", false)]
    [InlineData("", false)]
    [InlineData("$(whoami)", false)]
    public void Host_validation(string input, bool ok) => Assert.Equal(ok, Validation.TryHost(input, out _));

    [Fact]
    public void Commands_are_split_without_a_shell()
    {
        Assert.Equal((@"C:\Program Files\A\u.exe", "/S"), Validation.SplitCommand("\"C:\\Program Files\\A\\u.exe\" /S"));
        Assert.Equal((@"C:\Program Files\A\u.exe", "/S x.exe"), Validation.SplitCommand(@"C:\Program Files\A\u.exe /S x.exe", p => p.EndsWith("u.exe")));
        Assert.Equal(("MsiExec.exe", "/X{GUID}"), Validation.SplitCommand("MsiExec.exe /X{GUID}", p => p == "MsiExec.exe"));
        Assert.Null(Validation.SplitCommand("  "));
        Assert.Null(Validation.SplitCommand("\"kapanmayan"));
    }

    [Fact]
    public void Tool_output_is_interpreted_in_both_languages_and_unknown_is_not_ok()
    {
        Assert.Equal(Severity.Normal, ToolOutput.InterpretSfc("W\0i\0n\0dows Resource Protection did not find any\r\n integrity violations.").Severity);
        Assert.Equal(Severity.Normal, ToolOutput.InterpretSfc("Windows Kaynak Koruması herhangi bir bütünlük ihlali bulamadı.").Severity);
        Assert.Equal(Severity.Critical, ToolOutput.InterpretSfc("found corrupt files but was unable to fix some of them").Severity);
        Assert.Equal(Severity.Information, ToolOutput.InterpretSfc("???").Severity);
        Assert.Equal(Severity.Warning, ToolOutput.InterpretDism("The component store is repairable.", 0).Severity);
        Assert.Equal(Severity.Warning, ToolOutput.InterpretDism("Error: 740", 740).Severity);
    }
}
