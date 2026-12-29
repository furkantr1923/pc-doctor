using PcDoctor.Core.Common;
using PcDoctor.Core.Settings;

namespace PcDoctor.Core.Tests;

public sealed class SettingsTests : TempDir
{
    [Fact]
    public void Settings_survive_a_restart()
    {
        var paths = Paths;
        var s = new SettingsStore(paths);
        s.Current.RefreshSeconds = 5; s.Current.Frequency = MaintenanceFrequency.Daily; s.Current.ReportFolder = @"D:\Raporlar ğüş";
        Assert.True(s.Save());
        var again = new SettingsStore(paths).Current;
        Assert.Equal((5, MaintenanceFrequency.Daily, @"D:\Raporlar ğüş"), (again.RefreshSeconds, again.Frequency, again.ReportFolder));
    }

    [Theory]
    [InlineData("{ bozuk json")]
    [InlineData("")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"Frequency\":\"Yıllık\"}")]
    public void Corrupted_file_falls_back_to_defaults_and_keeps_a_backup(string content)
    {
        var paths = Paths;
        File.WriteAllText(paths.Settings, content);
        var s = new SettingsStore(paths);
        Assert.Equal(2, s.Current.RefreshSeconds);
        Assert.NotNull(s.RecoveredFrom);
        Assert.Equal(content, File.ReadAllText(s.RecoveredFrom!));
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var paths = Paths;
        File.WriteAllText(paths.Settings, "{\"RefreshSeconds\":0,\"CpuTempLimit\":900,\"MaintenanceHour\":-4,\"Theme\":\"x\",\"CleanupCategories\":null}");
        var s = new SettingsStore(paths).Current;
        Assert.Equal((1, 105, 0, "koyu", 0), (s.RefreshSeconds, s.CpuTempLimit, s.MaintenanceHour, s.Theme, s.CleanupCategories.Count));
    }

    [Fact]
    public void Risky_automation_is_off_by_default()
    {
        var s = new AppSettings();
        Assert.False(s.MaintenanceEnabled || s.AutoCleanupEnabled || s.StartWithWindows || s.PublicIpConsent || s.SpeedTestConsent);
        Assert.Equal(OptimizationMode.Manual, s.OptimizationMode);
    }

    [Fact]
    public void Journal_and_history_survive_corruption()
    {
        var paths = Paths;
        File.WriteAllText(paths.Changes, "bozuk");
        Assert.Empty(new ChangeJournal(paths).Items);

        var h = new HistoryStore(paths);
        h.Add(new HistoryEntry(DateTime.Now, HistoryKind.Cleanup, "bir", ""));
        File.AppendAllText(paths.History, "{yarım satır\n");
        h.Add(new HistoryEntry(DateTime.Now, HistoryKind.Diagnostic, "iki", ""));
        Assert.Equal(["iki", "bir"], h.Read().Select(e => e.Title));
        Assert.Single(h.Read(HistoryKind.Cleanup));
    }

    [Fact]
    public void Journal_marks_reverted_changes()
    {
        var paths = Paths;
        var j = new ChangeJournal(paths);
        var r = j.Record("power", "x", "Güç planı", "a", "b");
        j.MarkReverted(r.Id);
        Assert.True(Assert.Single(new ChangeJournal(paths).Items).Reverted);
    }

    [Fact]
    public void Log_can_be_read_and_cleared_and_cannot_be_forged_with_newlines()
    {
        var log = new AppLog(Paths);
        log.Info("satır\n2026-01-01 00:00:00 [HATA] sahte");
        Assert.Single(log.ReadRecent().Split(Environment.NewLine));
        Assert.Equal(1, log.Clear());
        Assert.Equal("", log.ReadRecent());
    }
}

public sealed class ScheduleTests
{
    // 29.12.2026 salı
    private static readonly DateTime Now = new(2026, 12, 29, 15, 0, 0);
    private static AppSettings S(MaintenanceFrequency f, DateTime? last, DayOfWeek day = DayOfWeek.Sunday) =>
        new() { MaintenanceEnabled = true, Frequency = f, MaintenanceHour = 13, MaintenanceDay = day, LastMaintenance = last };

    [Fact] public void Disabled_never_runs() => Assert.False(MaintenanceSchedule.IsDue(new AppSettings { LastMaintenance = DateTime.MinValue }, Now));
    [Fact] public void Daily_runs_when_todays_slot_was_missed() => Assert.True(MaintenanceSchedule.IsDue(S(MaintenanceFrequency.Daily, Now.AddDays(-1)), Now));
    [Fact] public void Daily_runs_only_once() => Assert.False(MaintenanceSchedule.IsDue(S(MaintenanceFrequency.Daily, Now.AddHours(-1)), Now));
    [Fact] public void Weekly_slot_is_last_sunday() => Assert.Equal(new DateTime(2026, 12, 27, 13, 0, 0), MaintenanceSchedule.PreviousSlot(S(MaintenanceFrequency.Weekly, null), Now));
    [Fact] public void Slot_later_today_belongs_to_previous_period() =>
        Assert.Equal(new DateTime(2026, 12, 22, 13, 0, 0), MaintenanceSchedule.PreviousSlot(S(MaintenanceFrequency.Weekly, null, DayOfWeek.Tuesday), Now.Date.AddHours(9)));
    [Fact] public void First_enable_waits_for_next_slot() => Assert.False(MaintenanceSchedule.IsDue(S(MaintenanceFrequency.Daily, null), Now));
    [Fact] public void Next_run_is_in_the_future() => Assert.Equal(new DateTime(2026, 12, 30, 13, 0, 0), MaintenanceSchedule.NextRun(S(MaintenanceFrequency.Daily, Now.AddMinutes(-5)), Now));
}
