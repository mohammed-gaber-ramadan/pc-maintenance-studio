using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Core.Storage;

namespace PcMaintenanceStudio.Tests;

public class StorageTests
{
    private static StorageScanResult Scan(string root, StorageScanOptions? o = null, CancellationToken ct = default) =>
        StorageScanner.Scan(root, null, ct, o ?? new StorageScanOptions { HardLinkCheckMinimum = 1 });

    [Fact]
    public void Totals_add_up_and_folders_nest()
    {
        using var fx = new TempFixture();
        fx.File(@"s\a\one.bin", 10_000);
        fx.File(@"s\a\deep\two.bin", 20_000);
        fx.File(@"s\b\three.mp4", 30_000);
        fx.File(@"s\own.txt", 5);
        var r = Scan(Path.Combine(fx.Root, "s"));
        int cluster = r.Coverage.ClusterSize;
        Assert.Equal(60_005, r.Root.Logical);
        Assert.Equal(4, r.Root.FileCount);
        Assert.True(r.Root.Complete);
        var a = r.Root.Children.Single(c => c.Name == "a");
        Assert.Equal(30_000, a.Logical);
        Assert.Equal(StorageScanner.RoundToCluster(10_000, cluster) + StorageScanner.RoundToCluster(20_000, cluster), a.Allocated);
        Assert.Equal(StorageScanner.RoundToCluster(5, cluster), r.Root.OwnAllocated);
        Assert.Equal(FileKind.Video, r.LargestFiles.First().Kind);
        Assert.Equal(30_000, r.LargestFiles.First().Logical);
    }

    [Fact]
    public void Junctions_are_counted_but_never_followed()
    {
        using var fx = new TempFixture();
        fx.File(@"outside\big.bin", 500_000);
        fx.File(@"s\real.bin", 1_000);
        TempFixture.Junction(Path.Combine(fx.Root, "s", "link"), Path.Combine(fx.Root, "outside"));
        var r = Scan(Path.Combine(fx.Root, "s"));
        Assert.Equal(1_000, r.Root.Logical);
        Assert.Equal(1, r.Coverage.LinksSkipped);
        Assert.Contains(r.Coverage.LinkSamples, p => p.EndsWith(@"\link"));
        Assert.DoesNotContain(r.LargestFiles, f => f.Path.Contains("big.bin"));
    }

    [Fact]
    public void Hard_linked_data_is_counted_once_on_disk()
    {
        using var fx = new TempFixture();
        var original = fx.File(@"s\x\data.bin", 2_000_000);
        var second = Path.Combine(fx.Dir("s", "y"), "same-data.bin");
        Assert.True(CreateHardLinkW(second, original, IntPtr.Zero), "hard link could not be created");
        var r = Scan(Path.Combine(fx.Root, "s"), new StorageScanOptions { HardLinkCheckMinimum = 1024 * 1024 });
        Assert.Equal(4_000_000, r.Root.Logical);                       // two names, each 2 MB
        Assert.Equal(StorageScanner.RoundToCluster(2_000_000, r.Coverage.ClusterSize), r.Root.Allocated); // stored once
        Assert.Equal(1, r.Coverage.HardLinkExtraNames);
    }

