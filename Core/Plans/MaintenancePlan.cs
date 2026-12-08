using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core.Plans;

/// <summary>One exact item in a cleanup plan.</summary>
public sealed class PlanItem
{
    public int Index { get; init; }
    public required string CategoryId { get; init; }
    public required string Path { get; init; }
    public long Size { get; init; }
    public DateTime LastWriteUtc { get; init; }
    /// <summary>False when the item can't be cleaned as it is now; <see cref="Why"/> says why (English, shown translated).</summary>
    public bool Eligible { get; init; }
    public string Why { get; init; } = "";
    /// <summary>For eligible items: anything worth knowing (English), e.g. that the administrator helper checks it.</summary>
    public string Note { get; init; } = "";
    /// <summary>Ticked in the review. Only eligible items can be included.</summary>
    public bool Included { get; set; }
    public bool IsRecycleBinEmptying { get; init; }
}

/// <summary>A category taking part in the plan, with what it means for recovery.</summary>
public sealed class PlanCategory
{
    public required CleanupCategory Category { get; init; }
    public long RecycleBinItems { get; init; }
}

/// <summary>
/// A reviewable cleanup plan: the exact items, why each is proposed, how it will be removed, what can be
/// recovered, and estimates. Execution revalidates every item and touches only included, eligible items.
/// A plan can be executed once.
/// </summary>
public sealed class MaintenancePlan
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public CleanupMethod Method { get; init; }
    public List<PlanCategory> Categories { get; init; } = new();
    public List<PlanItem> Items { get; init; } = new();

    public IEnumerable<PlanItem> ToExecute => Items.Where(i => i.Eligible && i.Included);
    public int EligibleCount => Items.Count(i => i.Eligible);
    public int NotEligibleCount => Items.Count(i => !i.Eligible);

    public CleanupMethod MethodFor(CleanupCategory c) => c.AlwaysPermanent ? CleanupMethod.Permanent : Method;

    /// <summary>Estimated space freed as soon as the plan runs (permanent deletes and emptying the Recycle Bin).</summary>
    public long EstimatedFreedNow => ToExecute.Where(i => MethodFor(CategoryOf(i)) == CleanupMethod.Permanent).Sum(i => i.Size);

    /// <summary>Estimated bytes moved to the Recycle Bin: recoverable, and freed only when the Recycle Bin is emptied.</summary>
    public long EstimatedRecycled => ToExecute.Where(i => MethodFor(CategoryOf(i)) == CleanupMethod.RecycleBin).Sum(i => i.Size);

    public bool AnyPermanent => ToExecute.Any(i => MethodFor(CategoryOf(i)) == CleanupMethod.Permanent);

    public CleanupCategory CategoryOf(PlanItem i) => Categories.First(c => c.Category.Id == i.CategoryId).Category;

    /// <summary>How an item can be recovered after the plan runs (English).</summary>
    public string RecoveryFor(PlanItem i) => MethodFor(CategoryOf(i)) == CleanupMethod.RecycleBin
        ? "Restore from History or the Recycle Bin"
        : "None: deleted permanently";

    public string MethodTextFor(PlanItem i) => i.IsRecycleBinEmptying
        ? "Empty the Recycle Bin (permanent)"
        : MethodFor(CategoryOf(i)) == CleanupMethod.RecycleBin ? "Move to Recycle Bin" : "Delete permanently";
}

public static class PlanBuilder
{
    /// <summary>
    /// Builds a plan from scan results. Each item is checked read-only now (still exists, unchanged since the scan,
    /// inside its category's folders, not protected, not behind a link, not read-only or a system file). Files in
    /// use are detected when cleaning and skipped then.
    /// </summary>
    public static MaintenancePlan Build(IEnumerable<CategoryScan> scans, CleanupMethod method, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var plan = new MaintenancePlan { Method = method };
        int index = 0;
        bool isAdmin = AppPaths.IsAdministrator();
        foreach (var scan in scans)
        {
            plan.Categories.Add(new PlanCategory { Category = scan.Category, RecycleBinItems = scan.RecycleBinItems });
            if (scan.Category.IsRecycleBin)
            {
                plan.Items.Add(new PlanItem
                {
                    Index = index++, CategoryId = scan.Category.Id, Path = "Recycle Bin (all drives)", Size = scan.TotalBytes,
                    Eligible = scan.RecycleBinItems > 0, Why = scan.RecycleBinItems > 0 ? "" : "Already empty.",
                    Included = scan.RecycleBinItems > 0, IsRecycleBinEmptying = true,
                });
                continue;
            }
            bool viaHelper = scan.Category.RequiresAdmin && !isAdmin;
            foreach (var f in scan.Files)
            {
                ct.ThrowIfCancellationRequested();
                var why = viaHelper ? CheckContainment(f, scan.Category) : Check(f, scan.Category);
                plan.Items.Add(new PlanItem
                {
                    Index = index++, CategoryId = scan.Category.Id, Path = f.Path, Size = f.Size, LastWriteUtc = f.LastWriteUtc,
                    Eligible = why == null, Why = why ?? "", Included = why == null,
                    Note = viaHelper && why == null ? "Checked again by the administrator helper when cleaning." : "",
                });
                if (index % 500 == 0) progress?.Report(index);
            }
        }
        return plan;
    }

    /// <summary>Path rules only (exact local path strictly inside the category's folders, not protected), for items the elevated helper will fully revalidate.</summary>
    public static string? CheckContainment(ScannedFile f, CleanupCategory category)
    {
        if (!PathSafety.TryCanonicalize(f.Path, out var canon, out var reason)) return reason;
        bool inside = category.Roots.Any(r => PathSafety.TryCanonicalize(r, out var root, out _) && PathSafety.IsStrictlyWithin(canon, root));
        if (!inside) return "Outside the locations this operation may change.";
        var prot = ProtectedLocations.Check(canon);
        return prot.IsOk ? null : prot.Reason;
    }

    /// <summary>null when the file is eligible now; otherwise the reason (English).</summary>
    public static string? Check(ScannedFile f, CleanupCategory category)
    {
        var verdict = PathSafety.ValidateTarget(f.Path, category.Roots);
        if (!verdict.IsOk) return verdict.Check == PathCheck.NotFound ? "Already gone." : verdict.Reason;
        try
        {
            var fi = new FileInfo(verdict.CanonicalPath);
            if (!fi.Exists) return "Already gone.";
            var a = fi.Attributes;
            if ((a & FileAttributes.ReparsePoint) != 0) return "This is a link; skipped for safety.";
            if (fi.Length != f.Size || fi.LastWriteTimeUtc != f.LastWriteUtc) return "Changed since the scan; scan again to include it.";
            if ((a & FileAttributes.ReadOnly) != 0) return "Read-only file; left alone.";
            if ((a & FileAttributes.System) != 0) return "System file; left alone.";
        }
        catch (UnauthorizedAccessException) { return "Permission denied (administrator permission may be needed)."; }
        catch (Exception ex) { return "Could not check the file: " + ex.Message; }
        return null;
    }
}
