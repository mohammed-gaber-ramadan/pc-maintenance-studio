using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Core.Plans;

namespace PcMaintenanceStudio.Tests;

public sealed class PlanTests : IDisposable
{
    private readonly TempFixture _fx = new();
    private readonly string _oldData = AppPaths.DataRoot;

    public PlanTests() => AppPaths.DataRoot = _fx.Dir("appdata");

    public void Dispose()
    {
        AppPaths.DataRoot = _oldData;
        _fx.Dispose();
    }

    private CleanupCategory Category(string folder) => new()
    {
        Id = "fixture", Name = "Fixture files", Group = "Test", Description = "Disposable test files.", Roots = new[] { Path.Combine(_fx.Root, folder) },
    };

    private static Task<OperationReport?> NoElevation(ElevatedJob job, CancellationToken ct) => Task.FromResult<OperationReport?>(null);

    private (MaintenancePlan Plan, List<string> Files) MakePlan(string folder, int count, CleanupMethod method)
    {
        var files = Enumerable.Range(1, count).Select(i => _fx.File($@"{folder}\f{i}.bin", 1000 * i)).ToList();
        var scan = CleanupScanner.Scan(Category(folder), CancellationToken.None);
        return (PlanBuilder.Build(new[] { scan }, method), files);
    }

    [Fact]
    public void Plan_lists_exact_items_with_eligibility_estimates_and_recovery()
    {
        var a = _fx.File(@"p\ok.bin", 4000);
        var ro = _fx.File(@"p\readonly.bin", 500);
        var changed = _fx.File(@"p\changed.bin", 700);
        var gone = _fx.File(@"p\gone.bin", 900);
        var scan = CleanupScanner.Scan(Category("p"), CancellationToken.None);
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        File.AppendAllText(changed, "more");
        File.Delete(gone);
        try
        {
            var plan = PlanBuilder.Build(new[] { scan }, CleanupMethod.RecycleBin);
            Assert.Equal(4, plan.Items.Count);
            Assert.True(plan.Items.Single(i => i.Path == a).Eligible);
            Assert.Equal("Read-only file; left alone.", plan.Items.Single(i => i.Path == ro).Why);
            Assert.Equal("Changed since the scan; scan again to include it.", plan.Items.Single(i => i.Path == changed).Why);
            Assert.Equal("Already gone.", plan.Items.Single(i => i.Path == gone).Why);
            Assert.All(plan.Items.Where(i => !i.Eligible), i => Assert.False(i.Included));
            Assert.Equal(4000, plan.EstimatedRecycled);
            Assert.Equal(0, plan.EstimatedFreedNow);
            Assert.Equal("Restore from History or the Recycle Bin", plan.RecoveryFor(plan.Items[0]));

            var permanent = PlanBuilder.Build(new[] { scan }, CleanupMethod.Permanent);
            Assert.Equal(4000, permanent.EstimatedFreedNow);
            Assert.Equal("None: deleted permanently", permanent.RecoveryFor(permanent.Items[0]));
        }
        finally { File.SetAttributes(ro, FileAttributes.Normal); }
    }

    [Fact]
    public async Task Only_confirmed_eligible_items_are_executed()
    {
        var (plan, files) = MakePlan("x", 4, CleanupMethod.Permanent);
        plan.Items.Single(i => i.Path == files[1]).Included = false;   // the person unticked f2
        var report = await PlanExecutor.ExecuteAsync(plan, "test", NoElevation, null, CancellationToken.None);
        Assert.False(File.Exists(files[0]));
        Assert.True(File.Exists(files[1]));
        Assert.False(File.Exists(files[2]));
        Assert.False(File.Exists(files[3]));
        Assert.Equal(3, report.Succeeded);
        Assert.Equal(1000 + 3000 + 4000, report.BytesFreed);
        Assert.DoesNotContain(report.Items, i => i.Location == files[1]);
        Assert.Empty(JournalRecovery.Recover());                         // completed runs leave nothing to recover
    }

    [Fact]
    public async Task A_plan_can_run_only_once()
    {
        var (plan, _) = MakePlan("once", 1, CleanupMethod.Permanent);
        await PlanExecutor.ExecuteAsync(plan, "first", NoElevation, null, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => PlanExecutor.ExecuteAsync(plan, "again", NoElevation, null, CancellationToken.None));
    }

    [Fact]
    public async Task Item_changed_after_review_is_revalidated_and_skipped()
    {
        var (plan, files) = MakePlan("late", 2, CleanupMethod.Permanent);
        File.AppendAllText(files[0], "changed after the plan was confirmed");
        var report = await PlanExecutor.ExecuteAsync(plan, "test", NoElevation, null, CancellationToken.None);
        Assert.True(File.Exists(files[0]));
        Assert.Equal(Outcome.Skipped, report.Items.Single(i => i.Location == files[0]).Outcome);
        Assert.Equal(Outcome.Deleted, report.Items.Single(i => i.Location == files[1]).Outcome);
    }

    /// <summary>Crashes right after the third intent is on disk, before that file is touched.</summary>
    private sealed class CrashingJournal(ICleanupJournal inner, int crashAtIntent) : ICleanupJournal
    {
        private int _intents;
        public void Intent(IReadOnlyList<string> paths)
        {
            inner.Intent(paths);
            if (++_intents == crashAtIntent) throw new IOException("Simulated power loss");
        }
        public void Outcome(ItemResult result) => inner.Outcome(result);
    }