    [Fact]
    public void Sparse_file_uses_its_measured_size_not_its_length()
    {
        using var fx = new TempFixture();
        var path = Path.Combine(fx.Dir("s"), "sparse.bin");
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite))
        {
            Assert.True(DeviceIoControl(fs.SafeFileHandle.DangerousGetHandle(), 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero), "could not mark sparse");
            fs.SetLength(64L * 1024 * 1024);   // 64 MB of zeros, nothing allocated
        }
        var r = Scan(Path.Combine(fx.Root, "s"));
        Assert.Equal(64L * 1024 * 1024, r.Root.Logical);
        Assert.True(r.Root.Allocated < 1024 * 1024, $"allocated {r.Root.Allocated}");
        Assert.Equal(1, r.Coverage.SparseFiles);
        Assert.True(r.Coverage.SparseOrCompressedSavings > 60L * 1024 * 1024);
    }

    [Theory]
    [InlineData(0x00040000, SizeSemantics.CloudPlaceholderNotOpened)]   // recall on open: never opened
    [InlineData(0x00400000, SizeSemantics.CloudPlaceholderMeasured)]    // recall on data access: size queried, data never read
    [InlineData(0x00001000, SizeSemantics.CloudPlaceholderMeasured)]    // offline
    [InlineData(0x00000200, SizeSemantics.Measured)]                    // sparse
    [InlineData(0x00000800, SizeSemantics.Measured)]                    // compressed
    [InlineData(0x00000020, SizeSemantics.Rounded)]                     // archive
    public void Cloud_placeholders_and_sparse_files_are_classified_from_attributes(int attributes, SizeSemantics expected) =>
        Assert.Equal(expected, StorageScanner.Classify((FileAttributes)attributes));

    [Fact]
    public void Unreadable_folder_is_reported_and_scan_continues()
    {
        using var fx = new TempFixture();
        fx.File(@"s\ok\fine.bin", 1000);
        var locked = fx.Dir("s", "locked");
        File.WriteAllBytes(Path.Combine(locked, "hidden.bin"), new byte[4000]);
        var me = WindowsIdentity.GetCurrent().User!;
        var info = new DirectoryInfo(locked);
        var deny = new FileSystemAccessRule(me, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(deny);
        info.SetAccessControl(acl);
        try
        {
            var r = Scan(Path.Combine(fx.Root, "s"));
            Assert.Equal(1, r.Coverage.InaccessibleFolders);
            Assert.Contains(locked, r.Coverage.InaccessibleSamples);
            Assert.Equal(1000, r.Root.Logical);
            Assert.True(r.Root.Children.Single(c => c.Name == "locked").Inaccessible);
        }
        finally
        {
            acl = info.GetAccessControl();
            acl.RemoveAccessRule(deny);
            info.SetAccessControl(acl);
        }
    }

    [Fact]
    public void Cancelled_scan_returns_partial_results_marked_incomplete()
    {
        using var fx = new TempFixture();
        for (int i = 0; i < 30; i++) fx.File($@"s\f{i}\x.bin", 100);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = Scan(Path.Combine(fx.Root, "s"), ct: cts.Token);
        Assert.True(r.Coverage.Cancelled);
        Assert.False(r.Root.Complete);
    }

    [Fact]
    public void Progress_reports_preliminary_totals()
    {
        using var fx = new TempFixture();
        for (int i = 0; i < 5; i++) fx.File($@"s\f{i}\x.bin", 1000);
        var reports = new List<StorageProgress>();
        var progress = new SyncProgress<StorageProgress>(reports.Add);
        StorageScanner.Scan(Path.Combine(fx.Root, "s"), progress, CancellationToken.None);
        Assert.NotEmpty(reports);
        Assert.Equal(5, reports[^1].FinishedTopFolders.Count);
        Assert.Equal(5, reports[^1].Files);
    }

    // ---------- Snapshots and growth ----------

    /// <summary>Seeded fixture: known growth per folder between two real scans.</summary>
    [Fact]
    public void Top_five_growing_folders_are_ranked_correctly_on_a_seeded_fixture()
    {
        using var fx = new TempFixture();
        var root = fx.Dir("tree");
        const int MB = 1024 * 1024;
        // Baseline: every folder has some content.
        foreach (var d in new[] { @"A\A1", @"B", @"C\C1", @"C\C2", @"D\D1", @"E", @"F", @"G" }) fx.File($@"tree\{d}\base.bin", 2 * MB);
        fx.File(@"tree\G\shrinks.bin", 10 * MB);
        var before = StorageSnapshot.From(Scan(root));

        // Growth: A1 +50, B +40, C1 +18, C2 +12, D +20 direct (+2 in D1), E +5, F 0, G -10.
        fx.File(@"tree\A\A1\new.bin", 50 * MB);
        fx.File(@"tree\B\new.bin", 40 * MB);
        fx.File(@"tree\C\C1\new.bin", 18 * MB);
        fx.File(@"tree\C\C2\new.bin", 12 * MB);
        fx.File(@"tree\D\new.bin", 20 * MB);
        fx.File(@"tree\D\D1\new.bin", 2 * MB);
        fx.File(@"tree\E\new.bin", 5 * MB);
        File.Delete(Path.Combine(root, "G", "shrinks.bin"));
        var afterScan = Scan(root);
        var after = StorageSnapshot.From(afterScan);
        after.CreatedUtc = before.CreatedUtc.AddMinutes(5);

        var x = SnapshotComparison.Compare(before, after, top: 5);
        var names = x.TopGrowing.Select(g => Path.GetRelativePath(root, g.Path)).ToList();
        Assert.Equal(new[] { @"A\A1", "B", "D", @"C\C1", @"C\C2" }, names);
        Assert.Equal(50L * MB, x.TopGrowing[0].Delta);
        Assert.Equal(20L * MB, x.TopGrowing[2].Unexplained);   // D: 22 MB, of which D1 explains 2 MB
        Assert.Equal(@"G", Path.GetRelativePath(root, x.TopShrinking.Single().Path));
        Assert.Equal((50 + 40 + 18 + 12 + 20 + 2 + 5 - 10) * (long)MB, x.ScannedChange);
    }

    [Fact]
    public void Free_space_change_is_split_into_accounted_and_unaccounted()
    {
        var older = new StorageSnapshot { CreatedUtc = DateTime.UtcNow.AddDays(-1), RootPath = @"C:\", WholeDrive = true, Complete = true, VolumeSerial = 7, VolumeTotal = 1000, VolumeFree = 600, ScannedAllocated = 350 };
        var newer = new StorageSnapshot { CreatedUtc = DateTime.UtcNow, RootPath = @"C:\", WholeDrive = true, Complete = true, VolumeSerial = 7, VolumeTotal = 1000, VolumeFree = 500, ScannedAllocated = 420 };
        var x = SnapshotComparison.Compare(newer, older);
        Assert.Same(older, x.Older);
        Assert.Equal(100, x.VolumeUsedChange);
        Assert.Equal(70, x.ScannedChange);
        Assert.Equal(30, x.Unaccounted);
        Assert.NotEmpty(x.UnaccountedReasons);
    }

    [Fact]
    public void Different_volumes_do_not_claim_a_free_space_explanation()
    {
        var a = new StorageSnapshot { CreatedUtc = DateTime.UtcNow.AddDays(-1), RootPath = @"C:\", VolumeSerial = 1, VolumeFree = 10 };
        var b = new StorageSnapshot { CreatedUtc = DateTime.UtcNow, RootPath = @"D:\", VolumeSerial = 2, VolumeFree = 5 };
        var x = SnapshotComparison.Compare(a, b);
        Assert.False(x.SameVolume);
        Assert.Equal(0, x.VolumeUsedChange);
        Assert.Contains(x.UnaccountedReasons, r => r.Contains("different locations"));
    }

    [Fact]
    public void Snapshots_save_load_and_keep_only_metadata()
    {
        using var fx = new TempFixture();
        var old = AppPaths.DataRoot;
        AppPaths.DataRoot = fx.Dir("data");
        try
        {
            fx.File(@"s\secret-name.docx", 3000);
            fx.File(@"s\sub\big.bin", 2 * 1024 * 1024);
            var snap = StorageSnapshot.From(Scan(Path.Combine(fx.Root, "s")));
            var file = SnapshotStore.Save(snap);
            var loaded = SnapshotStore.Load(file)!;
            Assert.Equal(snap.ScannedAllocated, loaded.ScannedAllocated);
            Assert.Equal(snap.FolderSizes.Count, loaded.FolderSizes.Count);
            using var gz = new System.IO.Compression.GZipStream(File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress);
            var text = new StreamReader(gz).ReadToEnd();
            Assert.DoesNotContain("secret-name", text);   // file names are not stored, only folders
            Assert.DoesNotContain("big.bin", text);
        }
        finally { AppPaths.DataRoot = old; }
    }

    [Fact]
    public void Retention_keeps_newest_snapshots_per_location()
    {
        using var fx = new TempFixture();
        var old = AppPaths.DataRoot;
        AppPaths.DataRoot = fx.Dir("data");
        try
        {
            for (int i = 0; i < 5; i++)
                SnapshotStore.Save(new StorageSnapshot { Id = $"s{i}", CreatedUtc = DateTime.UtcNow.AddDays(-i), RootPath = @"C:\" });
            SnapshotStore.Save(new StorageSnapshot { Id = "d0", CreatedUtc = DateTime.UtcNow.AddDays(-30), RootPath = @"D:\" });
            Assert.Equal(2, SnapshotStore.ApplyRetention(3));
            var left = SnapshotStore.List().Select(s => s.Id).ToList();
            Assert.Equal(new[] { "s0", "s1", "s2", "d0" }, left);
        }
        finally { AppPaths.DataRoot = old; }
    }

    // ---------- Treemap and cleanup links ----------

    [Fact]
    public void Treemap_areas_are_proportional_and_fill_the_bounds()
    {
        var items = new[] { ("a", 600L), ("b", 300L), ("c", 100L), ("zero", 0L) };
        var rects = TreemapLayout.Layout(items, new TreemapRect(0, 0, 200, 100));
        Assert.Equal(3, rects.Count);
        Assert.Equal(20000, rects.Sum(r => r.Rect.Area), 3);
        Assert.Equal(12000, rects.Single(r => r.Item == "a").Rect.Area, 3);
        foreach (var (_, r) in rects) Assert.True(r.X >= -0.001 && r.Y >= -0.001 && r.X + r.Width <= 200.001 && r.Y + r.Height <= 100.001);
    }

    [Fact]
    public void Folders_link_to_existing_cleanup_categories_only()
    {
        var temp = PathSafety.TrimTrailingSeparator(Path.GetTempPath());
        var cats = CleanupCatalog.Build();
        var inside = StorageCleanupLinks.For(Path.Combine(temp, "x"), cats);
        Assert.Contains(inside, l => l.CategoryId == "user-temp" && l.FolderIsInsideCategory);
        var parent = StorageCleanupLinks.For(Path.GetDirectoryName(temp)!, cats);
        Assert.Contains(parent, l => l.CategoryId == "user-temp" && !l.FolderIsInsideCategory);
        Assert.DoesNotContain(StorageCleanupLinks.For(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), cats),
            l => l.FolderIsInsideCategory);
        Assert.Contains(StorageCleanupLinks.For(@"C:\$Recycle.Bin", cats), l => l.CategoryId == "recycle-bin");
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        private readonly object _gate = new();
        public void Report(T value) { lock (_gate) report(value); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint code, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);
}
