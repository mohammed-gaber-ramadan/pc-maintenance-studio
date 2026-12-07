using System.Globalization;
using Microsoft.Win32;

namespace PcMaintenanceStudio.Core.Apps;

public sealed class InstalledApp
{
    public string KeyName { get; set; } = "";
    public RegistryHive Hive { get; set; }
    public RegistryView View { get; set; }
    public string UninstallKeyPath { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Version { get; set; } = "";
    public long? SizeBytes { get; set; }
    public DateTime? InstallDate { get; set; }
    public string InstallLocation { get; set; } = "";
    public string UninstallString { get; set; } = "";
    public string DisplayIcon { get; set; } = "";
    public bool IsWindowsInstaller { get; set; }

    /// <summary>A per-user Windows Installer product (registered under HKLM\...\Installer\UserData\&lt;your SID&gt;).</summary>
    public bool IsPerUserInstallerEntry { get; set; }

    public bool IsMachineWide => Hive == RegistryHive.LocalMachine && !IsPerUserInstallerEntry;
    public bool Is32BitView => IsMachineWide && View == RegistryView.Registry32;

    public string ScopeText => Loc.T(IsMachineWide ? "All users" : "Current user") + (Is32BitView ? " " + Loc.T("(32-bit)") : "");
    public string SizeText => SizeBytes is > 0 ? Format.Bytes(SizeBytes.Value) : "—";
    public string InstallDateText => InstallDate?.ToString("d", CultureInfo.CurrentCulture) ?? "—";
    public string RegistryLocation => $"{(Hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU")}\\{UninstallKeyPath}" + (Is32BitView ? " (32-bit view)" : "");
    public long SortSize => SizeBytes ?? -1;

    /// <summary>Used by screen readers for the row.</summary>
    public override string ToString() => DisplayName;
    public DateTime SortDate => InstallDate ?? DateTime.MinValue;

    /// <summary>Whether the app's uninstall registration still exists.</summary>
    public bool IsStillRegistered()
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(Hive, View);
            using var k = b.OpenSubKey(UninstallKeyPath);
            return k != null;
        }
        catch { return true; }
    }
}

/// <summary>Reads desktop apps from the machine-wide (64- and 32-bit) and per-user uninstall registrations.</summary>
public static class InstalledAppsProvider
{
    public const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly (RegistryHive Hive, RegistryView View)[] Sources =
    {
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
        (RegistryHive.CurrentUser, RegistryView.Registry64),
    };

