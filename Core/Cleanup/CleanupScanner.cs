using System.IO.Enumeration;

namespace PcMaintenanceStudio.Core.Cleanup;

public sealed class ScannedFile
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public DateTime LastWriteUtc { get; set; }
}

public sealed class CategoryScan
{
    public CategoryScan(CleanupCategory category) => Category = category;
    public CleanupCategory Category { get; }
    public List<ScannedFile> Files { get; } = new();
    public long TotalBytes { get; set; }
    public long RecycleBinItems { get; set; }
    public int Inaccessible { get; set; }
    public int LinksSkipped { get; set; }
    public int TooRecent { get; set; }
    public int ProtectedSkipped { get; set; }
    public string? Error { get; set; }
    public int ItemCount => Category.IsRecycleBin ? (int)Math.Min(int.MaxValue, RecycleBinItems) : Files.Count;
}

/// <summary>Read-only scan. Never follows junctions or symbolic links.</summary>
public static class CleanupScanner
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public static CategoryScan Scan(CleanupCategory category, CancellationToken ct, DateTime? nowUtc = null)
    {
        var scan = new CategoryScan(category);
        if (category.IsRecycleBin)
        {
            var (bytes, count) = RecycleBin.Query();
            scan.TotalBytes = bytes;
            scan.RecycleBinItems = count;
            return scan;
        }

        var now = nowUtc ?? DateTime.UtcNow;
        foreach (var raw in category.Roots)
        {
            ct.ThrowIfCancellationRequested();
            if (!PathSafety.TryCanonicalize(raw, out var root, out var reason)) { scan.Error = reason; continue; }
            if (!Directory.Exists(root)) continue;
            if (PathSafety.IsReparsePoint(root)) { scan.LinksSkipped++; continue; }
            Walk(root, category, scan, now, ct);
        }
        scan.TotalBytes = scan.Files.Sum(f => f.Size);
        return scan;
    }

    private static void Walk(string root, CleanupCategory category, CategoryScan scan, DateTime now, CancellationToken ct)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            IEnumerator<FileSystemInfo> e;
            try { e = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", Options).GetEnumerator(); }
            catch { scan.Inaccessible++; continue; }

            using (e)
            {
                while (true)
                {
                    FileSystemInfo info;
                    try
                    {
                        if (!e.MoveNext()) break;
                        info = e.Current;
                    }
                    catch { scan.Inaccessible++; break; }

                    var attrs = info.Attributes;
                    if ((attrs & FileAttributes.ReparsePoint) != 0) { scan.LinksSkipped++; continue; }
                    if ((attrs & FileAttributes.Directory) != 0)
                    {
                        if (category.Recursive) pending.Push(info.FullName);
                        continue;
                    }
                    if (category.SearchPattern != "*" && !FileSystemName.MatchesSimpleExpression(category.SearchPattern, info.Name))
                        continue;
                    if ((attrs & FileAttributes.System) != 0) { scan.ProtectedSkipped++; continue; }

                    var fi = (FileInfo)info;
                    var written = fi.LastWriteTimeUtc;
                    if (category.MinimumAge > TimeSpan.Zero && now - written < category.MinimumAge) { scan.TooRecent++; continue; }
                    scan.Files.Add(new ScannedFile { Path = fi.FullName, Size = fi.Length, LastWriteUtc = written });
                }
            }
        }
    }
}
