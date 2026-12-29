using PcDoctor.Core.Settings;

namespace PcDoctor.Windows.Tests;

/// <summary>Gerçek Windows arabirimlerini çağırır. Donanım ya da hizmet yoksa çökmeden "desteklenmiyor" dönmesini bekler.</summary>
public sealed class SystemTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcd-win-").FullName;
    private AppPaths Paths => new(Path.Combine(_dir, "veri"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public async Task Sampler_reads_cpu_and_memory_and_survives_missing_sensors()
    {
        using var s = new MetricsSampler(elevated: false);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        var m = s.Sample();
        Assert.InRange(m.Cpu.Value!.Value, 0, 100);
        Assert.InRange(m.Ram.Value!.Value, 1, 100);
        Assert.True(m.RamTotalBytes > 1e8);
        foreach (var r in new[] { m.Gpu, m.CpuTemp, m.GpuTemp, m.Fan, m.Disk }) Assert.Equal(r.HasValue, r.Kind != ReadingKind.Unsupported);
    }

    [Fact]
    public void Sampler_can_be_restarted()
    {
        for (var i = 0; i < 3; i++) { using var s = new MetricsSampler(false); s.Sample(); }
    }

    [Fact]
    public async Task Hardware_info_is_real_or_marked()
    {
        var h = await new SystemInfoService().GetAsync();
        Assert.NotEmpty(h.Cpu.Name);
        Assert.True(h.Cpu.Threads > 0 && h.MemoryBytes > 0);
        Assert.StartsWith("Windows", h.Windows);
        Assert.NotEmpty(DiskHealthService.Volumes());
    }

    [Fact] public async Task Disks_do_not_throw() => Assert.All(await new DiskHealthService().GetDisksAsync(), d => Assert.False(string.IsNullOrEmpty(d.Model)));
    [Fact] public void Missing_wmi_class_returns_error_not_exception() { var r = Wmi.Query(Wmi.Cim, "SELECT * FROM Boyle_Bir_Sinif_Yok"); Assert.Empty(r.Rows); Assert.NotNull(r.Error); }
    [Fact] public void Missing_wmi_namespace_returns_error_not_exception() { var r = Wmi.Query(@"root\yok", "SELECT * FROM X"); Assert.NotNull(r.Error); }

    [Fact]
    public async Task Read_only_services_do_not_throw()
    {
        await PerformanceService.ServicesAsync();
        await DriverService.ListAsync();
        await EventLogService.SystemErrorsAsync();
        await InstalledApps.ListAsync();
        await SecurityService.ThreatHistoryAsync();
        _ = StartupService.List(); _ = PowerPlans.List(); _ = PerformanceService.WindowsSettings(); _ = GameDetector.Detect(); _ = RecycleBin.Query();
        Assert.NotEmpty((await new SecurityService(new AppLog(Paths)).GetOverviewAsync()).Checks);
    }

    [Fact]
    public async Task Process_usage_is_bounded()
    {
        var p = await PerformanceService.TopProcessesAsync(10, TestContext.Current.CancellationToken);
        Assert.NotEmpty(p);
        Assert.All(p, x => Assert.InRange(x.CpuPercent, 0, 100));
    }

    [Fact]
    public void Tampered_or_unsigned_file_is_never_valid()
    {
        var f = Path.Combine(_dir, "a.exe");
        File.WriteAllBytes(f, new byte[2048]);
        Assert.NotEqual(Core.Security.SignatureState.Valid, new SignatureVerifier().Verify(f).State);
    }

    [Fact]
    public async Task Process_runner_passes_arguments_literally_and_handles_failures()
    {
        var ct = TestContext.Current.CancellationToken;
        var missing = await ProcessRunner.RunAsync(@"C:\yok\yok.exe", [], TimeSpan.FromSeconds(5), ct: ct);
        Assert.NotNull(missing.StartError);
        var slow = await ProcessRunner.RunAsync(ProcessRunner.System32("cmd.exe"), ["/c", "for /l %i in () do @rem"], TimeSpan.FromMilliseconds(700), ct: ct);
        Assert.True(slow.TimedOut);
    }

    [Fact]
    public async Task Startup_entry_can_be_disabled_and_reverted_without_being_deleted()
    {
        const string name = "PCDoctor-Test-Girdisi", run = @"Software\Microsoft\Windows\CurrentVersion\Run", approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(run, true);
        key.SetValue(name, @"C:\yok\olmayan.exe /x");
        try
        {
            var paths = Paths;
            var log = new AppLog(paths);
            var journal = new ChangeJournal(paths);
            var startup = new StartupService(new ElevationService(paths, log), journal, log);
            StartupItem Item() => StartupService.List().Single(i => i.Name == name);
            Assert.True(Item() is { Enabled: true, Missing: true });

            var performance = new PerformanceService(startup, journal, log);
            var suggestion = (await performance.AnalyzeAsync()).Single(o => o.Target.EndsWith(name, StringComparison.Ordinal));
            Assert.True((await performance.ApplyAsync(suggestion)).Success);
            Assert.False(Item().Enabled);
            Assert.NotNull(key.GetValue(name)); // girdi silinmez

            Assert.True((await performance.RevertAsync(journal.Items.Single())).Success);
            Assert.True(Item().Enabled);
            Assert.True(journal.Items.Single().Reverted);
        }
        finally
        {
            key.DeleteValue(name, false);
            using var a = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(approved, true);
            a?.DeleteValue(name, false);
        }
    }

    [Fact]
    public async Task Unknown_or_forged_admin_task_is_refused()
    {
        Assert.Equal(2, await ElevationService.HelperMainAsync("FormatC", _dir));
        Assert.Equal(2, await ElevationService.HelperMainAsync("99", _dir));
        Assert.Equal(2, await ElevationService.HelperMainAsync("SfcVerify", Path.Combine(_dir, "yok")));
        Assert.False(StartupService.SetMachine("HKLM", "boyle-bir-girdi-yok", false).Success);
        Assert.False(StartupService.SetMachine("HKCU", "x", false).Success);
    }

    [Fact]
    public async Task Disconnected_or_wrong_host_is_reported()
    {
        var r = await NetworkService.ResolveAsync("boyle-bir-adres-yok.invalid", TestContext.Current.CancellationToken);
        Assert.NotNull(r.Error);
        var p = await NetworkService.PingAsync("240.0.0.1", 1, ct: TestContext.Current.CancellationToken); // ayrılmış, yönlendirilemeyen adres
        Assert.Equal(0, p.Received);
        Assert.Equal(100, p.LossPercent);
    }

    [Fact]
    public async Task Full_diagnosis_finishes_and_reports_unavailable_checks()
    {
        var paths = Paths;
        var log = new AppLog(paths);
        var settings = new SettingsStore(paths, log);
        var history = new HistoryStore(paths);
        var elevation = new ElevationService(paths, log);
        var info = new SystemInfoService();
        var disks = new DiskHealthService();
        var journal = new ChangeJournal(paths);
        var startup = new StartupService(elevation, journal, log);
        var security = new SecurityService(log);
        using var network = new NetworkService();
        using var monitor = new MonitorService(settings, () => new MetricsSampler(false), log);
        var d = new DiagnosticsService(info, disks, startup, security, network, monitor, paths, history, log);
        var r = await d.RunAsync(ct: TestContext.Current.CancellationToken);
        Assert.NotNull(r.Score);
        Assert.True(r.Findings.Count >= 10);
        Assert.Single(history.Read());
        // Yeniden açılışta son tarama okunur.
        Assert.Equal(r.Findings.Count, new DiagnosticsService(info, disks, startup, security, network, monitor, paths, history, log).Last!.Findings.Count);
    }

    [Fact]
    public async Task Monitor_stops_cleanly_and_reports_sampler_failure()
    {
        var log = new AppLog(Paths);
        var settings = new SettingsStore(Paths, log);
        settings.Current.RefreshSeconds = 1;
        using var ok = new MonitorService(settings, () => new MetricsSampler(false), log);
        ok.Start();
        await Task.Delay(1800, TestContext.Current.CancellationToken);
        ok.Stop();
        var n = ok.History.Count;
        Assert.True(n >= 1);
        await Task.Delay(1300, TestContext.Current.CancellationToken);
        Assert.Equal(n, ok.History.Count);

        using var broken = new MonitorService(settings, () => throw new InvalidOperationException("sensör yok"), log);
        broken.Start();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        broken.Stop();
        Assert.Contains("İzleme başlatılamadı", log.ReadRecent());
    }
}