    public static List<InstalledApp> GetInstalledApps()
    {
        var apps = new List<InstalledApp>();
        foreach (var (hive, view) in Sources)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(UninstallRoot);
                if (root == null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    try
                    {
                        using var k = root.OpenSubKey(name);
                        if (k == null) continue;
                        var app = Read(k, name, hive, view);
                        if (app != null) apps.Add(app);
                    }
                    catch { /* unreadable entry: skip */ }
                }
            }
            catch { /* source unavailable */ }
        }
        AddPerUserInstallerProducts(apps);
        return apps.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Per-user Windows Installer (MSI) products don't write an HKCU uninstall key; Windows keeps them under
    /// HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\&lt;user SID&gt;\Products\*\InstallProperties.
    /// </summary>
    private static void AddPerUserInstallerProducts(List<InstalledApp> apps)
    {
        string? sid;
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            sid = id.User?.Value;
        }
        catch { return; }
        if (sid == null) return;
        var productsPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\{sid}\Products";
        // Product code → entries already listed from an uninstall key (by key name or msiexec command).
        var known = new Dictionary<string, List<InstalledApp>>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps)
            foreach (var code in new[] { ProductCodeOf(a.UninstallString), IsGuid(a.KeyName) ? a.KeyName : null })
                if (code != null) { if (!known.TryGetValue(code, out var l)) known[code] = l = new(); if (!l.Contains(a)) l.Add(a); }
        try
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var products = b.OpenSubKey(productsPath);
            if (products == null) return;
            foreach (var packed in products.GetSubKeyNames())
            {
                try
                {
                    var productCode = UnpackGuid(packed);
                    if (productCode != null && known.TryGetValue(productCode, out var listed))
                    {
                        // Windows also wrote an uninstall key for it; it's still a per-user product.
                        foreach (var a in listed) a.IsPerUserInstallerEntry = true;
                        continue;
                    }
                    var path = $@"{productsPath}\{packed}\InstallProperties";
                    using var k = b.OpenSubKey(path);
                    if (k == null) continue;
                    var app = Read(k, packed, RegistryHive.LocalMachine, RegistryView.Registry64);
                    if (app == null) continue;
                    var code = ProductCodeOf(app.UninstallString);
                    if (code != null && known.ContainsKey(code)) continue;
                    app.UninstallKeyPath = path;
                    app.IsPerUserInstallerEntry = true;
                    app.IsWindowsInstaller = true;
                    apps.Add(app);
                }
                catch { }
            }
        }
        catch { }
    }

    private static bool IsGuid(string s) => s.Length == 38 && s[0] == '{' && Guid.TryParse(s, out _);

    /// <summary>Converts Windows Installer's packed product code (32 hex chars) back to {GUID} form.</summary>
    public static string? UnpackGuid(string packed)
    {
        if (packed.Length != 32 || !packed.All(Uri.IsHexDigit)) return null;
        static string Rev(string s) => new(s.Reverse().ToArray());
        var sb = new System.Text.StringBuilder("{");
        sb.Append(Rev(packed[..8])).Append('-').Append(Rev(packed[8..12])).Append('-').Append(Rev(packed[12..16])).Append('-');
        for (int i = 16; i < 32; i += 2)
        {
            if (i == 20) sb.Append('-');
            sb.Append(packed[i + 1]).Append(packed[i]);
        }
        return sb.Append('}').ToString().ToUpperInvariant();
    }

    private static string? ProductCodeOf(string uninstall)
    {
        var m = System.Text.RegularExpressions.Regex.Match(uninstall, @"\{[0-9A-Fa-f\-]{36}\}");
        return m.Success && uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase) ? m.Value : null;
    }

    private static InstalledApp? Read(RegistryKey k, string name, RegistryHive hive, RegistryView view)
    {
        var displayName = (k.GetValue("DisplayName") as string)?.Trim();
        if (string.IsNullOrEmpty(displayName)) return null;
        if (k.GetValue("SystemComponent") is int sc && sc == 1) return null;
        if (k.GetValue("ParentKeyName") is string parent && parent.Length > 0) return null;
        var releaseType = k.GetValue("ReleaseType") as string ?? "";
        if (releaseType is "Update" or "Hotfix" or "Security Update" or "Service Pack") return null;
        var uninstall = (k.GetValue("UninstallString") as string ?? "").Trim();
        if (uninstall.Length == 0) return null;

        long? size = null;
        if (k.GetValue("EstimatedSize") is int kb && kb > 0) size = (long)kb * 1024;

        DateTime? date = null;
        if (k.GetValue("InstallDate") is string d &&
            DateTime.TryParseExact(d.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            date = parsed;

        return new InstalledApp
        {
            KeyName = name,
            Hive = hive,
            View = view,
            UninstallKeyPath = UninstallRoot + "\\" + name,
            DisplayName = displayName,
            Publisher = (k.GetValue("Publisher") as string ?? "").Trim(),
            Version = (k.GetValue("DisplayVersion") as string ?? "").Trim(),
            SizeBytes = size,
            InstallDate = date,
            InstallLocation = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'),
            UninstallString = uninstall,
            DisplayIcon = (k.GetValue("DisplayIcon") as string ?? "").Trim(),
            IsWindowsInstaller = k.GetValue("WindowsInstaller") is int wi && wi == 1,
        };
    }
}
