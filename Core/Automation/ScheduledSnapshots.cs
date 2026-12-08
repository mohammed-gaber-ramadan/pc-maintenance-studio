using System.Diagnostics;
using System.Text.Json;
using PcMaintenanceStudio.Core.Storage;

namespace PcMaintenanceStudio.Core.Automation;

/// <summary>Creates, queries and removes the per-user scheduled task. Abstracted so tests never touch the real scheduler unless asked.</summary>
public interface ITaskScheduler
{
    bool Exists(string taskName);
    (bool Ok, string Message) Create(string taskName, string command, string frequency, string time);
    (bool Ok, string Message) Delete(string taskName);
}

/// <summary>Windows Task Scheduler through schtasks.exe, for the signed-in user only (no administrator rights).</summary>
public sealed class SchtasksScheduler : ITaskScheduler
{
    private static (int Code, string Output) Run(params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(30_000)) { try { p.Kill(); } catch { } return (-1, "schtasks.exe timed out."); }
        return (p.ExitCode, (output + err.Result).Trim());
    }

    public bool Exists(string taskName) => Run("/Query", "/TN", taskName).Code == 0;

    public (bool Ok, string Message) Create(string taskName, string command, string frequency, string time)
    {
        var args = new List<string> { "/Create", "/F", "/TN", taskName, "/TR", command, "/SC", frequency == "Daily" ? "DAILY" : "WEEKLY", "/ST", time };
        if (frequency != "Daily") args.AddRange(new[] { "/D", "SUN" });
        var (code, output) = Run(args.ToArray());
        return (code == 0, output);
    }

    public (bool Ok, string Message) Delete(string taskName)
    {
        if (!Exists(taskName)) return (true, "Not scheduled.");
        var (code, output) = Run("/Delete", "/F", "/TN", taskName);
        return (code == 0, output);
    }
}

/// <summary>Turns scheduled snapshots on and off. Off by default; turning it off removes the task so no further run starts.</summary>
public static class SnapshotSchedule
{
    public const string TaskName = @"PC Maintenance Studio\Storage snapshot";
    public const string Argument = "--scheduled-snapshot";

    public static string CommandFor(string executable) => $"\"{executable}\" {Argument}";

    public static (bool Ok, string Message) Apply(AppSettings settings, ITaskScheduler scheduler, string executable, string taskName = TaskName)
    {
        if (!settings.ScheduleEnabled) return scheduler.Delete(taskName);
        return scheduler.Create(taskName, CommandFor(executable), settings.ScheduleFrequency, settings.ScheduleTime);
    }
}

/// <summary>One scheduled run, as recorded in schedule-log.json.</summary>
public sealed class ScheduledRunRecord
{
    public DateTime StartedUtc { get; set; }
    public DateTime FinishedUtc { get; set; }
    /// <summary>Completed, SkippedDisabled, SkippedOverlap, Partial or Failed.</summary>
    public string Result { get; set; } = "";
    public string Root { get; set; } = "";
    public string? SnapshotId { get; set; }
    public int SnapshotsRemoved { get; set; }
    public int Alerts { get; set; }
    public int AlertsSuppressed { get; set; }
    public string Detail { get; set; } = "";
}

/// <summary>A storage growth alert produced by a scheduled snapshot.</summary>
public sealed class StorageAlert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>"folder" or "drive".</summary>
    public string Kind { get; set; } = "folder";
    public string Path { get; set; } = "";
    public long Growth { get; set; }
    public string OlderSnapshotId { get; set; } = "";
    public string NewerSnapshotId { get; set; } = "";
    public bool Dismissed { get; set; }

    public string Text => Kind == "drive"
        ? Loc.F("Used space on {0} grew by {1}.", Path, Format.Bytes(Growth))
        : Loc.F("{0} grew by {1}.", Path, Format.Bytes(Growth));
    public string TimeText => CreatedUtc.ToLocalTime().ToString("g");
    public string ShowText => Loc.T("Show in Storage");
    public string DismissText => Loc.T("Dismiss");
}

public static class AlertStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string FilePath => Path.Combine(AppPaths.DataRoot, "alerts.json");

    public static List<StorageAlert> Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<StorageAlert>>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { return new(); }
    }

    public static void Save(List<StorageAlert> alerts)
    {
        Directory.CreateDirectory(AppPaths.DataRoot);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(alerts.OrderByDescending(a => a.CreatedUtc).Take(200).ToList(), Json));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static void Dismiss(Guid id)
    {
        var all = Load();
        foreach (var a in all.Where(a => a.Id == id)) a.Dismissed = true;
        Save(all);
    }

    public static List<StorageAlert> Active() => Load().Where(a => !a.Dismissed).OrderByDescending(a => a.CreatedUtc).ToList();
}

