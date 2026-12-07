using System.Diagnostics;
using Microsoft.Win32;

namespace PcMaintenanceStudio.Core.Apps;

/// <summary>Backs up registry keys to .reg files with Windows' own reg.exe, restores them, and guards which keys may be removed.</summary>
public static class RegistryBackup
{
    private static readonly HashSet<string> ProtectedSecondLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Classes", "Policies", "Wow6432Node", "WOW6432Node", "Clients", "RegisteredApplications", "ODBC",
        "Windows", "Intel", "Khronos", "Partner", "DefaultUserEnvironment", "Description", "Setup", "Software",
    };

    public static string HivePrefix(RegistryHive hive) => hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";

    public static string Display(RegistryHive hive, RegistryView view, string subKey) =>
        $"{HivePrefix(hive)}\\{subKey}" + (hive == RegistryHive.LocalMachine && view == RegistryView.Registry32 ? " (32-bit view)" : "");

    /// <summary>Only app keys below HKCU\Software or HKLM\SOFTWARE may be removed; never the top level or shared keys.</summary>
    public static bool ValidateRemovableKey(RegistryHive hive, string subKey, out string reason)
    {
        reason = "";
        if (hive is not (RegistryHive.CurrentUser or RegistryHive.LocalMachine)) { reason = "Only current-user and machine software keys can be removed."; return false; }
        if (string.IsNullOrWhiteSpace(subKey) || subKey.Contains("..") || subKey.StartsWith('\\') || subKey.EndsWith('\\'))
        { reason = "The key path is malformed."; return false; }
        var parts = subKey.Split('\\');
        if (parts.Any(p => p.Length == 0)) { reason = "The key path is malformed."; return false; }
        if (!parts[0].Equals("Software", StringComparison.OrdinalIgnoreCase)) { reason = "Only keys under Software are handled."; return false; }
        if (parts.Length < 2) { reason = "The Software key itself is never removed."; return false; }
        if (ProtectedSecondLevel.Contains(parts[1])) { reason = $"Keys under Software\\{parts[1]} are shared by Windows and other apps."; return false; }
        if (parts.Length > 3) { reason = "Only an app's own top-level key is removed."; return false; }
        return true;
    }

    public static bool KeyExists(RegistryHive hive, RegistryView view, string subKey)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var k = b.OpenSubKey(subKey);
            return k != null;
        }
        catch { return false; }
    }

    public static bool TryExport(RegistryHive hive, RegistryView view, string subKey, string file, out string error)
    {
        var args = new[] { "export", $"{HivePrefix(hive)}\\{subKey}", file, "/y", view == RegistryView.Registry32 ? "/reg:32" : "/reg:64" };
        if (!RunReg(args, out error)) return false;
        if (!File.Exists(file) || new FileInfo(file).Length == 0) { error = "The backup file was not written."; return false; }
        return true;
    }

    public static bool TryImport(string file, RegistryView view, out string error)
    {
        if (!File.Exists(file)) { error = "The backup file no longer exists."; return false; }
        return RunReg(new[] { "import", file, view == RegistryView.Registry32 ? "/reg:32" : "/reg:64" }, out error);
    }

    public static bool BackupTouchesMachine(string file)
    {
        try { return File.ReadAllText(file).Contains("[HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static bool RunReg(IEnumerable<string> args, out string error)
    {
        error = "";
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            var stderr = p.StandardError.ReadToEndAsync();
            p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(60_000)) { try { p.Kill(); } catch { } error = "reg.exe timed out."; return false; }
            if (p.ExitCode != 0) { error = stderr.Result.Trim() is { Length: > 0 } s ? s : $"reg.exe exit code {p.ExitCode}."; return false; }
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }
}
