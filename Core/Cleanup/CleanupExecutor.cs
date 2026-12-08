using PcMaintenanceStudio.Core.Plans;

namespace PcMaintenanceStudio.Core.Cleanup;

public readonly record struct CleanupProgress(int Done, int Total, string Current);

/// <summary>
/// Removes scanned files. Every file is revalidated immediately before acting: still inside an
/// allowed root, not protected, not reached through a link, unchanged since the scan, and not in use.
/// Only files verified gone are counted.
/// </summary>
public static class CleanupExecutor
{
    private const int BatchSize = 64;

    public static OperationReport Clean(CategoryScan scan, CleanupMethod method, IProgress<CleanupProgress>? progress, CancellationToken ct, ICleanupJournal? journal = null)
    {
        var category = scan.Category;
        var report = new OperationReport();

        if (category.IsRecycleBin) return EmptyRecycleBin(ct, journal);
        if (category.AlwaysPermanent) method = CleanupMethod.Permanent;

        var batch = new List<(ScannedFile File, string Canon)>();
        var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int total = scan.Files.Count;

        for (int i = 0; i < total; i++)
        {
            if (ct.IsCancellationRequested)
            {
                report.Cancelled = true;
                report.NotProcessed = total - i;
                break;
            }
            var f = scan.Files[i];
            if (i % 25 == 0) progress?.Report(new CleanupProgress(i, total, f.Path));

            var item = Prepare(f, category, out var canon);
            if (item != null) { report.Add(item); journal?.Outcome(item); continue; }

            if (method == CleanupMethod.Permanent)
            {
                journal?.Intent(new[] { canon });
                var deleted = DeletePermanently(canon, f.Size);
                report.Add(deleted);
                journal?.Outcome(deleted);
                if (report.Items[^1].Outcome == Outcome.Deleted) touchedDirs.Add(Path.GetDirectoryName(canon)!);
            }
            else
            {
                batch.Add((f, canon));
                if (batch.Count >= BatchSize) FlushRecycle(batch, report, touchedDirs, journal);
            }
        }
        FlushRecycle(batch, report, touchedDirs, journal);
        int removedDirs = RemoveEmptyDirectories(touchedDirs, category.Roots);
        report.EmptyFoldersRemoved += removedDirs;
        progress?.Report(new CleanupProgress(total, total, ""));
        return report;
    }

    /// <summary>Revalidates one file. Returns a skip/failure result, or null when it is safe to remove.</summary>
    internal static ItemResult? Prepare(ScannedFile f, CleanupCategory category, out string canon)
    {
        canon = f.Path;
        var verdict = PathSafety.ValidateTarget(f.Path, category.Roots);
        if (!verdict.IsOk)
            return ItemResult.Skip(f.Path, verdict.Check == PathCheck.NotFound ? "Already gone." : verdict.Reason);
        canon = verdict.CanonicalPath;

        FileInfo fi;
        try { fi = new FileInfo(canon); fi.Refresh(); }
        catch (Exception ex) { return ItemResult.Fail(canon, ex.Message); }
        if (!fi.Exists) return ItemResult.Skip(canon, "Already gone.");
        var attrs = fi.Attributes;
        if ((attrs & FileAttributes.ReparsePoint) != 0) return ItemResult.Skip(canon, "This is a link; skipped for safety.", f.Size);
        if ((attrs & FileAttributes.Directory) != 0) return ItemResult.Skip(canon, "Changed into a folder since the scan.");
        if (fi.Length != f.Size || fi.LastWriteTimeUtc != f.LastWriteUtc)
            return ItemResult.Skip(canon, "Changed since the scan; scan again to include it.", fi.Length);
        if ((attrs & FileAttributes.ReadOnly) != 0) return ItemResult.Skip(canon, "Read-only file; left alone.", f.Size);
        if ((attrs & FileAttributes.System) != 0) return ItemResult.Skip(canon, "System file; left alone.", f.Size);

        var lockState = ProbeLock(canon);
        if (lockState != null) return ItemResult.Skip(canon, lockState, f.Size);
        return null;
    }

