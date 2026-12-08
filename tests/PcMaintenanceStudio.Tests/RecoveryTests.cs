using System.Text;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Tests;

public class RecoveryTests
{
    private static byte[] InfoV2(string path, long size, DateTime deletedUtc)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(2L); w.Write(size); w.Write(deletedUtc.ToFileTimeUtc());
        w.Write(path.Length + 1);
        w.Write(Encoding.Unicode.GetBytes(path + "\0"));
        return ms.ToArray();
    }

    [Fact]
    public void Reads_windows10_recycle_record()
    {
        using var fx = new TempFixture();
        var when = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        var info = Path.Combine(fx.Root, "$IABC123.txt");
        File.WriteAllBytes(info, InfoV2(@"C:\Users\x\AppData\Local\Temp\a.txt", 1234, when));
        var e = RecycleBinRestore.ReadInfo(info)!;
        Assert.Equal(@"C:\Users\x\AppData\Local\Temp\a.txt", e.OriginalPath);
        Assert.Equal(1234, e.Size);
        Assert.Equal(when, e.DeletedUtc);
        Assert.Equal(Path.Combine(fx.Root, "$RABC123.txt"), e.DataPath);
    }

    [Fact]
    public void Rejects_unknown_or_truncated_records()
    {
        using var fx = new TempFixture();
        var bad = Path.Combine(fx.Root, "$Ibad");
        File.WriteAllBytes(bad, new byte[10]);
        Assert.Null(RecycleBinRestore.ReadInfo(bad));
        var v9 = InfoV2(@"C:\x", 1, DateTime.UtcNow); v9[0] = 9;
        File.WriteAllBytes(bad, v9);
        Assert.Null(RecycleBinRestore.ReadInfo(bad));
    }

    [Fact]
    public async Task Recycled_fixture_file_is_restored_byte_for_byte()
    {
        using var fx = new TempFixture();
        var file = fx.File(@"bin\restore-me.bin", 3000);
        var content = File.ReadAllBytes(file);
        var category = new CleanupCategory { Id = "t", Name = "t", Group = "t", Description = "", Roots = new[] { Path.Combine(fx.Root, "bin") } };
        var scan = CleanupScanner.Scan(category, CancellationToken.None);
        var report = await StaTask.Run(() => CleanupExecutor.Clean(scan, CleanupMethod.RecycleBin, null, CancellationToken.None));
        Assert.Equal(Outcome.Recycled, Assert.Single(report.Items).Outcome);
        Assert.False(File.Exists(file));

        var result = RecycleBinRestore.Restore(file, DateTime.UtcNow.AddMinutes(-5), 3000);
        Assert.Equal(RestoreOutcome.Restored, result.Outcome);
        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Empty(RecycleBinRestore.FindAll(file));
    }

    [Fact]
    public async Task Restore_never_overwrites_an_existing_file()
    {
        using var fx = new TempFixture();
        var file = fx.File(@"bin2\twice.bin", 500);
        var category = new CleanupCategory { Id = "t", Name = "t", Group = "t", Description = "", Roots = new[] { Path.Combine(fx.Root, "bin2") } };
        var scan = CleanupScanner.Scan(category, CancellationToken.None);
        await StaTask.Run(() => CleanupExecutor.Clean(scan, CleanupMethod.RecycleBin, null, CancellationToken.None));
        File.WriteAllText(file, "new file at the same place");
        try
        {
            var result = RecycleBinRestore.Restore(file);
            Assert.Equal(RestoreOutcome.TargetExists, result.Outcome);
            Assert.Equal("new file at the same place", File.ReadAllText(file));
        }
        finally
        {
            // Tidy the recycled fixture so the test leaves nothing behind.
            File.Delete(file);
            RecycleBinRestore.Restore(file);
        }
    }

    [Fact]
    public void Missing_item_reports_not_in_recycle_bin()
    {
        using var fx = new TempFixture();
        var r = RecycleBinRestore.Restore(Path.Combine(fx.Root, "never-existed.txt"));
        Assert.Equal(RestoreOutcome.NotInRecycleBin, r.Outcome);
    }

    [Fact]
    public void Self_test_passes_on_disposable_fixtures()
    {
        var result = SelfTest.Run("test");
        Assert.All(result.Steps, s => Assert.True(s.Passed, s.Name + ": " + s.Detail));
        Assert.Equal(4, result.Steps.Count);
    }
}
