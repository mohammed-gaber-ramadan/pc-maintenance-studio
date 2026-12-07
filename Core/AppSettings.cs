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
