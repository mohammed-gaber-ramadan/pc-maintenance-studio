namespace PcMaintenanceStudio.Core.Storage;

/// <summary>How one folder changed between two snapshots.</summary>
public sealed record FolderGrowth(string Path, long Before, long After, bool BeforeKnown, bool AfterKnown)
{
    public long Delta => After - Before;
    /// <summary>Growth not explained by the more specific growing folders listed below it.</summary>
    public long Unexplained { get; init; }
}

/// <summary>Where a volume's change in used space came from, as far as the two snapshots can tell.</summary>
public sealed class GrowthExplanation
{
    public required StorageSnapshot Older { get; init; }
    public required StorageSnapshot Newer { get; init; }
    /// <summary>Change in used space on the whole volume (positive = less free space).</summary>
    public long VolumeUsedChange { get; init; }
    /// <summary>Change in the scanned location's measured size.</summary>
    public long ScannedChange { get; init; }
    /// <summary>Part of the volume change the scanned folders don't explain.</summary>
    public long Unaccounted => VolumeUsedChange - ScannedChange;
    public bool SameVolume { get; init; }
    public bool SameRoot { get; init; }
    /// <summary>Most specific folders that grew, largest first.</summary>
    public List<FolderGrowth> TopGrowing { get; init; } = new();
    public List<FolderGrowth> TopShrinking { get; init; } = new();
    /// <summary>Plain reasons the remaining difference can't be attributed.</summary>
    public List<string> UnaccountedReasons { get; init; } = new();
}

public static class SnapshotComparison
{
    /// <summary>A folder whose biggest subfolder carries at least this share of its growth passes the growth on to that subfolder.</summary>
    public const double DominantShare = 0.8;
    /// <summary>A folder is listed only when at least this share of its growth is not already explained by listed subfolders.</summary>
    public const double ResidualShare = 0.5;

    public static GrowthExplanation Compare(StorageSnapshot a, StorageSnapshot b, int top = 10)
    {
        var (older, newer) = a.CreatedUtc <= b.CreatedUtc ? (a, b) : (b, a);
        bool sameRoot = string.Equals(older.RootPath, newer.RootPath, StringComparison.OrdinalIgnoreCase);
        bool sameVolume = older.VolumeSerial != 0 && older.VolumeSerial == newer.VolumeSerial;

        var before = older.FolderSizes.ToDictionary(f => f.Path, f => f.Allocated, StringComparer.OrdinalIgnoreCase);
        var after = newer.FolderSizes.ToDictionary(f => f.Path, f => f.Allocated, StringComparer.OrdinalIgnoreCase);
        var paths = new HashSet<string>(before.Keys, StringComparer.OrdinalIgnoreCase);
        paths.UnionWith(after.Keys);

        var growth = new Dictionary<string, FolderGrowth>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            bool bk = before.TryGetValue(p, out var bv), ak = after.TryGetValue(p, out var av);
            growth[p] = new FolderGrowth(p, bv, av, bk, ak);
        }

        var grew = Rank(growth, sign: 1, top);
        var shrank = Rank(growth, sign: -1, top);

        var reasons = new List<string>();
        if (!sameRoot) reasons.Add("The two snapshots cover different locations.");
        if (!sameVolume) reasons.Add("The snapshots don't come from the same volume, so its free space can't be compared.");
        if (!older.WholeDrive || !newer.WholeDrive) reasons.Add("Only part of the drive was scanned; changes elsewhere on the drive are not attributed.");
        if (older.InaccessibleFolders + newer.InaccessibleFolders > 0)
            reasons.Add("Some folders could not be read without administrator permission (for example System Volume Information, which holds restore points and shadow copies).");
        reasons.Add("Windows keeps some space outside any folder (file system metadata, the change journal, restore points).");
        reasons.Add("Small files are estimated by rounding up to the drive's cluster size.");
        if (older.KeptFolderMinimum > 0)
            reasons.Add("Folders smaller than 1 MB are not kept in snapshots; growth from below that size is approximate.");
        if (!older.Complete || !newer.Complete) reasons.Add("At least one snapshot comes from a cancelled scan and is partial.");

        return new GrowthExplanation
        {
            Older = older, Newer = newer, SameRoot = sameRoot, SameVolume = sameVolume,
            VolumeUsedChange = sameVolume ? newer.VolumeUsed - older.VolumeUsed : 0,
            ScannedChange = newer.ScannedAllocated - older.ScannedAllocated,
            TopGrowing = grew, TopShrinking = shrank, UnaccountedReasons = reasons,
        };
    }

    /// <summary>
    /// Ranks the most specific folders that explain the change. Growth flows down to a subfolder that carries
    /// most of it (<see cref="DominantShare"/>); a folder whose growth is mostly explained by already-listed
    /// subfolders is not listed again (<see cref="ResidualShare"/>).
    /// </summary>
    public static List<FolderGrowth> Rank(IReadOnlyDictionary<string, FolderGrowth> all, int sign, int top)
    {
        // Children of each folder, among the folders known to either snapshot.
        var children = new Dictionary<string, List<FolderGrowth>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in all.Values)
        {
            var parent = Path.GetDirectoryName(g.Path);
            if (parent == null || !all.ContainsKey(parent)) continue;
            if (!children.TryGetValue(parent, out var l)) children[parent] = l = new();
            l.Add(g);
        }
        long Signed(FolderGrowth g) => sign * g.Delta;

        // Deepest first, so each folder knows how much of its growth listed descendants already explain.
        var explained = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var listed = new List<FolderGrowth>();
        foreach (var g in all.Values.OrderByDescending(g => g.Path.Count(c => c == '\\')).ThenBy(g => g.Path, StringComparer.OrdinalIgnoreCase))
        {
            long d = Signed(g);
            var kids = children.TryGetValue(g.Path, out var k) ? k : new List<FolderGrowth>();
            long fromKids = kids.Sum(c => explained.TryGetValue(c.Path, out var e) ? e : 0);
            if (d <= 0) { explained[g.Path] = Math.Min(Math.Max(fromKids, 0), Math.Max(d, 0)); continue; }
            long dominant = kids.Count == 0 ? 0 : kids.Max(Signed);
            bool passesDown = dominant >= DominantShare * d;
            long residual = d - fromKids;
            if (!passesDown && residual >= ResidualShare * d)
            {
                listed.Add(g with { Unexplained = residual });
                explained[g.Path] = d;
            }
            else explained[g.Path] = Math.Min(d, fromKids);
        }
        return listed.OrderByDescending(Signed).ThenBy(g => g.Path, StringComparer.OrdinalIgnoreCase).Take(top).ToList();
    }
}
