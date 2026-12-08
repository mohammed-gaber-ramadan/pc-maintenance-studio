using System.Text.Json;

namespace PcMaintenanceStudio.Core;

/// <summary>User preferences, saved to %LOCALAPPDATA%\PC Maintenance Studio\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>System, Light or Dark.</summary>
    public string Theme { get; set; } = "System";
    /// <summary>en or ar.</summary>
    public string Language { get; set; } = Loc.SystemDefault;
    /// <summary>RecycleBin or Permanent: how Disk Cleanup removes files unless changed on the page.</summary>
    public string DefaultCleanupMethod { get; set; } = "RecycleBin";
    /// <summary>Start a read-only scan whenever Disk Cleanup is opened.</summary>
    public bool ScanWhenCleanupOpens { get; set; }

    // ---- Scheduled snapshots (2.0): off until the person turns them on ----
    /// <summary>Take read-only storage snapshots on a schedule (Windows Task Scheduler, your account only).</summary>
    public bool ScheduleEnabled { get; set; }
    /// <summary>Drive or folder the scheduled snapshot measures.</summary>
    public string ScheduleRoot { get; set; } = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
    /// <summary>Daily or Weekly.</summary>
    public string ScheduleFrequency { get; set; } = "Weekly";
    /// <summary>Local time of day, HH:mm.</summary>
    public string ScheduleTime { get; set; } = "12:30";
    /// <summary>Snapshots kept per location; older ones are deleted after each scheduled run.</summary>
    public int SnapshotsToKeep { get; set; } = 10;
    /// <summary>Alert when a single folder grows by at least this many MB between scheduled snapshots (0 = off).</summary>
    public int AlertFolderGrowthMB { get; set; } = 2048;
    /// <summary>Alert when the drive's used space grows by at least this many MB (0 = off).</summary>
    public int AlertDriveGrowthMB { get; set; } = 10240;
    /// <summary>The same folder isn't alerted again within this many days unless it grew by another threshold.</summary>
    public int AlertSuppressDays { get; set; } = 7;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string FilePath => Path.Combine(AppPaths.DataRoot, "settings.json");

    public static AppSettings Current { get; private set; } = new();

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { Current = new AppSettings(); }
        if (Current.Theme is not ("System" or "Light" or "Dark")) Current.Theme = "System";
        if (Current.Language is not ("en" or "ar")) Current.Language = "en";
        if (Current.DefaultCleanupMethod is not ("RecycleBin" or "Permanent")) Current.DefaultCleanupMethod = "RecycleBin";
        if (Current.ScheduleFrequency is not ("Daily" or "Weekly")) Current.ScheduleFrequency = "Weekly";
        if (!TimeOnly.TryParseExact(Current.ScheduleTime, "HH:mm", out _)) Current.ScheduleTime = "12:30";
        Current.SnapshotsToKeep = Math.Clamp(Current.SnapshotsToKeep, 2, 100);
        Current.AlertFolderGrowthMB = Math.Max(0, Current.AlertFolderGrowthMB);
        Current.AlertDriveGrowthMB = Math.Max(0, Current.AlertDriveGrowthMB);
        Current.AlertSuppressDays = Math.Clamp(Current.AlertSuppressDays, 0, 365);
        return Current;
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.DataRoot);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