public static class GrowthAlerts
{
    /// <summary>
    /// Alerts for a comparison: the drive's used space and the most specific growing folders above the thresholds.
    /// Within the suppression window the same folder (or drive) is alerted once, unless it grows by at least twice the threshold.
    /// </summary>
    public static (List<StorageAlert> New, int Suppressed) Evaluate(GrowthExplanation x, AppSettings s, IReadOnlyList<StorageAlert> previous, DateTime nowUtc)
    {
        var found = new List<StorageAlert>();
        long folderMin = s.AlertFolderGrowthMB * 1024L * 1024, driveMin = s.AlertDriveGrowthMB * 1024L * 1024;
        if (driveMin > 0 && x.SameVolume && x.VolumeUsedChange >= driveMin)
            found.Add(new StorageAlert { Kind = "drive", Path = Path.GetPathRoot(x.Newer.RootPath) ?? x.Newer.RootPath, Growth = x.VolumeUsedChange, CreatedUtc = nowUtc, OlderSnapshotId = x.Older.Id, NewerSnapshotId = x.Newer.Id });
        if (folderMin > 0)
            foreach (var g in x.TopGrowing.Where(g => g.Delta >= folderMin))
                found.Add(new StorageAlert { Kind = "folder", Path = g.Path, Growth = g.Delta, CreatedUtc = nowUtc, OlderSnapshotId = x.Older.Id, NewerSnapshotId = x.Newer.Id });

        var window = TimeSpan.FromDays(s.AlertSuppressDays);
        var kept = new List<StorageAlert>();
        int suppressed = 0;
        foreach (var a in found)
        {
            long step = a.Kind == "drive" ? driveMin : folderMin;
            bool alertedRecently = previous.Any(p => p.Kind == a.Kind && string.Equals(p.Path, a.Path, StringComparison.OrdinalIgnoreCase) && nowUtc - p.CreatedUtc < window);
            // Within the window the same place is alerted once, unless it jumps by at least twice the threshold.
            if (alertedRecently && a.Growth < 2 * step) { suppressed++; continue; }
            kept.Add(a);
        }
        return (kept, suppressed);
    }
}

/// <summary>
/// The headless scheduled run (<c>--scheduled-snapshot</c>): read-only scan, snapshot, retention, comparison and alerts.
/// It does nothing when scheduling is turned off, never runs two scans at once, needs no network, and never removes files
/// other than its own old snapshots.
/// </summary>
public static class ScheduledSnapshotRunner
{
    public const string LockName = @"Local\PCMaintenanceStudio.StorageScan";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string LogPath => Path.Combine(AppPaths.DataRoot, "schedule-log.json");

    /// <summary>Held by any storage scan (scheduled or on screen) so a scheduled run never overlaps another scan.</summary>
    public static Mutex? TryLock()
    {
        var m = new Mutex(false, LockName);
        try
        {
            if (m.WaitOne(0)) return m;
        }
        catch (AbandonedMutexException) { return m; }
        m.Dispose();
        return null;
    }

    public static ScheduledRunRecord Run(AppSettings settings, CancellationToken ct, Func<string, CancellationToken, StorageScanResult>? scan = null)
    {
        var record = new ScheduledRunRecord { StartedUtc = DateTime.UtcNow, Root = settings.ScheduleRoot };
        try
        {
            if (!settings.ScheduleEnabled)
            {
                record.Result = "SkippedDisabled";
                record.Detail = "Scheduled snapshots are turned off; nothing was scanned.";
                return record;
            }
            using var gate = TryLock();
            if (gate == null)
            {
                record.Result = "SkippedOverlap";
                record.Detail = "Another storage scan was running; this run was skipped.";
                return record;
            }
            try
            {
                var result = (scan ?? ((root, token) => StorageScanner.Scan(root, null, token)))(settings.ScheduleRoot, ct);
                if (!result.Root.Complete)
                {
                    record.Result = "Partial";
                    record.Detail = "The scan did not complete; no snapshot was saved.";
                    return record;
                }
                var previous = SnapshotStore.List().FirstOrDefault(s => s.Complete && string.Equals(s.RootPath, result.RootPath, StringComparison.OrdinalIgnoreCase));
                var snapshot = StorageSnapshot.From(result, "scheduled");
                SnapshotStore.Save(snapshot);
                record.SnapshotId = snapshot.Id;
                record.SnapshotsRemoved = SnapshotStore.ApplyRetention(settings.SnapshotsToKeep);
                if (previous != null)
                {
                    var x = SnapshotComparison.Compare(previous, snapshot);
                    var all = AlertStore.Load();
                    var (alerts, suppressed) = GrowthAlerts.Evaluate(x, settings, all, DateTime.UtcNow);
                    record.Alerts = alerts.Count;
                    record.AlertsSuppressed = suppressed;
                    if (alerts.Count > 0) { all.AddRange(alerts); AlertStore.Save(all); }
                }
                record.Result = "Completed";
                record.Detail = previous == null ? "First snapshot of this location saved." : "Snapshot saved and compared with the previous one.";
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            record.Result = "Failed";
            record.Detail = ex.Message;
        }
        finally
        {
            record.FinishedUtc = DateTime.UtcNow;
            AppendLog(record);
        }
        return record;
    }

    public static List<ScheduledRunRecord> Log()
    {
        try { return File.Exists(LogPath) ? JsonSerializer.Deserialize<List<ScheduledRunRecord>>(File.ReadAllText(LogPath)) ?? new() : new(); }
        catch { return new(); }
    }

    private static void AppendLog(ScheduledRunRecord r)
    {
        try
        {
            var all = Log();
            all.Insert(0, r);
            Directory.CreateDirectory(AppPaths.DataRoot);
            File.WriteAllText(LogPath, JsonSerializer.Serialize(all.Take(100).ToList(), Json));
        }
        catch { }
    }
}
