using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core.Apps;

public enum LeftoverKind { Folder, File, RegistryKey }

public sealed class LeftoverItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public LeftoverKind Kind { get; set; }
    /// <summary>File-system path, or the registry sub key below the hive.</summary>
    public string Path { get; set; } = "";
    /// <summary>For files and folders: the folder it must stay strictly inside.</summary>
    public string AllowedRoot { get; set; } = "";
    public RegistryHive Hive { get; set; }
    public RegistryView View { get; set; }
    public string Reason { get; set; } = "";
    public long Size { get; set; }
    public bool RequiresAdmin { get; set; }
    public string? ExcludedReason { get; set; }

    /// <summary>Leftovers always start unselected.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnChanged(); } }
    }

    [JsonIgnore] public string Location => Kind == LeftoverKind.RegistryKey ? RegistryBackup.Display(Hive, View, Path) : Path;
    [JsonIgnore] public string KindText => Loc.T(Kind switch { LeftoverKind.Folder => "Folder", LeftoverKind.File => "File", _ => "Registry key" });
    [JsonIgnore] public string SizeText => Kind == LeftoverKind.RegistryKey ? "" : Format.Bytes(Size);
    [JsonIgnore] public string AccessText => Loc.T(RequiresAdmin ? "Administrator" : "You");
    [JsonIgnore] public string ReasonText => Loc.T(Reason);
    [JsonIgnore] public string ExcludedText => Loc.T(ExcludedReason);

    /// <summary>Used by screen readers for the row.</summary>
    public override string ToString() => Location;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class LeftoverScanResult
{
    public List<LeftoverItem> Removable { get; } = new();
    public List<LeftoverItem> Excluded { get; } = new();
    public List<string> Notes { get; } = new();
}

public sealed record RegistryRoot(RegistryHive Hive, RegistryView View, string SubKey);

