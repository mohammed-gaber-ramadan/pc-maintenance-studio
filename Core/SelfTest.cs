using System.Text.Json;
using Microsoft.Win32;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core;

/// <summary>
/// Recovery self-test run by the shipped program (<c>--self-test result.json</c>) on a clean test machine.
/// It only touches disposable fixtures it creates itself: a folder under the user's Temp folder and a
/// registry key under HKCU\Software\PCMS SelfTest. Each step is recorded as passed or failed with its detail.
/// </summary>
public static class SelfTest
{
    public sealed record Step(string Name, bool Passed, string Detail);

    public sealed class Result
    {
        public string Version { get; set; } = "";
        public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
        public List<Step> Steps { get; set; } = new();
        public bool Passed => Steps.Count > 0 && Steps.All(s => s.Passed);
    }

    public const string RegistryFixtureRoot = @"Software\PCMS SelfTest";

    public static Result Run(string version)
    {
        var result = new Result { Version = version };
        var tag = Guid.NewGuid().ToString("N")[..10];
        Try(result, "Recycle Bin removal and restore of a disposable file", () => RecycleAndRestore(tag));
        Try(result, "Registry backup, removal and restore of a disposable key", () => RegistryRoundTrip(tag));
        Try(result, "Junctions are never followed by a scan", () => JunctionNotFollowed(tag));
        return result;
    }

    public static int RunToFile(string version, string resultFile)
    {
        var result = Run(version);
        var dir = Path.GetDirectoryName(Path.GetFullPath(resultFile));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(resultFile, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return result.Passed ? 0 : 1;
    }

    private static void Try(Result result, string name, Func<string> step)
    {
        try { result.Steps.Add(new Step(name, true, step())); }
        catch (Exception ex) { result.Steps.Add(new Step(name, false, ex.Message)); }
    }

    private static string FixtureFolder(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcms-selftest-" + tag);
        Directory.CreateDirectory(dir);
        return PathSafety.TryCanonicalize(dir, out var c, out _) ? c : dir;
    }

    private static string RecycleAndRestore(string tag)
    {
        var dir = FixtureFolder(tag);
        try
        {
            var file = Path.Combine(dir, "disposable.bin");
            var content = new byte[4096];
            Random.Shared.NextBytes(content);
            File.WriteAllBytes(file, content);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
            var category = new CleanupCategory
            {
                Id = "selftest", Name = "Self-test", Group = "Self-test", Description = "Disposable fixture", Roots = new[] { dir },
            };
            var scan = CleanupScanner.Scan(category, CancellationToken.None);
            if (scan.Files.Count != 1) throw new InvalidOperationException($"Scan found {scan.Files.Count} files instead of 1.");
            var report = StaTask.Run(() => CleanupExecutor.Clean(scan, CleanupMethod.RecycleBin, null, CancellationToken.None)).GetAwaiter().GetResult();
            var item = report.Items.FirstOrDefault(i => i.Location.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (item?.Outcome != Outcome.Recycled) throw new InvalidOperationException("The file was not moved to the Recycle Bin: " + (item?.Detail ?? "no result"));
            if (File.Exists(file)) throw new InvalidOperationException("The file is still in place after recycling.");
            var restore = RecycleBinRestore.Restore(file);
            if (restore.Outcome != RestoreOutcome.Restored) throw new InvalidOperationException("Restore failed: " + restore.Detail);
            if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(content)) throw new InvalidOperationException("Restored content differs.");
            return "Recycled, found in the Recycle Bin and restored byte-for-byte.";
        }
        finally { TryDeleteFolder(dir); }
    }

    private static string RegistryRoundTrip(string tag)
    {
        var sub = $@"{RegistryFixtureRoot}\{tag}";
        var backupDir = Path.Combine(Path.GetTempPath(), "pcms-selftest-backup-" + tag);
        Directory.CreateDirectory(backupDir);
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(sub))
            {
                k.SetValue("Text", "fixture");
                k.SetValue("Number", 42, RegistryValueKind.DWord);
            }
            var file = Path.Combine(backupDir, "fixture.reg");
            if (!RegistryBackup.TryExport(RegistryHive.CurrentUser, RegistryView.Registry64, sub, file, out var err)) throw new InvalidOperationException("Backup failed: " + err);
            Registry.CurrentUser.DeleteSubKeyTree(sub);
            if (RegistryBackup.KeyExists(RegistryHive.CurrentUser, RegistryView.Registry64, sub)) throw new InvalidOperationException("Key still exists after removal.");
            if (!RegistryBackup.TryImport(file, RegistryView.Registry64, out err)) throw new InvalidOperationException("Restore failed: " + err);
            using var back = Registry.CurrentUser.OpenSubKey(sub) ?? throw new InvalidOperationException("Key missing after restore.");
            if (back.GetValue("Text") as string != "fixture" || back.GetValue("Number") is not int n || n != 42)
                throw new InvalidOperationException("Restored values differ.");
            return "Backed up to .reg, removed, restored with the same values.";
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(sub, throwOnMissingSubKey: false); } catch { }
            try
            {
                using var parent = Registry.CurrentUser.OpenSubKey(RegistryFixtureRoot);
                if (parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0) Registry.CurrentUser.DeleteSubKey(RegistryFixtureRoot, false);
            }
            catch { }
            TryDeleteFolder(backupDir);
        }
    }

    private static string JunctionNotFollowed(string tag)
    {
        var dir = FixtureFolder(tag + "-j");
        var outside = FixtureFolder(tag + "-outside");
        try
        {
            File.WriteAllBytes(Path.Combine(outside, "must-not-be-listed.bin"), new byte[128]);
            var link = Path.Combine(dir, "link");
            if (!FileLinks.TryCreateJunction(link, outside, out var error)) throw new InvalidOperationException("Not run: a junction could not be created here (" + error + ").");
            var category = new CleanupCategory { Id = "selftest-j", Name = "Self-test", Group = "Self-test", Description = "", Roots = new[] { dir } };
            var scan = CleanupScanner.Scan(category, CancellationToken.None);
            if (scan.Files.Count != 0 || scan.LinksSkipped != 1) throw new InvalidOperationException($"Scan listed {scan.Files.Count} files and skipped {scan.LinksSkipped} links.");
            return "The junction was reported as skipped and nothing behind it was listed.";
        }
        finally
        {
            try { var l = Path.Combine(dir, "link"); if (Directory.Exists(l)) Directory.Delete(l, false); } catch { }
            TryDeleteFolder(dir);
            TryDeleteFolder(outside);
        }
    }

    private static void TryDeleteFolder(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0) { if (e is DirectoryInfo) Directory.Delete(e.FullName, false); else File.Delete(e.FullName); }
                else if (e is DirectoryInfo d) TryDeleteFolder(d.FullName);
                else { e.Attributes = FileAttributes.Normal; e.Delete(); }
            }
            Directory.Delete(dir, false);
        }
        catch { }
    }
}