    [Fact]
    public async Task Interrupted_run_is_recovered_without_replaying_or_misreporting()
    {
        var (plan, files) = MakePlan("crash", 5, CleanupMethod.Permanent);
        var report = await PlanExecutor.ExecuteAsync(plan, "crash test", NoElevation, null, CancellationToken.None,
            wrapJournal: j => new CrashingJournal(j, crashAtIntent: 3));

        // f1, f2 were deleted before the stop; f3 was about to be deleted; f4, f5 never started.
        Assert.False(File.Exists(files[0]));
        Assert.False(File.Exists(files[1]));
        Assert.True(File.Exists(files[2]));
        Assert.True(File.Exists(files[3]));
        Assert.True(File.Exists(files[4]));
        Assert.Equal(Outcome.Deleted, report.Items.Single(i => i.Location == files[0]).Outcome);
        var f3 = report.Items.Single(i => i.Location == files[2]);
        Assert.Equal(Outcome.Skipped, f3.Outcome);
        Assert.Contains("not retried", f3.Detail);
        Assert.Equal(2, report.NotProcessed);
        Assert.Equal(1000 + 2000, report.BytesFreed);                  // nothing unconfirmed counted as freed
        Assert.True(report.Cancelled);

        // Starting again finds nothing to redo, and the files that weren't processed are still there.
        Assert.Empty(JournalRecovery.Recover());
        Assert.True(File.Exists(files[2]) && File.Exists(files[3]) && File.Exists(files[4]));
    }

    [Fact]
    public async Task Recovery_after_a_real_stop_checks_the_true_state_of_unfinished_items()
    {
        var (plan, files) = MakePlan("stop", 4, CleanupMethod.RecycleBin);
        var journal = OperationJournal.Start(plan, "stopped run");
        // f1 finished and recorded; f2 recycled but the app stopped before recording it;
        // f3 deleted by something else before recording; f4 never started.
        journal.Intent(new[] { files[0] });
        Assert.Equal(0, await StaTask.Run(() => RecycleBin.Send(new[] { files[0] })));
        journal.Outcome(new ItemResult { Location = files[0], Outcome = Outcome.Recycled, Bytes = 1000, Recovery = "Recycle Bin (restore from there)" });
        journal.Intent(new[] { files[1], files[2] });
        Assert.Equal(0, await StaTask.Run(() => RecycleBin.Send(new[] { files[1] })));
        File.Delete(files[2]);
        journal.Dispose();                                             // the process ends here: no end line

        try
        {
            var session = Assert.Single(JournalRecovery.Recover());
            var r = session.Report;
            Assert.Equal(Outcome.Recycled, r.Items.Single(i => i.Location == files[0]).Outcome);
            var f2 = r.Items.Single(i => i.Location == files[1]);
            Assert.Equal(Outcome.Recycled, f2.Outcome);
            Assert.Contains("Confirmed in the Recycle Bin", f2.Detail);
            var f3 = r.Items.Single(i => i.Location == files[2]);
            Assert.Equal(Outcome.Skipped, f3.Outcome);
            Assert.Contains("could not be confirmed", f3.Detail);
            Assert.Equal(0, f3.Bytes);
            Assert.Equal(1, r.NotProcessed);
            Assert.True(File.Exists(files[3]));
            Assert.Equal(1000 + 2000, r.BytesRecycled);
            Assert.Equal(0, r.BytesFreed);                              // Recycle Bin transfers are not space freed
            Assert.Empty(JournalRecovery.Recover());
        }
        finally
        {
            RecycleBinRestore.Restore(files[0]);
            RecycleBinRestore.Restore(files[1]);
        }
    }

    [Fact]
    public async Task Recycle_bin_transfers_are_reported_apart_from_space_freed_and_can_be_restored()
    {
        var (plan, files) = MakePlan("rb", 2, CleanupMethod.RecycleBin);
        var report = await PlanExecutor.ExecuteAsync(plan, "test", NoElevation, null, CancellationToken.None);
        Assert.Equal(0, report.BytesFreed);
        Assert.Equal(3000, report.BytesRecycled);
        foreach (var f in files)
        {
            Assert.False(File.Exists(f));
            Assert.Equal(RestoreOutcome.Restored, RecycleBinRestore.Restore(f, plan.CreatedUtc).Outcome);
            Assert.True(File.Exists(f));
        }
    }

    [Fact]
    public async Task Cancelled_run_counts_unprocessed_items_and_closes_its_journal()
    {
        var (plan, files) = MakePlan("cancel", 3, CleanupMethod.Permanent);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var report = await PlanExecutor.ExecuteAsync(plan, "cancelled", NoElevation, null, cts.Token);
        Assert.True(report.Cancelled);
        Assert.Equal(3, report.NotProcessed);
        Assert.All(files, f => Assert.True(File.Exists(f)));
        Assert.Empty(JournalRecovery.Recover());
    }

    [Fact]
    public async Task Declined_administrator_permission_leaves_protected_items_untouched()
    {
        var (plan, files) = MakePlan("admin", 2, CleanupMethod.Permanent);
        var adminPlan = new MaintenancePlan
        {
            Method = plan.Method, Items = plan.Items,
            Categories = { new PlanCategory { Category = new CleanupCategory { Id = "fixture", Name = "Protected fixture", Group = "Test", Description = "", Roots = plan.Categories[0].Category.Roots, RequiresAdmin = true } } },
        };
        var report = await PlanExecutor.ExecuteAsync(adminPlan, "admin", NoElevation, null, CancellationToken.None);
        if (AppPaths.IsAdministrator()) { Assert.All(files, f => Assert.False(File.Exists(f))); return; }   // an administrator runs it directly
        Assert.All(files, f => Assert.True(File.Exists(f)));
        Assert.Contains(report.Items, i => i.Outcome == Outcome.Skipped && i.Detail.Contains("declined"));
    }
}