/// <summary>
/// Finds files, folders and registry keys that can be reliably tied to an uninstalled app:
/// its registered install location, the folder of its uninstaller, and folders/keys whose names
/// exactly match the app (optionally under a folder/key exactly matching its publisher).
/// Anything shared with another installed app, protected, generic or reached through a link is excluded.
/// </summary>
public static class LeftoverScanner
{
    private static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public static IReadOnlyList<string> DefaultFolderRoots() => new[]
    {
        F(Environment.SpecialFolder.ProgramFiles), F(Environment.SpecialFolder.ProgramFilesX86),
        F(Environment.SpecialFolder.CommonApplicationData), F(Environment.SpecialFolder.ApplicationData),
        F(Environment.SpecialFolder.LocalApplicationData), Path.Combine(F(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        F(Environment.SpecialFolder.Programs), F(Environment.SpecialFolder.CommonPrograms),
    }.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static IReadOnlyList<string> DefaultShortcutRoots() => new[]
    {
        F(Environment.SpecialFolder.Programs), F(Environment.SpecialFolder.CommonPrograms),
        F(Environment.SpecialFolder.Desktop), F(Environment.SpecialFolder.CommonDesktopDirectory),
    }.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static IReadOnlyList<RegistryRoot> DefaultRegistryRoots() => new[]
    {
        new RegistryRoot(RegistryHive.CurrentUser, RegistryView.Registry64, "Software"),
        new RegistryRoot(RegistryHive.LocalMachine, RegistryView.Registry64, "SOFTWARE"),
        new RegistryRoot(RegistryHive.LocalMachine, RegistryView.Registry32, "SOFTWARE"),
    };

    public static LeftoverScanResult Scan(
        InstalledApp app, IReadOnlyList<InstalledApp> remainingApps, CancellationToken ct,
        IReadOnlyList<string>? folderRoots = null, IReadOnlyList<string>? shortcutRoots = null,
        IReadOnlyList<RegistryRoot>? registryRoots = null)
    {
        var result = new LeftoverScanResult();
        var variants = NameMatching.AppNameVariants(app.DisplayName, app.Publisher);
        var publisher = NameMatching.PublisherCompact(app.Publisher);
        if (variants.Count == 0)
        {
            result.Notes.Add("The app's name is too short or generic to match leftovers reliably, so only its registered install location was checked.");
        }

        var others = remainingApps.Where(o => !(o.Hive == app.Hive && o.View == app.View &&
                                                 string.Equals(o.KeyName, app.KeyName, StringComparison.OrdinalIgnoreCase))).ToList();
        var otherNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var o in others)
            foreach (var v in NameMatching.AppNameVariants(o.DisplayName, o.Publisher))
                otherNames.TryAdd(v, o.DisplayName);
        var otherLocations = others
            .Select(o => (o.DisplayName, Loc: PathSafety.TryCanonicalize(o.InstallLocation, out var c, out _) ? c : null))
            .Where(x => x.Loc != null && !ProtectedLocations.IsProtected(x.Loc!))
            .ToList();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folderCandidates = new List<(string Path, string Root, string Reason, bool StrongSource)>();

        // 1. Registered install location.
        if (PathSafety.TryCanonicalize(app.InstallLocation, out var installLoc, out _) && Directory.Exists(installLoc))
        {
            var parent = Path.GetDirectoryName(installLoc);
            if (parent != null) folderCandidates.Add((installLoc, parent, "Registered install location of the app.", true));
        }

        // 2. Folder that held the registered uninstaller or icon.
        foreach (var raw in new[] { ExtractExePath(app.UninstallString), ExtractExePath(app.DisplayIcon) })
        {
            if (raw == null || !PathSafety.TryCanonicalize(raw, out var exe, out _)) continue;
            var dir = Path.GetDirectoryName(exe);
            if (dir == null || !Directory.Exists(dir)) continue;
            if (!NameMatching.Matches(Path.GetFileName(dir), variants)) continue;
            var parent = Path.GetDirectoryName(dir);
            if (parent != null) folderCandidates.Add((dir, parent, "Folder that held the app's registered uninstaller, named after the app.", true));
        }

        // 3. Folders named after the app (or Publisher\App) in standard program and data locations.
        if (variants.Count > 0)
        {
            foreach (var rootRaw in folderRoots ?? DefaultFolderRoots())
            {
                ct.ThrowIfCancellationRequested();
                if (!PathSafety.TryCanonicalize(rootRaw, out var root, out _) || !Directory.Exists(root)) continue;
                foreach (var dir in SafeDirs(root))
                {
                    var name = Path.GetFileName(dir);
                    if (NameMatching.Matches(name, variants))
                        folderCandidates.Add((dir, root, $"Folder name \"{name}\" matches the app name.", false));
                    else if (publisher.Length > 0 && NameMatching.Compact(name) == publisher)
                        foreach (var sub in SafeDirs(dir))
                            if (NameMatching.Matches(Path.GetFileName(sub), variants))
                                folderCandidates.Add((sub, root, $"Folder \"{name}\\{Path.GetFileName(sub)}\" matches the app's publisher and name.", false));
                }
            }
        }

        // Folders: evaluate, parents first so children inside a removable folder are not listed twice.
        foreach (var c in folderCandidates.OrderBy(c => c.Path.Length))
        {
            ct.ThrowIfCancellationRequested();
            if (!PathSafety.TryCanonicalize(c.Path, out var path, out _) || !seen.Add(path)) continue;
            if (result.Removable.Any(r => r.Kind == LeftoverKind.Folder && PathSafety.IsStrictlyWithin(path, r.Path))) continue;
            var item = new LeftoverItem
            {
                Kind = LeftoverKind.Folder, Path = path, AllowedRoot = c.Root, Reason = c.Reason,
                RequiresAdmin = !PathSafety.IsWithin(path, F(Environment.SpecialFolder.UserProfile)),
            };
            item.ExcludedReason = ExcludeFolder(path, c.Root, otherNames, otherLocations, out long size, ct);
            item.Size = size;
            (item.ExcludedReason == null ? result.Removable : result.Excluded).Add(item);
        }

        // 4. Shortcuts named after the app.
        if (variants.Count > 0)
        {
            foreach (var rootRaw in shortcutRoots ?? DefaultShortcutRoots())
            {
                if (!PathSafety.TryCanonicalize(rootRaw, out var root, out _) || !Directory.Exists(root)) continue;
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(root, "*.lnk").ToList(); } catch { continue; }
                foreach (var file in files)
                {
                    if (!NameMatching.Matches(Path.GetFileNameWithoutExtension(file), variants)) continue;
                    if (!seen.Add(file)) continue;
                    var item = new LeftoverItem
                    {
                        Kind = LeftoverKind.File, Path = file, AllowedRoot = root,
                        Reason = "Shortcut named after the app.",
                        RequiresAdmin = !PathSafety.IsWithin(file, F(Environment.SpecialFolder.UserProfile)),
                        Size = SafeLength(file),
                    };
                    var stem = NameMatching.Compact(Path.GetFileNameWithoutExtension(file));
                    if (otherNames.TryGetValue(stem, out var other)) item.ExcludedReason = $"The name also matches the installed app \"{other}\".";
                    else if (PathSafety.IsReparsePoint(file)) item.ExcludedReason = "This is a link; excluded for safety.";
                    (item.ExcludedReason == null ? result.Removable : result.Excluded).Add(item);
                }
            }
        }

        // 5. Registry keys named after the app (or Publisher\App).
        if (variants.Count > 0)
        {
            foreach (var rr in registryRoots ?? DefaultRegistryRoots())
            {
                ct.ThrowIfCancellationRequested();
                foreach (var (subKey, reason) in RegistryCandidates(rr, variants, publisher))
                {
                    var item = new LeftoverItem
                    {
                        Kind = LeftoverKind.RegistryKey, Hive = rr.Hive, View = rr.View, Path = subKey, Reason = reason,
                        RequiresAdmin = rr.Hive == RegistryHive.LocalMachine,
                    };
                    var leaf = subKey[(subKey.LastIndexOf('\\') + 1)..];
                    if (!RegistryBackup.ValidateRemovableKey(rr.Hive, subKey, out var why)) item.ExcludedReason = why;
                    else if (otherNames.TryGetValue(NameMatching.Compact(leaf), out var other))
                        item.ExcludedReason = $"The name also matches the installed app \"{other}\".";
                    else if (IsRegisteredUninstallKey(subKey)) item.ExcludedReason = "Part of Windows' list of installed apps.";
                    var dup = result.Removable.Concat(result.Excluded).Any(x => x.Kind == LeftoverKind.RegistryKey && x.Hive == item.Hive &&
                        string.Equals(x.Path, item.Path, StringComparison.OrdinalIgnoreCase) &&
                        (item.Hive == RegistryHive.CurrentUser || x.View == item.View));
                    if (dup) continue;
                    (item.ExcludedReason == null ? result.Removable : result.Excluded).Add(item);
                }
            }
        }

        return result;
    }

