using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Automation;
using PcMaintenanceStudio.Core.Storage;

namespace PcMaintenanceStudio.Tests;

public sealed class AutomationTests : IDisposable
{
    private readonly TempFixture _fx = new();
    private readonly string _oldData = AppPaths.DataRoot;

    public AutomationTests() => AppPaths.DataRoot = _fx.Dir("appdata");

    public void Dispose()
    {
        AppPaths.DataRoot = _oldData;
        _fx.Dispose();
    }

    private AppSettings Enabled(string root) => new()
    {
        ScheduleEnabled = true, ScheduleRoot = root, SnapshotsToKeep = 2, AlertFolderGrowthMB = 1, AlertDriveGrowthMB = 0, AlertSuppressDays = 7,
    };

    [Fact]
    public void Scheduling_and_alerts_are_off_by_default()
    {
        var s = new AppSettings();
        Assert.False(s.ScheduleEnabled);
        Assert.Equal("Weekly", s.ScheduleFrequency);
    }

    [Fact]
    public void A_disabled_schedule_never_scans()
    {
        var root = _fx.Dir("tree");
        bool scanned = false;
        var r = ScheduledSnapshotRunner.Run(new AppSettings { ScheduleEnabled = false, ScheduleRoot = root }, CancellationToken.None,
            (p, ct) => { scanned = true; return StorageScanner.Scan(p, null, ct); });
        Assert.Equal("SkippedDisabled", r.Result);
        Assert.False(scanned);
        Assert.Empty(SnapshotStore.List());
        Assert.Equal("SkippedDisabled", ScheduledSnapshotRunner.Log().First().Result);
    }

