namespace PcMaintenanceStudio.Core;

public enum PathCheck { Ok, Invalid, NotFound, OutsideAllowedRoots, ThroughLink, Protected }

public readonly record struct PathVerdict(PathCheck Check, string Reason, string CanonicalPath)
{
    public bool IsOk => Check == PathCheck.Ok;
    public static PathVerdict Ok(string path) => new(PathCheck.Ok, "", path);
}

/// <summary>
/// Canonicalises and validates file-system paths before anything is deleted or moved.
/// Rules: full local paths only, no traversal segments, no device/UNC/extended paths,
/// no alternate data streams, short (8.3) names expanded, strict containment in an
/// allowed root, no junction or symbolic link anywhere between the root and the target,
/// and never a protected Windows or shared location.
/// </summary>
public static class PathSafety
{
    private static readonly char[] Separators = { '\\', '/' };
    private static readonly char[] Reserved = { '*', '?', '"', '<', '>', '|' };
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool TryCanonicalize(string? path, out string canonical, out string reason)
    {
        canonical = string.Empty;
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) { reason = "The path is empty."; return false; }
        if (path.Contains('\0')) { reason = "The path contains a null character."; return false; }
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        { reason = "Network, device and extended-length paths are not accepted."; return false; }
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/'))
        { reason = "The path must be a full local path such as C:\\Folder."; return false; }
        if (path.IndexOf(':', 2) >= 0) { reason = "Alternate data streams are not accepted."; return false; }
        if (path.IndexOfAny(Reserved) >= 0) { reason = "The path contains wildcard or reserved characters."; return false; }

        var segments = path.Split(Separators);
        for (int i = 1; i < segments.Length; i++)
        {
            var seg = segments[i];
            if (seg.Length == 0) continue;
            if (seg.TrimEnd(' ', '.').Length == 0) { reason = "Relative segments such as '..' are not accepted."; return false; }
            var stem = seg.Split('.')[0].TrimEnd(' ');
            if (DeviceNames.Contains(stem)) { reason = "The path uses a reserved device name."; return false; }
        }

        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) { reason = "The path is not valid: " + ex.Message; return false; }

        full = ExpandShortNames(full);
        canonical = TrimTrailingSeparator(full);
        return true;
    }

    public static string TrimTrailingSeparator(string path)
    {
        if (path.Length <= 3) return path.Length == 2 ? path + "\\" : path; // "C:\"
        return path.TrimEnd('\\', '/');
    }

    /// <summary>Expands 8.3 short names (e.g. C:\PROGRA~1) so prefix comparisons cannot be bypassed.</summary>
    public static string ExpandShortNames(string full)
    {
        if (!full.Contains('~')) return full;
        string? existing = full;
        var tail = new Stack<string>();
        while (existing != null && !Path.Exists(existing))
        {
            tail.Push(Path.GetFileName(existing));
            existing = Path.GetDirectoryName(existing);
        }
        if (existing == null) return full;
        var buffer = new char[32768];
        uint n = NativeMethods.GetLongPathNameW(existing, buffer, (uint)buffer.Length);
        if (n == 0 || n >= buffer.Length) return full;
        var result = new string(buffer, 0, (int)n);
        while (tail.Count > 0) result = Path.Combine(result, tail.Pop());
        return result;
    }

    /// <summary>True when <paramref name="path"/> equals <paramref name="root"/> or is inside it. Both must be canonical.</summary>
    public static bool IsWithin(string path, string root)
    {
        if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = root.EndsWith('\\') ? root : root + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsStrictlyWithin(string path, string root) =>
        IsWithin(path, root) && !string.Equals(path, root, StringComparison.OrdinalIgnoreCase);

    /// <summary>null = not a link, true = reparse point, false = plain. Unknown states are reported as links (unsafe).</summary>
    public static bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch { return true; }
    }

    /// <summary>Returns the first junction/symbolic link found from <paramref name="root"/> down to <paramref name="target"/> (inclusive), or null.</summary>
    public static string? FindLinkOnPath(string root, string target)
    {
        if (IsReparsePoint(root)) return root;
        if (!IsWithin(target, root)) return target;
        var rel = target.Length > root.TrimEnd('\\').Length ? target[root.TrimEnd('\\').Length..] : string.Empty;
        var current = root;
        foreach (var part in rel.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (IsReparsePoint(current)) return current;
        }
        return null;
    }

    /// <summary>Full validation of a deletion target that must sit strictly inside one of the allowed roots.</summary>
    public static PathVerdict ValidateTarget(string path, IEnumerable<string> allowedRoots, bool mustExist = true)
    {
        if (!TryCanonicalize(path, out var target, out var reason))
            return new PathVerdict(PathCheck.Invalid, reason, path);

        string? matchedRoot = null;
        foreach (var raw in allowedRoots)
        {
            if (!TryCanonicalize(raw, out var root, out _)) continue;
            if (IsStrictlyWithin(target, root)) { matchedRoot = root; break; }
        }
        if (matchedRoot == null)
            return new PathVerdict(PathCheck.OutsideAllowedRoots, "Outside the locations this operation may change.", target);

        var prot = ProtectedLocations.Check(target);
        if (!prot.IsOk) return prot;

        if (mustExist && !Path.Exists(target))
            return new PathVerdict(PathCheck.NotFound, "No longer exists.", target);

        var link = FindLinkOnPath(matchedRoot, target);
        if (link != null)
            return new PathVerdict(PathCheck.ThroughLink, $"Reached through a junction or symbolic link ({link}); skipped for safety.", target);

        return PathVerdict.Ok(target);
    }
}