    private static bool IsRegisteredUninstallKey(string subKey) =>
        subKey.Contains(@"\CurrentVersion\Uninstall", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(string SubKey, string Reason)> RegistryCandidates(RegistryRoot rr, IReadOnlyCollection<string> variants, string publisher)
    {
        var found = new List<(string, string)>();
        try
        {
            using var b = RegistryKey.OpenBaseKey(rr.Hive, rr.View);
            using var root = b.OpenSubKey(rr.SubKey);
            if (root == null) return found;
            foreach (var name in root.GetSubKeyNames())
            {
                if (NameMatching.Matches(name, variants))
                {
                    found.Add(($"{rr.SubKey}\\{name}", $"Key name \"{name}\" matches the app name."));
                }
                else if (publisher.Length > 0 && NameMatching.Compact(name) == publisher)
                {
                    using var pub = root.OpenSubKey(name);
                    if (pub == null) continue;
                    foreach (var sub in pub.GetSubKeyNames())
                        if (NameMatching.Matches(sub, variants))
                            found.Add(($"{rr.SubKey}\\{name}\\{sub}", $"Key \"{name}\\{sub}\" matches the app's publisher and name."));
                }
            }
        }
        catch { /* unreadable root */ }
        return found;
    }

    private static string? ExcludeFolder(string path, string root, Dictionary<string, string> otherNames,
        List<(string DisplayName, string? Loc)> otherLocations, out long size, CancellationToken ct)
    {
        size = 0;
        var prot = ProtectedLocations.Check(path);
        if (!prot.IsOk) return prot.Reason;
        if (!PathSafety.TryCanonicalize(root, out var canonRoot, out _) || !PathSafety.IsStrictlyWithin(path, canonRoot))
            return "Outside the locations leftovers are taken from.";
        if (PathSafety.FindLinkOnPath(canonRoot, path) is { } link) return $"Reached through a junction or symbolic link ({link}).";
        if (otherNames.TryGetValue(NameMatching.Compact(Path.GetFileName(path)), out var other))
            return $"The name also matches the installed app \"{other}\".";
        foreach (var (name, loc) in otherLocations)
            if (PathSafety.IsWithin(loc!, path) || PathSafety.IsWithin(path, loc!))
                return $"Shared with the installed app \"{name}\".";
        var (bytes, hasLinks) = MeasureFolder(path, ct);
        size = bytes;
        if (hasLinks) return "Contains junctions or symbolic links to other locations.";
        return null;
    }

    /// <summary>Total size of a folder without following links; reports whether any link was found inside.</summary>
    public static (long Bytes, bool HasLinks) MeasureFolder(string path, CancellationToken ct)
    {
        long total = 0;
        bool links = false;
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            List<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos().ToList(); }
            catch { continue; }
            foreach (var e in entries)
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0) { links = true; continue; }
                if (e is DirectoryInfo d) stack.Push(d.FullName);
                else if (e is FileInfo f) total += f.Length;
            }
        }
        return (total, links);
    }

    private static List<string> SafeDirs(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateDirectories()
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                .Select(d => d.FullName).ToList();
        }
        catch { return new List<string>(); }
    }

    private static long SafeLength(string file)
    {
        try { return new FileInfo(file).Length; } catch { return 0; }
    }

    /// <summary>Pulls the program path out of an uninstall string or icon reference without requiring it to exist.</summary>
    public static string? ExtractExePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }
        int idx = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) return text[..(idx + 4)];
        int comma = text.LastIndexOf(',');
        return comma > 0 ? text[..comma] : text;
    }
}

