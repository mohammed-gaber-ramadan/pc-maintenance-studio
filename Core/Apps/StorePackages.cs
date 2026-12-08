using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace PcMaintenanceStudio.Core.Apps;

/// <summary>A Store or MSIX package registered for the current user. Read-only.</summary>
public sealed class StoreApp
{
    public string FullName { get; init; } = "";
    public string FamilyName { get; init; } = "";
    public string IdentityName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public string Architecture { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public DateTime? InstalledDate { get; init; }
    public bool IsFramework { get; init; }
    public bool IsResource { get; init; }
    public bool IsDevelopmentMode { get; init; }

    /// <summary>Where the package comes from, as far as Windows shows it (English, shown translated).</summary>
    public string Source => IsDevelopmentMode ? "Registered from a folder (developer)"
        : InstallLocation.Contains(@"\SystemApps\", StringComparison.OrdinalIgnoreCase) || InstallLocation.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)
            ? "Part of Windows"
            : "Microsoft Store or MSIX installer";

    public string SourceText => Loc.T(Source);
    public string ScopeText => Loc.T("Current user");
    public string KindText => Loc.T(IsFramework ? "Framework" : IsResource ? "Resource" : "App");
    public string InstallDateText => InstalledDate?.ToString("d") ?? "—";
    public DateTime SortDate => InstalledDate ?? DateTime.MinValue;
    public override string ToString() => DisplayName;
}

/// <summary>
/// Lists the current user's Store/MSIX packages without changing anything: package full names known to this
/// account (from AppModel\Repository), confirmed per family with FindPackagesByPackageFamily (current user only),
/// then each package's AppxManifest.xml for its name, publisher and version.
/// </summary>
public static class StorePackagesProvider
{
    private const string RepositoryKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    private const uint PACKAGE_FILTER_HEAD = 0x00000010, PACKAGE_FILTER_DIRECT = 0x00000020, PACKAGE_FILTER_RESOURCE = 0x00000040,
        PACKAGE_FILTER_BUNDLE = 0x00000080;
    private const uint PACKAGE_PROPERTY_FRAMEWORK = 0x1, PACKAGE_PROPERTY_RESOURCE = 0x2, PACKAGE_PROPERTY_BUNDLE = 0x4,
        PACKAGE_PROPERTY_DEVELOPMENT_MODE = 0x10000;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    public static List<StoreApp> GetPackages(bool includeFrameworksAndResources = false)
    {
        var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var repoNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // full name → DisplayName value
        using (var k = Registry.CurrentUser.OpenSubKey(RepositoryKey))
        {
            if (k == null) return new();
            foreach (var full in k.GetSubKeyNames())
            {
                var fam = FamilyFromFullName(full);
                if (fam != null) families.Add(fam);
                try { using var p = k.OpenSubKey(full); repoNames[full] = p?.GetValue("DisplayName") as string ?? ""; } catch { }
            }
        }

        var result = new List<StoreApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in families)
        {
            foreach (var (full, props) in PackagesForCurrentUser(family))
            {
                if ((props & PACKAGE_PROPERTY_BUNDLE) != 0 || !seen.Add(full)) continue;
                bool framework = (props & PACKAGE_PROPERTY_FRAMEWORK) != 0, resource = (props & PACKAGE_PROPERTY_RESOURCE) != 0;
                if (!includeFrameworksAndResources && (framework || resource)) continue;
                var app = Read(full, family, framework, resource, (props & PACKAGE_PROPERTY_DEVELOPMENT_MODE) != 0, repoNames.GetValueOrDefault(full, ""));
                if (app != null) result.Add(app);
            }
        }
        return result.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Package full names in a family that are registered for the current user, with their properties.</summary>
    public static List<(string FullName, uint Properties)> PackagesForCurrentUser(string family)
    {
        var list = new List<(string, uint)>();
        // Main, framework and resource packages, as Windows lists them by default; optional add-on packages (DLC) are left out.
        uint filter = PACKAGE_FILTER_HEAD | PACKAGE_FILTER_DIRECT | PACKAGE_FILTER_RESOURCE | PACKAGE_FILTER_BUNDLE;
        uint count = 0, bufferLength = 0;
        int rc = FindPackagesByPackageFamily(family, filter, ref count, null, ref bufferLength, IntPtr.Zero, null);
        if (rc != ERROR_INSUFFICIENT_BUFFER || count == 0) return list;
        var names = new IntPtr[count];
        var buffer = new char[bufferLength];
        var props = new uint[count];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            rc = FindPackagesByPackageFamily(family, filter, ref count, names, ref bufferLength, handle.AddrOfPinnedObject(), props);
            if (rc != 0) return list;
            for (int i = 0; i < count; i++) list.Add((Marshal.PtrToStringUni(names[i]) ?? "", props[i]));
        }
        finally { handle.Free(); }
        return list;
    }

    public static string? FamilyFromFullName(string fullName)
    {
        uint len = 0;
        if (PackageFamilyNameFromFullName(fullName, ref len, null) != ERROR_INSUFFICIENT_BUFFER || len == 0) return null;
        var sb = new StringBuilder((int)len);
        return PackageFamilyNameFromFullName(fullName, ref len, sb) == 0 ? sb.ToString() : null;
    }

    public static string? PathOf(string fullName)
    {
        uint len = 0;
        if (GetPackagePathByFullName(fullName, ref len, null) != ERROR_INSUFFICIENT_BUFFER || len == 0) return null;
        var sb = new StringBuilder((int)len);
        return GetPackagePathByFullName(fullName, ref len, sb) == 0 ? sb.ToString() : null;
    }

    private static StoreApp? Read(string full, string family, bool framework, bool resource, bool dev, string repoDisplayName)
    {
        var path = PathOf(full) ?? "";
        var manifest = ManifestInfo.TryRead(Path.Combine(path, "AppxManifest.xml"));
        var parts = full.Split('_');
        string identity = manifest?.IdentityName ?? parts[0];
        string version = manifest?.Version ?? (parts.Length > 1 ? parts[1] : "");
        string arch = parts.Length > 2 ? parts[2] : "";
        string name = Resolve(repoDisplayName, full, identity);
        if (name.Length == 0 && manifest != null) name = Resolve(manifest.DisplayName, full, identity);
        if (name.Length == 0) name = identity;
        string publisher = manifest == null ? "" : Resolve(manifest.PublisherDisplayName, full, identity);
        DateTime? installed = null;
        try { if (Directory.Exists(path)) installed = Directory.GetCreationTime(path); } catch { }
        return new StoreApp
        {
            FullName = full, FamilyName = family, IdentityName = identity, DisplayName = name, Publisher = publisher, Version = version,
            Architecture = arch, InstallLocation = path, InstalledDate = installed, IsFramework = framework, IsResource = resource, IsDevelopmentMode = dev,
        };
    }

    /// <summary>Turns a manifest or registry string (plain, "@{…}" indirect, or "ms-resource:…") into readable text.</summary>
    public static string Resolve(string value, string fullName, string identityName)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string? indirect = null;
        if (value.StartsWith("@{", StringComparison.Ordinal)) indirect = value;
        else if (value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) indirect = "@{" + fullName + "?" + ResourceUri(value, identityName) + "}";
        if (indirect == null) return value.Trim();
        var sb = new StringBuilder(1024);
        return SHLoadIndirectString(indirect, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0 ? sb.ToString() : "";
    }

    /// <summary>Builds the full ms-resource URI for a manifest reference such as "ms-resource:AppName".</summary>
    public static string ResourceUri(string reference, string identityName)
    {
        var key = reference["ms-resource:".Length..];
        if (key.StartsWith("//", StringComparison.Ordinal)) return "ms-resource:" + key;
        if (key.StartsWith('/')) return "ms-resource://" + identityName + key;
        return "ms-resource://" + identityName + "/resources/" + key;
    }

    public sealed record ManifestInfo(string IdentityName, string Version, string DisplayName, string PublisherDisplayName)
    {
        public static ManifestInfo? TryRead(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var doc = XDocument.Load(file);
                var root = doc.Root!;
                var identity = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Identity");
                var props = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
                string P(string n) => props?.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim() ?? "";
                return new ManifestInfo(identity?.Attribute("Name")?.Value ?? "", identity?.Attribute("Version")?.Value ?? "", P("DisplayName"), P("PublisherDisplayName"));
            }
            catch { return null; }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int FindPackagesByPackageFamily(string packageFamilyName, uint packageFilters, ref uint count,
        [Out] IntPtr[]? packageFullNames, ref uint bufferLength, IntPtr buffer, [Out] uint[]? packageProperties);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int PackageFamilyNameFromFullName(string packageFullName, ref uint packageFamilyNameLength, StringBuilder? packageFamilyName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, StringBuilder? path);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);
}
