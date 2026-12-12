using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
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
/// Lists the current user's Store/MSIX registrations through Windows Package Manager.
/// Registry and manifest values supplement display metadata when available.
/// </summary>
public static class StorePackagesProvider
{
    private const string RepositoryKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    public static List<StoreApp> GetPackages(bool includeFrameworksAndResources = false)
    {
        var types = includeFrameworksAndResources ? "Main,Framework,Resource" : "Main";
        var result = new List<StoreApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in EnumeratePackages(types))
        {
            if (!seen.Add(package.FullName)) continue;
            result.Add(Read(package.FullName, package.FamilyName, package.IsFramework, package.IsResourcePackage,
                package.IsDevelopmentMode, ReadRegistryDisplayName(package.FullName)));
        }
        return result.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private sealed record PackageRegistration(string FullName, string FamilyName, bool IsFramework,
        bool IsResourcePackage, bool IsDevelopmentMode);

    private static PackageRegistration[] EnumeratePackages(string types)
    {
        // Windows PowerShell can call the OS projection without bundling the Windows SDK projection.
        string query = $$"""
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            $manager = [Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType=WindowsRuntime]::new()
            $types = [Windows.Management.Deployment.PackageTypes, Windows.Management.Deployment, ContentType=WindowsRuntime]'{{types}}'
            $packages = @($manager.FindPackagesForUserWithPackageTypes('', $types) | Where-Object { -not $_.IsBundle } | ForEach-Object {
                [pscustomobject]@{
                    FullName = $_.Id.FullName
                    FamilyName = $_.Id.FamilyName
                    IsFramework = $_.IsFramework
                    IsResourcePackage = $_.IsResourcePackage
                    IsDevelopmentMode = $_.IsDevelopmentMode
                }
            })
            ConvertTo-Json -InputObject $packages -Compress
            """;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", query })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows PowerShell did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try { process.Kill(); }
            catch (InvalidOperationException) when (process.HasExited) { }
            throw new TimeoutException("Windows Package Manager inventory timed out.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(error.GetAwaiter().GetResult().Trim());
        return JsonSerializer.Deserialize<PackageRegistration[]>(output.GetAwaiter().GetResult())
            ?? throw new InvalidDataException("Windows Package Manager did not return an inventory.");
    }

    private static string ReadRegistryDisplayName(string fullName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{RepositoryKey}\{fullName}");
            return key?.GetValue("DisplayName") as string ?? "";
        }
        catch (UnauthorizedAccessException) { return ""; }
        catch (System.Security.SecurityException) { return ""; }
        catch (IOException) { return ""; }
    }

    public static string? PathOf(string fullName)
    {
        uint len = 0;
        if (GetPackagePathByFullName(fullName, ref len, null) != ERROR_INSUFFICIENT_BUFFER || len == 0) return null;
        var sb = new StringBuilder((int)len);
        return GetPackagePathByFullName(fullName, ref len, sb) == 0 ? sb.ToString() : null;
    }

    private static StoreApp Read(string full, string family, bool framework, bool resource, bool dev, string repoDisplayName)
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
    private static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, StringBuilder? path);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);
}
