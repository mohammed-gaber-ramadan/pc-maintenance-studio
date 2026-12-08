using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core.Plans;

/// <summary>
/// Runs a confirmed plan once: only included, eligible items, each revalidated immediately before it is acted on
/// (by <see cref="CleanupExecutor"/> here, or by the elevated helper for protected categories), with every intent
/// and outcome written to a durable <see cref="OperationJournal"/>.
/// </summary>
public static class PlanExecutor
{
    public static CategoryScan ScanFor(MaintenancePlan plan, CleanupCategory category)
    {
        var scan = new CategoryScan(category);
        foreach (var i in plan.ToExecute.Where(i => i.CategoryId == category.Id && !i.IsRecycleBinEmptying))
            scan.Files.Add(new ScannedFile { Path = i.Path, Size = i.Size, LastWriteUtc = i.LastWriteUtc });
        scan.TotalBytes = scan.Files.Sum(f => f.Size);
        return scan;
    }

    public static async Task<OperationReport> ExecuteAsync(
        MaintenancePlan plan, string title,
        Func<ElevatedJob, CancellationToken, Task<OperationReport?>> elevate,
        Action<string, CleanupProgress>? progress, CancellationToken ct,
        Func<OperationJournal, ICleanupJournal>? wrapJournal = null)
    {
        var report = new OperationReport();
        var journal = OperationJournal.Start(plan, title);
        var sink = wrapJournal?.Invoke(journal) ?? journal;
        bool isAdmin = AppPaths.IsAdministrator();
        var adminParts = new List<CleanupPart>();
        try
        {
            foreach (var pc in plan.Categories)
            {
                var category = pc.Category;
                var items = plan.ToExecute.Where(i => i.CategoryId == category.Id).ToList();
                if (items.Count == 0) continue;
                if (ct.IsCancellationRequested)
                {
                    report.Cancelled = true;
                    report.NotProcessed += items.Count;
                    continue;
                }
                if (category.RequiresAdmin && !isAdmin)
                {
                    adminParts.Add(new CleanupPart { CategoryId = category.Id, Files = ScanFor(plan, category).Files });
                    continue;
                }
                var scan = category.IsRecycleBin ? new CategoryScan(category) : ScanFor(plan, category);
                var method = plan.MethodFor(category);
                var prog = progress == null ? null : new SyncProgress(p => progress(category.Name, p));
                var part = await StaTask.Run(() => CleanupExecutor.Clean(scan, method, prog, ct, sink));
                report.Merge(part);
            }

            if (adminParts.Count > 0)
            {
                if (ct.IsCancellationRequested)
                {
                    report.Cancelled = true;
                    report.NotProcessed += adminParts.Sum(p => p.Files.Count);
                }
                else
                {
                    sink.Intent(adminParts.SelectMany(p => p.Files.Select(f => f.Path)).ToList());
                    var elevated = await elevate(new ElevatedJob { Kind = "cleanup", Method = plan.Method, Cleanups = adminParts }, ct);
                    if (elevated == null)
                    {
                        foreach (var p in adminParts)
                        {
                            var name = plan.Categories.First(c => c.Category.Id == p.CategoryId).Category.Name;
                            report.Add(ItemResult.Skip(name, $"Administrator permission was declined; {p.Files.Count:N0} files were not touched."));
                        }
                    }
                    else
                    {
                        foreach (var r in elevated.Items) sink.Outcome(r);
                        report.Merge(elevated);
                    }
                }
            }
            journal.Complete(report.Cancelled);
            return report;
        }
        catch (Exception ex)
        {
            // Stop as a crash would: leave the journal open-ended and let recovery report the true state.
            journal.Dispose();
            var recovered = JournalRecovery.Recover(plan.Id).FirstOrDefault()?.Report ?? report;
            recovered.Notes.Add("The cleanup stopped because of an error: " + ex.Message);
            return recovered;
        }
    }

    /// <summary>Reports on the calling thread (the STA worker), so progress order is kept.</summary>
    private sealed class SyncProgress(Action<CleanupProgress> report) : IProgress<CleanupProgress>
    {
        public void Report(CleanupProgress value) => report(value);
    }
}
