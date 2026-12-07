namespace PcMaintenanceStudio.Core.Cleanup;

public enum CleanupMethod { RecycleBin, Permanent }

/// <summary>One kind of junk with the only folders it is allowed to touch.</summary>
public sealed class CleanupCategory
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<string> Roots { get; init; }
    public string SearchPattern { get; init; } = "*";
    public bool Recursive { get; init; } = true;
    public TimeSpan MinimumAge { get; init; } = TimeSpan.Zero;
    public bool DefaultSelected { get; init; }
    public bool RequiresAdmin { get; init; }
    public bool IsRecycleBin { get; init; }
    /// <summary>Always deletes permanently, whatever the chosen method (emptying the Recycle Bin).</summary>
    public bool AlwaysPermanent { get; init; }
    public string Note { get; init; } = "";
}

public static class CleanupCatalog
{
    private static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public static IReadOnlyList<CleanupCategory> Build()
    {
        string local = F(Environment.SpecialFolder.LocalApplicationData);
        string programData = F(Environment.SpecialFolder.CommonApplicationData);
        string windows = F(Environment.SpecialFolder.Windows);
        var day = TimeSpan.FromHours(24);

        var list = new List<CleanupCategory>
        {
            new()
            {
                Id = "user-temp", Group = "Windows", Name = "Your temporary files",
                Description = "Files apps left in your Temp folder. Only files untouched for 24 hours are included.",
                Roots = new[] { Path.GetTempPath() }, MinimumAge = day, DefaultSelected = true,
            },
            new()
            {
                Id = "windows-temp", Group = "Windows", Name = "Windows temporary files",
                Description = "Files in the Windows Temp folder untouched for 24 hours.",
                Roots = new[] { Path.Combine(windows, "Temp") }, MinimumAge = day, RequiresAdmin = true,
                Note = "Needs administrator permission",
            },
            new()
            {
                Id = "user-wer", Group = "Windows", Name = "Your error reports",
                Description = "Saved Windows Error Reporting files for your account.",
                Roots = new[] { Path.Combine(local, "Microsoft", "Windows", "WER") }, DefaultSelected = true,
            },
            new()
            {
                Id = "system-wer", Group = "Windows", Name = "System error reports",
                Description = "Queued and archived Windows Error Reporting files for all users.",
                Roots = new[]
                {
                    Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
                    Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue"),
                },
                RequiresAdmin = true, Note = "Needs administrator permission",
            },
            new()
            {
                Id = "crash-dumps", Group = "Windows", Name = "App crash dumps",
                Description = "Memory dumps written when apps crashed.",
                Roots = new[] { Path.Combine(local, "CrashDumps") }, DefaultSelected = true,
            },
            new()
            {
                Id = "thumbnail-cache", Group = "Windows", Name = "Thumbnail cache",
                Description = "Picture previews File Explorer rebuilds when needed. Files Explorer is using are skipped.",
                Roots = new[] { Path.Combine(local, "Microsoft", "Windows", "Explorer") },
                SearchPattern = "thumbcache_*.db", Recursive = false,
            },
            new()
            {
                Id = "shader-cache", Group = "Windows", Name = "DirectX shader cache",
                Description = "Graphics shaders games and apps rebuild when needed.",
                Roots = new[] { Path.Combine(local, "D3DSCache") }, DefaultSelected = true,
            },
        };

        AddChromium(list, "edge-cache", "Microsoft Edge cache", Path.Combine(local, "Microsoft", "Edge", "User Data"));
        AddChromium(list, "chrome-cache", "Google Chrome cache", Path.Combine(local, "Google", "Chrome", "User Data"));
        AddChromium(list, "brave-cache", "Brave cache", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"));

        var firefoxProfiles = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        var ffRoots = SafeDirectories(firefoxProfiles).Select(p => Path.Combine(p, "cache2")).Where(Directory.Exists).ToList();
        if (ffRoots.Count > 0)
        {
            list.Add(new CleanupCategory
            {
                Id = "firefox-cache", Group = BrowserGroup, Name = "Mozilla Firefox cache",
                Description = BrowserDescription, Roots = ffRoots, Note = "Close the browser first",
            });
        }

        list.Add(new CleanupCategory
        {
            Id = "recycle-bin", Group = "Recycle Bin", Name = "Empty the Recycle Bin",
            Description = "Permanently deletes everything already in the Recycle Bin on all drives. This cannot be undone.",
            Roots = Array.Empty<string>(), IsRecycleBin = true, AlwaysPermanent = true, Note = "Permanent",
        });

        return list;
    }

    public const string BrowserGroup = "Browser cache";
    private const string BrowserDescription =
        "Cached web files only. Saved passwords, cookies, browsing history and signed-in sessions are never touched.";

    private static void AddChromium(List<CleanupCategory> list, string id, string name, string userData)
    {
        var roots = new List<string>();
        foreach (var profile in SafeDirectories(userData))
        {
            var n = Path.GetFileName(profile);
            if (n == "Default" || n == "Guest Profile" || n.StartsWith("Profile ", StringComparison.Ordinal))
            {
                foreach (var sub in new[] { Path.Combine("Cache", "Cache_Data"), "Code Cache", "GPUCache" })
                {
                    var p = Path.Combine(profile, sub);
                    if (Directory.Exists(p)) roots.Add(p);
                }
            }
        }
        if (roots.Count == 0) return;
        list.Add(new CleanupCategory
        {
            Id = id, Group = BrowserGroup, Name = name, Description = BrowserDescription,
            Roots = roots, Note = "Close the browser first",
        });
    }

    private static IEnumerable<string> SafeDirectories(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return Array.Empty<string>();
            return new DirectoryInfo(dir).EnumerateDirectories()
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                .Select(d => d.FullName).ToList();
        }
        catch { return Array.Empty<string>(); }
    }
}