    /// <summary>null when the file can be opened exclusively; otherwise why not.</summary>
    internal static string? ProbeLock(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return null;
        }
        catch (UnauthorizedAccessException) { return "Permission denied (administrator permission may be needed)."; }
        catch (FileNotFoundException) { return "Already gone."; }
        catch (DirectoryNotFoundException) { return "Already gone."; }
        catch (IOException ex) when (IsSharingViolation(ex)) { return "In use by another program; close it and try again."; }
        catch (IOException ex) { return "Could not open the file: " + ex.Message; }
    }

    private static bool IsSharingViolation(IOException ex)
    {
        int code = ex.HResult & 0xFFFF;
        return code is 32 or 33;
    }

    private static ItemResult DeletePermanently(string path, long size)
    {
        try
        {
            File.Delete(path);
            if (File.Exists(path)) return ItemResult.Fail(path, "Windows reported success but the file is still there.", size);
            return new ItemResult { Location = path, Outcome = Outcome.Deleted, Bytes = size, Detail = "Deleted." };
        }
        catch (UnauthorizedAccessException) { return ItemResult.Fail(path, "Permission denied.", size); }
        catch (IOException ex) when (IsSharingViolation(ex)) { return ItemResult.Skip(path, "In use by another program.", size); }
        catch (Exception ex) { return ItemResult.Fail(path, ex.Message, size); }
    }

    private static void FlushRecycle(List<(ScannedFile File, string Canon)> batch, OperationReport report, HashSet<string> touchedDirs, ICleanupJournal? journal)
    {
        if (batch.Count == 0) return;
        journal?.Intent(batch.Select(b => b.Canon).ToList());
        RecycleBin.Send(batch.Select(b => b.Canon));
        foreach (var (file, canon) in batch)
        {
            int code = 0;
            if (File.Exists(canon)) code = RecycleBin.Send(new[] { canon }); // retry individually after a batch abort
            if (!File.Exists(canon))
            {
                report.Add(new ItemResult
                {
                    Location = canon, Outcome = Outcome.Recycled, Bytes = file.Size,
                    Detail = "Moved to the Recycle Bin.", Recovery = "Recycle Bin (restore from there)",
                });
                touchedDirs.Add(Path.GetDirectoryName(canon)!);
            }
            else
            {
                report.Add(ItemResult.Fail(canon, $"Windows could not move it to the Recycle Bin (code 0x{code:X}).", file.Size));
            }
            journal?.Outcome(report.Items[^1]);
        }
        batch.Clear();
    }

    /// <summary>Removes folders emptied by this cleanup (never the allowed roots themselves).</summary>
    private static int RemoveEmptyDirectories(HashSet<string> touched, IReadOnlyList<string> roots)
    {
        int removed = 0;
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in touched)
        {
            var cur = d;
            while (!string.IsNullOrEmpty(cur))
            {
                var v = PathSafety.ValidateTarget(cur, roots);
                if (!v.IsOk) break;
                candidates.Add(v.CanonicalPath);
                cur = Path.GetDirectoryName(cur);
            }
        }
        foreach (var dir in candidates.OrderByDescending(d => d.Length))
        {
            try
            {
                if (!PathSafety.ValidateTarget(dir, roots).IsOk) continue;
                if (Directory.EnumerateFileSystemEntries(dir).Any()) continue;
                Directory.Delete(dir, recursive: false);
                removed++;
            }
            catch { /* in use or not empty: leave it */ }
        }
        return removed;
    }

    private static OperationReport EmptyRecycleBin(CancellationToken ct, ICleanupJournal? journal)
    {
        var report = new OperationReport();
        if (ct.IsCancellationRequested) { report.Cancelled = true; return report; }
        var (before, countBefore) = RecycleBin.Query();
        if (countBefore == 0)
        {
            report.Add(ItemResult.Skip("Recycle Bin", "Already empty."));
            journal?.Outcome(report.Items[0]);
            return report;
        }
        journal?.Intent(new[] { "Recycle Bin (all drives)" });
        int hr = RecycleBin.Empty();
        var (after, countAfter) = RecycleBin.Query();
        long freed = Math.Max(0, before - after);
        if (countAfter < countBefore)
            report.Add(new ItemResult
            {
                Location = "Recycle Bin (all drives)", Outcome = Outcome.Deleted, Bytes = freed,
                Detail = $"Permanently deleted {countBefore - countAfter:N0} items.",
            });
        if (countAfter > 0)
            report.Add(ItemResult.Fail("Recycle Bin (all drives)",
                $"{countAfter:N0} items could not be deleted (code 0x{hr:X}). They may be in use.", after));
        foreach (var r in report.Items) journal?.Outcome(r);
        return report;
    }
}