    [Fact]
    public void A_run_is_skipped_while_another_scan_holds_the_lock()
    {
        var root = _fx.Dir("tree");
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            var m = ScheduledSnapshotRunner.TryLock()!;
            held.Set();
            release.Wait();
            m.ReleaseMutex();
            m.Dispose();
        });
        holder.Start();
        held.Wait();
        try
        {
            var r = ScheduledSnapshotRunner.Run(Enabled(root), CancellationToken.None);
            Assert.Equal("SkippedOverlap", r.Result);
            Assert.Empty(SnapshotStore.List());
        }
        finally
        {
            release.Set();
            holder.Join();
        }
        Assert.Equal("Completed", ScheduledSnapshotRunner.Run(Enabled(root), CancellationToken.None).Result);   // free again
    }

    [Fact]
    public void Scheduled_runs_save_snapshots_alert_on_growth_suppress_repeats_and_keep_retention()
    {
        const int MB = 1024 * 1024;
        var root = _fx.Dir("tree");
        _fx.File(@"tree\Downloads\a.bin", 2 * MB);
        var s = Enabled(root);
        var t = DateTime.UtcNow;

        var r1 = ScheduledSnapshotRunner.Run(s, CancellationToken.None);
        Assert.Equal("Completed", r1.Result);
        Assert.Equal(0, r1.Alerts);

        _fx.File(@"tree\Downloads\b.bin", 3 * MB);                                // +3 MB ≥ 1 MB threshold
        var r2 = ScheduledSnapshotRunner.Run(s, CancellationToken.None);
        Assert.Equal(1, r2.Alerts);
        var alert = Assert.Single(AlertStore.Active());
        Assert.EndsWith(@"tree\Downloads", alert.Path);
        Assert.Equal(3L * MB, alert.Growth);

        _fx.File(@"tree\Downloads\c.bin", 1 * MB + 4096);                         // grows again, but under twice the threshold
        var r3 = ScheduledSnapshotRunner.Run(s, CancellationToken.None);
        Assert.Equal(0, r3.Alerts);
        Assert.Equal(1, r3.AlertsSuppressed);

        _fx.File(@"tree\Downloads\d.bin", 4 * MB);                                // a big jump alerts again
        Assert.Equal(1, ScheduledSnapshotRunner.Run(s, CancellationToken.None).Alerts);

        Assert.Equal(2, SnapshotStore.List().Count);                              // retention keeps 2
        Assert.All(SnapshotStore.List(), x => Assert.Equal("scheduled", x.Origin));
        AlertStore.Dismiss(alert.Id);
        Assert.Single(AlertStore.Active());
        Assert.True(ScheduledSnapshotRunner.Log().Count >= 4);
        Assert.True(ScheduledSnapshotRunner.Log().All(l => l.StartedUtc >= t.AddMinutes(-1)));
    }

    private sealed class FakeScheduler : ITaskScheduler
    {
        public List<string> Calls { get; } = new();
        public bool Exists(string taskName) => Calls.Contains("create " + taskName);
        public (bool Ok, string Message) Create(string taskName, string command, string frequency, string time) { Calls.Add("create " + taskName); Calls.Add($"{command}|{frequency}|{time}"); return (true, ""); }
        public (bool Ok, string Message) Delete(string taskName) { Calls.Add("delete " + taskName); return (true, ""); }
    }

    [Fact]
    public void Turning_the_schedule_on_and_off_creates_and_removes_the_task()
    {
        var fake = new FakeScheduler();
        var s = new AppSettings { ScheduleEnabled = true, ScheduleFrequency = "Daily", ScheduleTime = "09:15" };
        SnapshotSchedule.Apply(s, fake, @"C:\Apps\PCMaintenanceStudio.exe");
        Assert.Contains("\"C:\\Apps\\PCMaintenanceStudio.exe\" --scheduled-snapshot|Daily|09:15", fake.Calls);
        s.ScheduleEnabled = false;
        SnapshotSchedule.Apply(s, fake, @"C:\Apps\PCMaintenanceStudio.exe");
        Assert.Equal("delete " + SnapshotSchedule.TaskName, fake.Calls[^1]);
    }

    /// <summary>The real Windows Task Scheduler, with a uniquely named test task that is always removed.</summary>
    [Fact]
    public void Windows_task_is_created_for_the_user_and_removed_when_turned_off()
    {
        var scheduler = new SchtasksScheduler();
        var name = @"PC Maintenance Studio Tests\Snapshot " + Guid.NewGuid().ToString("N")[..8];
        var s = new AppSettings { ScheduleEnabled = true, ScheduleFrequency = "Weekly", ScheduleTime = "03:00" };
        try
        {
            var (ok, message) = SnapshotSchedule.Apply(s, scheduler, Path.Combine(Path.GetTempPath(), "never-run.exe"), name);
            Assert.True(ok, message);
            Assert.True(scheduler.Exists(name));
            s.ScheduleEnabled = false;
            Assert.True(SnapshotSchedule.Apply(s, scheduler, "unused", name).Ok);
            Assert.False(scheduler.Exists(name));
        }
        finally { scheduler.Delete(name); }
    }

    [Fact]
    public void Before_and_after_report_encodes_paths_and_states_the_unaccounted_part()
    {
        var older = new StorageSnapshot { Id = "a", CreatedUtc = DateTime.UtcNow.AddDays(-7), RootPath = @"C:\", WholeDrive = true, Complete = true, VolumeSerial = 1, VolumeTotal = 1000, VolumeFree = 600, ScannedAllocated = 300,
            FolderSizes = { new(@"C:\x<script>", 100, 100, 1) } };
        var newer = new StorageSnapshot { Id = "b", CreatedUtc = DateTime.UtcNow, RootPath = @"C:\", WholeDrive = true, Complete = true, VolumeSerial = 1, VolumeTotal = 1000, VolumeFree = 500, ScannedAllocated = 380,
            FolderSizes = { new(@"C:\x<script>", 180, 180, 2) } };
        var html = BeforeAfterReport.Html(SnapshotComparison.Compare(older, newer));
        Assert.Contains("C:\\x&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("Not accounted for", html);
        Assert.Contains("+20 bytes", html);
    }

    [Fact]
    public void Diagnostic_text_replaces_personal_details()
    {
        var text = @"Error at C:\Users\jane.doe\AppData\Local\Temp\x.tmp on DESK-42 for jane.doe (jane.doe@example.com) S-1-5-21-111-222-333-1001; also D:\Users\bob\file";
        var r = Redactor.Redact(text, "jane.doe", "DESK-42", @"C:\Users\jane.doe");
        Assert.DoesNotContain("jane", r);
        Assert.DoesNotContain("DESK-42", r);
        Assert.DoesNotContain("example.com", r);
        Assert.DoesNotContain("S-1-5-21", r);
        Assert.DoesNotContain("bob", r);
        Assert.Contains(@"%USERPROFILE%\AppData\Local\Temp\x.tmp", r);
    }

    [Fact]
    public void Diagnostic_report_is_redacted_and_has_no_values_from_settings_paths()
    {
        File.WriteAllText(Path.Combine(AppPaths.DataRoot, "errors.log"),
            $"boom in {Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}\\secret.txt on {Environment.MachineName}");
        var text = DiagnosticReport.Text(DiagnosticReport.Build());
        Assert.Contains("== Error log", text);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text, StringComparison.OrdinalIgnoreCase);
        if (Environment.MachineName.Length >= 3) Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("%USERPROFILE%\\secret.txt", text);
    }
}
