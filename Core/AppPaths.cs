using System.Security.Principal;

namespace PcMaintenanceStudio.Core;

/// <summary>Where the app keeps its own data (history, registry backups, elevated job files).</summary>
public static class AppPaths
{
    public static string DataRoot { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Maintenance Studio");

    public static string BackupsRoot => Path.Combine(DataRoot, "Backups");
    public static string JobsRoot => Path.Combine(DataRoot, "Jobs");
    public static string HistoryFile => Path.Combine(DataRoot, "history.json");

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static string NewBackupFolder(string label)
    {
        var safe = new string(label.Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' ? c : '_').ToArray()).Trim();
        if (safe.Length > 40) safe = safe[..40].Trim();
        var dir = Path.Combine(BackupsRoot, $"{DateTime.Now:yyyyMMdd-HHmmss} {safe}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public static class Format
{
    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = { "bytes", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes:N0} {Loc.T("bytes")}" : $"{v:0.0} {Loc.T(units[u])}";
    }

    public static string Count(int n, string singular, string? plural = null) =>
        $"{n:N0} {Loc.T(n == 1 ? singular : plural ?? singular + "s")}";
}
