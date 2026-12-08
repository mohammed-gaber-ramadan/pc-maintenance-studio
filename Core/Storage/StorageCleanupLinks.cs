using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core.Storage;

/// <summary>A storage finding recognised as (part of) an existing Disk Cleanup category. Links only point there; they add no removal scope.</summary>
public sealed record CleanupLink(string CategoryId, string CategoryName, string Root, bool FolderIsInsideCategory);

public static class StorageCleanupLinks
{
    public static List<CleanupLink> For(string folder, IEnumerable<CleanupCategory> categories)
    {
        var links = new List<CleanupLink>();
        if (!PathSafety.TryCanonicalize(folder, out var path, out _)) return links;
        foreach (var c in categories)
        {
            if (c.IsRecycleBin)
            {
                var name = Path.GetFileName(path);
                if (name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase))
                    links.Add(new CleanupLink(c.Id, c.Name, path, true));
                continue;
            }
            foreach (var raw in c.Roots)
            {
                if (!PathSafety.TryCanonicalize(raw, out var root, out _)) continue;
                if (PathSafety.IsWithin(path, root)) { links.Add(new CleanupLink(c.Id, c.Name, root, true)); break; }
                if (PathSafety.IsStrictlyWithin(root, path)) { links.Add(new CleanupLink(c.Id, c.Name, root, false)); break; }
            }
        }
        return links;
    }
}
