using System.Buffers.Binary;
using PcDoctor.Core.Cleanup;

namespace PcDoctor.Windows.Tests;

/// <summary>Donanım gerektirmeyen kural ve çözümleme testleri.</summary>
public sealed class RuleTests
{
    private static byte[] NvmeLog(byte warning, ushort kelvin, byte spare, byte used)
    {
        var b = new byte[512];
        b[0] = warning; BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(1), kelvin); b[3] = spare; b[5] = used;
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(48), 20_000_000); // 512 000 baytlık birimler
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(112), 900);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(128), 4321);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(144), 12);
        return b;
    }

    [Fact]
    public void Nvme_log_is_parsed_to_spec()
    {
        var s = DiskHealthService.ParseNvme(NvmeLog(0, 313, 100, 7))!;
        Assert.Equal((40.0, 7, 93, 100), (s.TemperatureC, s.PercentUsed, s.RemainingLife, s.AvailableSpare));
        Assert.Equal((4321L, 900L, 12L, 0L), (s.PowerOnHours, s.PowerCycles, s.UnsafeShutdowns, s.MediaErrors));
        Assert.Equal(10.24e12, s.BytesWritten);
        Assert.False(s.CriticalWarning);
    }

    [Fact] public void Empty_nvme_answer_is_not_a_healthy_disk() => Assert.Null(DiskHealthService.ParseNvme(new byte[512]));
    [Fact] public void Worn_out_disk_never_shows_negative_life() => Assert.Equal(0, DiskHealthService.ParseNvme(NvmeLog(1, 313, 5, 130))!.RemainingLife);

    [Theory]
    [InlineData(null, true)]
    [InlineData(new byte[] { 2, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 6, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 3, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 7, 0, 0, 0 }, false)]
    public void Startup_state_matches_task_manager(byte[]? value, bool enabled) => Assert.Equal(enabled, StartupService.IsEnabledValue(value));

    [Fact]
    public void Startup_value_roundtrip()
    {
        Assert.True(StartupService.IsEnabledValue(StartupService.BuildValue(true, DateTime.UtcNow)));
        var off = StartupService.BuildValue(false, DateTime.UtcNow);
        Assert.False(StartupService.IsEnabledValue(off));
        Assert.Equal(12, off.Length);
    }

    [Theory]
    [InlineData(500, 3, Severity.Critical)]
    [InlineData(500, 50, Severity.Warning)]
    [InlineData(500, 200, Severity.Normal)]
    public void Disk_space_thresholds(long totalGb, long freeGb, Severity expected) =>
        Assert.Equal(expected, DiagnosticsService.SpaceFinding(new VolumeInfo("C:", "x", "NTFS", totalGb << 30, freeGb << 30)).Severity);

    private static DefenderStatus Defender(bool on, int signatureAgeDays = 0) => new(true, on, on, on, on, on, true, DateTime.Now.AddDays(-signatureAgeDays), "1", DateTime.Now, null, "Normal", null);
    private static readonly SecurityService.Configuration Good = new(1, 1, false);
    private static readonly (string, bool?)[] FirewallOn = [("Etki alanı", true), ("Özel ağ", true), ("Ortak ağ", true)];

    [Fact] public void Healthy_security_has_no_warning() => Assert.DoesNotContain(SecurityService.BuildChecks(Defender(true), [], FirewallOn, Good), c => c.Severity >= Severity.Warning);
    [Fact] public void Defender_off_without_other_antivirus_is_critical() => Assert.Contains(SecurityService.BuildChecks(Defender(false), [], FirewallOn, Good), c => c.Severity == Severity.Critical);
    [Fact] public void Defender_off_is_fine_when_another_antivirus_is_active() => Assert.DoesNotContain(SecurityService.BuildChecks(Defender(false), ["Kaspersky"], FirewallOn, Good), c => c.Severity >= Severity.Warning);
    [Fact] public void Old_signatures_and_open_firewall_and_uac_are_reported()
    {
        var c = SecurityService.BuildChecks(Defender(true, 20), [], [("Ortak ağ", false)], new(0, 0, true));
        Assert.Equal(3, c.Count(x => x.Severity == Severity.Critical));
        Assert.Contains(c, x => x.Title == "Bekleyen güncelleme");
    }
    [Fact] public void Unreadable_defender_is_not_reported_as_safe_or_broken()
    {
        var d = new DefenderStatus(false, null, null, null, null, null, null, null, null, null, null, null, "x");
        Assert.Equal(Severity.Information, SecurityService.BuildChecks(d, [], [], Good)[0].Severity);
    }

    [Fact]
    public void Scan_exit_codes()
    {
        Assert.Equal(Severity.Normal, SecurityService.InterpretScan(new(0, "")).Item1);
        Assert.Equal(Severity.Critical, SecurityService.InterpretScan(new(2, "found 1 threats")).Item1);
        Assert.Equal(Severity.Warning, SecurityService.InterpretScan(new(2, "hr = 0x80508023")).Item1);
        Assert.Equal(Severity.Warning, SecurityService.InterpretScan(new(-1, "", StartError: "x")).Item1);
    }

    [Fact]
    public void Event_rules()
    {
        static EventGroup E(string p, int id, int n) => new(p, id, n, DateTime.Now, "", false);
        Assert.Equal(Severity.Normal, Assert.Single(DiagnosticsService.EventFindings([])).Severity);
        Assert.Equal(Severity.Normal, Assert.Single(DiagnosticsService.EventFindings([E("Service Control Manager", 7000, 5)])).Severity);
        Assert.Equal(Severity.Critical, Assert.Single(DiagnosticsService.EventFindings([E("disk", 7, 2)])).Severity);
        Assert.Equal(Severity.Warning, Assert.Single(DiagnosticsService.EventFindings([E("Microsoft-Windows-Kernel-Power", 41, 1)])).Severity);
    }

    [Fact]
    public void Device_codes()
    {
        Assert.Equal(Severity.Normal, DriverService.Describe(0).Severity);
        Assert.Equal(Severity.Critical, DriverService.Describe(28).Severity);
        Assert.Equal(Severity.Information, DriverService.Describe(22).Severity);
        Assert.Contains("999", DriverService.Describe(999).Text);
    }

    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Oyun\oyun.exe", true)]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", false)]
    [InlineData(null, false)]
    public void Game_library_paths(string? path, bool game) => Assert.Equal(game, GameDetector.IsInGameLibrary(path));

    [Fact]
    public void Cleanup_catalog_never_points_at_personal_or_system_folders()
    {
        var forbidden = new[] { Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles }
            .Select(Environment.GetFolderPath).Where(p => p.Length > 0).ToList();
        foreach (var c in CleanupCatalog.Build(24))
        {
            Assert.NotEmpty(c.Reason);
            foreach (var root in c.Roots)
            {
                Assert.True(Path.IsPathFullyQualified(root), root);
                Assert.DoesNotContain(forbidden, f => string.Equals(f, root, StringComparison.OrdinalIgnoreCase) || PathGuard.IsInside(f, root));
            }
        }
        Assert.All(CleanupCatalog.Build(24).Where(c => c.AllowAutomatic), c => Assert.False(c.RequiresAdmin));
        Assert.DoesNotContain(CleanupCatalog.Build(24), c => c.AllowAutomatic && c.Id.StartsWith("browser", StringComparison.Ordinal));
    }

    [Fact]
    public void Guards_protect_windows_and_programs()
    {
        var kernel = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        Assert.True(CleanupCatalog.Guard.IsProtected(kernel));
        Assert.True(CleanupCatalog.SystemGuard.IsProtected(kernel));
        Assert.NotNull(RecycleBin.Send(kernel));
        Assert.True(File.Exists(kernel));
    }
}
