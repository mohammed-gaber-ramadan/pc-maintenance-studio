using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Tests;

public class CleanupTests
{
    [Fact]
    public void Scan_respects_minimum_age_and_pattern()
    {
        using var fx = new TempFixture();
        fx.File("old.tmp", 10, DateTime.UtcNow.AddDays(-5));
        fx.File("new.tmp", 10, DateTime.UtcNow);
        var scan = CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root, TimeSpan.FromHours(24)), CancellationToken.None);
        Assert.Single(scan.Files);
        Assert.Equal(1, scan.TooRecent);
        Assert.Equal(10, scan.TotalBytes);

        var patterned = new CleanupCategory
        {
            Id = "p", Name = "p", Group = "p", Description = "p", Roots = new[] { fx.Root }, SearchPattern = "old*", Recursive = false,
        };
        Assert.Single(CleanupScanner.Scan(patterned, CancellationToken.None).Files);
    }

    [Fact]
    public void Permanent_cleanup_reports_actual_bytes_and_skips_locked_and_changed_files()
    {
        using var fx = new TempFixture();
        var ok = fx.File("sub\\ok.tmp", 1000);
        var locked = fx.File("locked.tmp", 2000);
        var changed = fx.File("changed.tmp", 3000);
        var category = PathSafetyTests.TestCategory(fx.Root);
        var scan = CleanupScanner.Scan(category, CancellationToken.None);
        Assert.Equal(3, scan.Files.Count);

        File.AppendAllText(changed, "x"); // changed after the scan
        OperationReport report;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            report = CleanupExecutor.Clean(scan, CleanupMethod.Permanent, null, CancellationToken.None);

        Assert.False(File.Exists(ok));
        Assert.True(File.Exists(locked));
        Assert.True(File.Exists(changed));
        Assert.Equal(1000, report.BytesFreed);
        Assert.Equal(0, report.BytesRecycled);
        Assert.Equal(1, report.Succeeded);
        Assert.Equal(2, report.Skipped);
        Assert.Contains(report.Items, i => i.Location == locked && i.Detail.Contains("In use"));
        Assert.Contains(report.Items, i => i.Location == changed && i.Detail.Contains("Changed since the scan"));
        Assert.False(Directory.Exists(Path.Combine(fx.Root, "sub")), "emptied sub-folder should be removed");
        Assert.True(Directory.Exists(fx.Root), "the allowed root itself is never removed");
    }

    [Fact]
    public void Folder_swapped_for_a_junction_after_the_scan_is_not_followed()
    {
        using var fx = new TempFixture();
        using var victim = new TempFixture();
        fx.File("sub\\data.tmp", 500);
        var victimFile = victim.File("data.tmp", 500);
        var scan = CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root), CancellationToken.None);
        var scannedPath = scan.Files.Single().Path;

        Directory.Delete(Path.Combine(fx.Root, "sub"), recursive: true);
        TempFixture.Junction(Path.Combine(fx.Root, "sub"), victim.Root);
        File.SetLastWriteTimeUtc(victimFile, scan.Files.Single().LastWriteUtc);

        var report = CleanupExecutor.Clean(scan, CleanupMethod.Permanent, null, CancellationToken.None);
        Assert.True(File.Exists(victimFile), "a file reached through a junction must never be deleted");
        var item = Assert.Single(report.Items);
        Assert.Equal(Outcome.Skipped, item.Outcome);
        Assert.Contains("junction", item.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, report.BytesFreed);
        _ = scannedPath;
    }

    [Fact]
    public void Read_only_files_are_left_alone()
    {
        using var fx = new TempFixture();
        var ro = fx.File("ro.tmp", 50);
        var scan = CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root), CancellationToken.None);
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        File.SetLastWriteTimeUtc(ro, scan.Files[0].LastWriteUtc);
        var report = CleanupExecutor.Clean(scan, CleanupMethod.Permanent, null, CancellationToken.None);
        Assert.True(File.Exists(ro));
        Assert.Equal(1, report.Skipped);
    }

    [Fact]
    public void Cancellation_before_start_changes_nothing_and_counts_unprocessed_items()
    {
        using var fx = new TempFixture();
        fx.File("a.tmp"); fx.File("b.tmp"); fx.File("c.tmp");
        var scan = CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root), CancellationToken.None);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var report = CleanupExecutor.Clean(scan, CleanupMethod.Permanent, null, cts.Token);
        Assert.True(report.Cancelled);
        Assert.Equal(3, report.NotProcessed);
        Assert.Equal(3, Directory.GetFiles(fx.Root).Length);
        Assert.Contains("cancelled", report.Summarize());
    }

    [Fact]
    public void Scan_cancellation_throws_without_side_effects()
    {
        using var fx = new TempFixture();
        fx.File("a.tmp");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root), cts.Token));
        Assert.Single(Directory.GetFiles(fx.Root));
    }

    [Fact]
    public void Files_already_gone_are_reported_as_skipped()
    {
        using var fx = new TempFixture();
        var f = fx.File("gone.tmp");
        var scan = CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root), CancellationToken.None);
        File.Delete(f);
        var report = CleanupExecutor.Clean(scan, CleanupMethod.Permanent, null, CancellationToken.None);
        Assert.Equal("Already gone.", Assert.Single(report.Items).Detail);
    }

    [Fact]
    public async Task Recycle_bin_mode_moves_the_file_and_counts_it_as_recycled()
    {
        using var fx = new TempFixture();
        var f = fx.File("pcms-test-recycle.tmp", 64);
        var scan = CleanupScanner.Scan(PathSafetyTests.TestCategory(fx.Root), CancellationToken.None);
        var report = await StaTask.Run(() => CleanupExecutor.Clean(scan, CleanupMethod.RecycleBin, null, CancellationToken.None));
        Assert.False(File.Exists(f));
        var item = Assert.Single(report.Items);
        Assert.Equal(Outcome.Recycled, item.Outcome);
        Assert.Equal(64, report.BytesRecycled);
        Assert.Equal(0, report.BytesFreed);
        Assert.NotNull(item.Recovery);
        // Put the fixture back so the test leaves nothing in the person's Recycle Bin (the fixture folder is then removed).
        Assert.Equal(RestoreOutcome.Restored, RecycleBinRestore.Restore(f).Outcome);
    }

    [Fact]
    public void Default_catalog_keeps_browser_data_and_recycle_bin_unselected()
    {
        var catalog = CleanupCatalog.Build();
        Assert.All(catalog.Where(c => c.Group == CleanupCatalog.BrowserGroup), c => Assert.False(c.DefaultSelected));
        var bin = Assert.Single(catalog, c => c.IsRecycleBin);
        Assert.False(bin.DefaultSelected);
        Assert.True(bin.AlwaysPermanent);
        // Browser categories only ever point at cache folders.
        Assert.All(catalog.Where(c => c.Group == CleanupCatalog.BrowserGroup).SelectMany(c => c.Roots),
            r => Assert.Matches(@"(Cache_Data|Code Cache|GPUCache|cache2)$", r));
    }

    [Fact]
    public void Report_totals_only_count_verified_results()
    {
        var r = new OperationReport();
        r.Add(new ItemResult { Location = "a", Outcome = Outcome.Deleted, Bytes = 10 });
        r.Add(new ItemResult { Location = "b", Outcome = Outcome.Recycled, Bytes = 20 });
        r.Add(ItemResult.Skip("c", "In use", 30));
        r.Add(ItemResult.Fail("d", "Permission denied", 40));
        r.Add(new ItemResult { Location = "e", Outcome = Outcome.BackedUpAndDeleted, Recovery = "x.reg" });
        Assert.Equal(10, r.BytesFreed);
        Assert.Equal(20, r.BytesRecycled);
        Assert.Equal(3, r.Succeeded);
        Assert.Equal(1, r.Skipped);
        Assert.Equal(1, r.Failed);
        var merged = new OperationReport();
        merged.Merge(r);
        merged.Merge(new OperationReport { Cancelled = true, NotProcessed = 5 });
        Assert.True(merged.Cancelled);
        Assert.Equal(5, merged.NotProcessed);
    }
}