/// <summary>Removes selected leftovers: files and folders go to the Recycle Bin; registry keys are backed up first.</summary>
public static class LeftoverRemover
{
    public static OperationReport Remove(IReadOnlyList<LeftoverItem> items, string backupFolder, bool useRecycleBin, CancellationToken ct)
    {
        var report = new OperationReport();
        int n = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (ct.IsCancellationRequested) { report.Cancelled = true; report.NotProcessed = items.Count - i; break; }
            var item = items[i];
            if (item.ExcludedReason != null) { report.Add(ItemResult.Skip(item.Location, item.ExcludedReason)); continue; }
            report.Add(item.Kind == LeftoverKind.RegistryKey
                ? RemoveKey(item, backupFolder, ++n)
                : RemovePath(item, useRecycleBin, ct));
        }
        return report;
    }

    private static ItemResult RemovePath(LeftoverItem item, bool useRecycleBin, CancellationToken ct)
    {
        var verdict = PathSafety.ValidateTarget(item.Path, new[] { item.AllowedRoot });
        if (!verdict.IsOk) return ItemResult.Skip(item.Path, verdict.Check == PathCheck.NotFound ? "Already gone." : verdict.Reason);
        var path = verdict.CanonicalPath;
        long size = item.Size;
        bool isDir = Directory.Exists(path);
        if (isDir)
        {
            var (bytes, links) = LeftoverScanner.MeasureFolder(path, ct);
            if (links) return ItemResult.Skip(path, "Now contains junctions or symbolic links; left alone for safety.");
            size = bytes;
        }
        try
        {
            int code = 0;
            if (useRecycleBin) code = RecycleBin.Send(new[] { path });
            else if (isDir) Directory.Delete(path, recursive: true);
            else File.Delete(path);

            if (!Path.Exists(path))
                return useRecycleBin
                    ? new ItemResult { Location = path, Outcome = Outcome.Recycled, Bytes = size, Detail = "Moved to the Recycle Bin.", Recovery = "Recycle Bin (restore from there)" }
                    : new ItemResult { Location = path, Outcome = Outcome.Deleted, Bytes = size, Detail = "Deleted." };
            return ItemResult.Fail(path, code == 0
                ? "Some files are in use or need administrator permission; part of it may remain."
                : $"Windows could not move it to the Recycle Bin (code 0x{code:X}). Files may be in use.", size);
        }
        catch (UnauthorizedAccessException) { return ItemResult.Fail(path, "Permission denied.", size); }
        catch (Exception ex) { return ItemResult.Fail(path, ex.Message, size); }
    }

    private static ItemResult RemoveKey(LeftoverItem item, string backupFolder, int index)
    {
        var display = item.Location;
        if (!RegistryBackup.ValidateRemovableKey(item.Hive, item.Path, out var why)) return ItemResult.Skip(display, why);
        if (!RegistryBackup.KeyExists(item.Hive, item.View, item.Path)) return ItemResult.Skip(display, "Already gone.");

        Directory.CreateDirectory(backupFolder);
        var leaf = item.Path[(item.Path.LastIndexOf('\\') + 1)..];
        var safe = new string(leaf.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        var file = Path.Combine(backupFolder,
            $"{index:00} {RegistryBackup.HivePrefix(item.Hive)}{(item.View == RegistryView.Registry32 && item.Hive == RegistryHive.LocalMachine ? "-32" : "")} {safe}.reg");
        if (!RegistryBackup.TryExport(item.Hive, item.View, item.Path, file, out var err))
            return ItemResult.Skip(display, "The backup could not be made, so the key was kept: " + err);

        try
        {
            using var b = RegistryKey.OpenBaseKey(item.Hive, item.View);
            b.DeleteSubKeyTree(item.Path, throwOnMissingSubKey: false);
        }
        catch (UnauthorizedAccessException)
        { return new ItemResult { Location = display, Outcome = Outcome.Failed, Detail = "Permission denied. The key was kept; its backup was still saved.", Recovery = file }; }
        catch (Exception ex)
        { return new ItemResult { Location = display, Outcome = Outcome.Failed, Detail = ex.Message, Recovery = file }; }

        if (RegistryBackup.KeyExists(item.Hive, item.View, item.Path))
            return new ItemResult { Location = display, Outcome = Outcome.Failed, Detail = "The key is still there after removal.", Recovery = file };
        return new ItemResult
        {
            Location = display, Outcome = Outcome.BackedUpAndDeleted, Detail = "Backed up, then removed.",
            Recovery = file, Is32BitRegistry = item.View == RegistryView.Registry32,
        };
    }
}
