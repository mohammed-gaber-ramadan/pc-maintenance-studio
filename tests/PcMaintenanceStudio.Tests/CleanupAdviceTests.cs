using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Tests;

public class CleanupAdviceTests
{
    [Theory]
    [InlineData("In use by another program; close it and try again.", "Check which app or service")]
    [InlineData("Read-only file; left alone.", "clear Read-only")]
    [InlineData("Permission denied.", "administrator prompt")]
    [InlineData("Administrator permission was declined; 20 files were not touched.", "administrator prompt")]
    [InlineData("Changed since the scan; scan again to include it.", "review the new results")]
    [InlineData("System file; left alone.", "Leave this item alone")]
    [InlineData("Reached through a junction or symbolic link (C:\\test); skipped for safety.", "Leave this item alone")]
    [InlineData("Outside the locations this operation may change.", "Leave this item alone")]
    [InlineData("Already gone.", "Nothing to remove")]
    [InlineData("Unexpected Windows error.", "Windows Settings")]
    public void Advice_matches_the_reason_without_bypassing_safety(string reason, string expected)
    {
        var item = ItemResult.Skip("C:\\test.tmp", reason);
        Assert.Contains(expected, CleanupAdvice.For(item));
        Assert.True(CleanupAdvice.IsBlocked(item));
    }

    [Fact]
    public void Removed_items_have_no_removal_advice()
    {
        var item = new ItemResult { Outcome = Outcome.Recycled, Detail = "Moved to the Recycle Bin." };
        Assert.False(CleanupAdvice.IsBlocked(item));
        Assert.False(CleanupAdvice.IsInUse(item));
        Assert.Empty(CleanupAdvice.For(item));
    }

    [Fact]
    public void Restart_manager_query_preserves_the_lock_and_reports_owners_or_an_explicit_error()
    {
        using var fx = new TempFixture();
        var path = fx.File("locked.tmp", 128);
        using var handle = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = FileLockInspector.Inspect(path);
        if (result.Error == null)
            Assert.Contains(result.Owners, o => o.ProcessId == (uint)Environment.ProcessId);
        else
        {
            // Restricted Windows hosts can deny the Restart Manager session registry write.
            // This exercises the explicit failure contract; it does not verify owner detection.
            Assert.Contains("code ", result.Error);
            Assert.Empty(result.Owners);
        }
        Assert.True(handle.CanRead);
        Assert.True(File.Exists(path));
        Assert.NotNull(CleanupExecutor.ProbeLock(path));
    }

    [Fact]
    public void Restart_manager_rejects_non_file_locations()
    {
        var result = FileLockInspector.Inspect("Recycle Bin (all drives)");
        Assert.NotNull(result.Error);
        Assert.Empty(result.Owners);
    }
}