/// <summary>Windows and shared locations that are never removed (or never touched inside).</summary>
public static class ProtectedLocations
{
    private static readonly Lazy<(List<string> NeverInside, List<string> NeverEqual)> Lists = new(Build);

    private static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    private static (List<string>, List<string>) Build()
    {
        string windows = F(Environment.SpecialFolder.Windows);
        string drive = Path.GetPathRoot(windows) ?? "C:\\";
        string programFiles = F(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = F(Environment.SpecialFolder.ProgramFilesX86);
        string programData = F(Environment.SpecialFolder.CommonApplicationData);
        string profile = F(Environment.SpecialFolder.UserProfile);
        string local = F(Environment.SpecialFolder.LocalApplicationData);
        string roaming = F(Environment.SpecialFolder.ApplicationData);

        var neverInside = new List<string>
        {
            Path.Combine(windows, "System32"), Path.Combine(windows, "SysWOW64"), Path.Combine(windows, "WinSxS"),
            Path.Combine(windows, "Installer"), Path.Combine(windows, "servicing"), Path.Combine(windows, "Boot"),
            Path.Combine(windows, "assembly"), Path.Combine(windows, "Microsoft.NET"), Path.Combine(windows, "SystemApps"),
            Path.Combine(windows, "Fonts"), Path.Combine(drive, "System Volume Information"), Path.Combine(drive, "$Recycle.Bin"),
            Path.Combine(drive, "Recovery"), Path.Combine(programFiles, "WindowsApps"), Path.Combine(programFiles, "Windows Defender"),
            Path.Combine(programData, "Microsoft", "Windows Defender"), Path.Combine(local, "Packages"),
            Path.Combine(programFiles, "dotnet"), Path.Combine(programFilesX86, "dotnet"),
        };

        var neverEqual = new List<string>
        {
            drive, windows, Path.Combine(windows, "Temp"), programFiles, programFilesX86, programData,
            Path.Combine(programFiles, "Common Files"), Path.Combine(programFilesX86, "Common Files"),
            Path.Combine(programData, "Microsoft"), Path.Combine(programData, "Microsoft", "Windows"),
            Path.Combine(drive, "Users"), profile, Path.Combine(drive, "Users", "Public"), Path.Combine(drive, "Users", "Default"),
            local, roaming, Path.Combine(profile, "AppData"), Path.Combine(profile, "AppData", "LocalLow"),
            Path.Combine(local, "Programs"), Path.Combine(local, "Temp"), Path.Combine(local, "Microsoft"), Path.Combine(roaming, "Microsoft"),
            Path.GetTempPath(),
            F(Environment.SpecialFolder.Desktop), F(Environment.SpecialFolder.CommonDesktopDirectory),
            F(Environment.SpecialFolder.MyDocuments), F(Environment.SpecialFolder.MyPictures), F(Environment.SpecialFolder.MyMusic),
            F(Environment.SpecialFolder.MyVideos), Path.Combine(profile, "Downloads"),
            F(Environment.SpecialFolder.StartMenu), F(Environment.SpecialFolder.Programs),
            F(Environment.SpecialFolder.CommonStartMenu), F(Environment.SpecialFolder.CommonPrograms),
            F(Environment.SpecialFolder.Startup), F(Environment.SpecialFolder.CommonStartup),
        };

        static List<string> Canon(IEnumerable<string> items) => items
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => PathSafety.TryCanonicalize(s, out var c, out _) ? c : null)
            .Where(s => s != null).Select(s => s!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        return (Canon(neverInside), Canon(neverEqual));
    }

    public static PathVerdict Check(string canonical)
    {
        var (inside, equal) = Lists.Value;
        foreach (var p in inside)
            if (PathSafety.IsWithin(canonical, p))
                return new PathVerdict(PathCheck.Protected, "Protected Windows location; never changed.", canonical);
        foreach (var p in equal)
            if (string.Equals(canonical, p, StringComparison.OrdinalIgnoreCase))
                return new PathVerdict(PathCheck.Protected, "Shared system or user folder; never removed as a whole.", canonical);
        return PathVerdict.Ok(canonical);
    }

    public static bool IsProtected(string canonical) => !Check(canonical).IsOk;
}
