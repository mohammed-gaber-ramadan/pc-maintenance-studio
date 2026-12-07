using Microsoft.Win32;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;

namespace PcMaintenanceStudio.Tests;

/// <summary>Leftover matching and removal against disposable folders and HKCU keys with unique names.</summary>
public class LeftoverTests : IDisposable
{
    private readonly string _id = new(Enumerable.Range(0, 8).Select(_ => (char)('a' + Random.Shared.Next(26))).ToArray());
    private readonly List<string> _keysToClean = new();
    private readonly TempFixture _fx = new();

    private string AppName => $"Pcmsfixture {_id} Widget";
    private string Publisher => $"Pcmspub {_id}";

    public LeftoverTests()
    {
        AppPaths.DataRoot = Path.Combine(_fx.Root, "appdata");
    }

    private void CreateKey(string subKey, string value = "v")
    {
        using var k = Registry.CurrentUser.CreateSubKey(subKey);
        k.SetValue("Setting", value);
        k.CreateSubKey("Nested")!.SetValue("Deep", 42);
        _keysToClean.Add(subKey.Split('\\').Take(2).Aggregate((a, b) => a + "\\" + b));
    }

    private InstalledApp App(string installLocation = "") => new()
    {
        KeyName = "pcms-" + _id, Hive = RegistryHive.CurrentUser, View = RegistryView.Registry64,
        UninstallKeyPath = InstalledAppsProvider.UninstallRoot + "\\pcms-" + _id,
        DisplayName = AppName, Publisher = Publisher, Version = "1.0", InstallLocation = installLocation,
    };

    [Fact]
    public void Finds_only_reliably_tied_items_and_leaves_them_unselected()
    {
        var programs = _fx.Dir("ProgramFilesFake");
        var appDir = _fx.Dir("ProgramFilesFake", AppName);
        _fx.File($"ProgramFilesFake\\{AppName}\\app.dat", 300);
        _fx.Dir("ProgramFilesFake", Publisher, AppName);
        _fx.File($"ProgramFilesFake\\{Publisher}\\{AppName}\\cfg.ini", 50);
        _fx.Dir("ProgramFilesFake", AppName + " Extras");                    // not an exact match
        _fx.Dir("ProgramFilesFake", "Unrelated");
        var data = _fx.Dir("AppDataFake");
        var linked = _fx.Dir("AppDataFake", AppName);                         // contains a junction → excluded
        using var elsewhere = new TempFixture();
        TempFixture.Junction(Path.Combine(linked, "cache"), elsewhere.Root);
        var install = _fx.Dir("Installs", "WidgetHome");                     // registered install location
        _fx.File("Installs\\WidgetHome\\w.exe", 10);

        CreateKey($"Software\\{AppName}");
        CreateKey($"Software\\{Publisher}\\{AppName}");
        CreateKey($"Software\\{Publisher}\\Other Product {_id}");            // sibling product: never offered

        var result = LeftoverScanner.Scan(App(install), Array.Empty<InstalledApp>(), CancellationToken.None,
            folderRoots: new[] { programs, data }, shortcutRoots: Array.Empty<string>(),
            registryRoots: new[] { new RegistryRoot(RegistryHive.CurrentUser, RegistryView.Registry64, "Software") });

        var locations = result.Removable.Select(r => r.Location).ToList();
        Assert.Contains(appDir, locations, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Path.Combine(programs, Publisher, AppName), locations, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(install, locations, StringComparer.OrdinalIgnoreCase);
        Assert.Contains($"HKCU\\Software\\{AppName}", locations);
        Assert.Contains($"HKCU\\Software\\{Publisher}\\{AppName}", locations);
        Assert.DoesNotContain(locations, l => l.Contains("Extras") || l.Contains("Unrelated") || l.Contains("Other Product"));
        Assert.DoesNotContain(locations, l => l.EndsWith($"Software\\{Publisher}"));
        Assert.Contains(result.Excluded, e => e.Path.Equals(linked, StringComparison.OrdinalIgnoreCase) && e.ExcludedReason!.Contains("junction"));
        Assert.All(result.Removable, r => Assert.False(r.IsSelected));
        Assert.All(result.Removable, r => Assert.False(string.IsNullOrEmpty(r.Reason)));
        Assert.Equal(300, result.Removable.Single(r => r.Location.Equals(appDir, StringComparison.OrdinalIgnoreCase)).Size);
    }

    [Fact]
    public void Items_shared_with_another_installed_app_are_excluded()
    {
        var programs = _fx.Dir("PF");
        var shared = _fx.Dir("PF", AppName);
        var other = new InstalledApp
        {
            KeyName = "other", DisplayName = $"Other Tool {_id}", Hive = RegistryHive.CurrentUser,
            InstallLocation = Path.Combine(shared, "plugins"),
        };
        var sameName = new InstalledApp { KeyName = "twin", DisplayName = AppName + " 2.0", Hive = RegistryHive.LocalMachine };
        CreateKey($"Software\\{AppName}");

        var result = LeftoverScanner.Scan(App(), new[] { other }, CancellationToken.None,
            folderRoots: new[] { programs }, shortcutRoots: Array.Empty<string>(),
            registryRoots: new[] { new RegistryRoot(RegistryHive.CurrentUser, RegistryView.Registry64, "Software") });
        Assert.Contains(result.Excluded, e => e.Path.Equals(shared, StringComparison.OrdinalIgnoreCase) && e.ExcludedReason!.Contains("Shared"));

        var result2 = LeftoverScanner.Scan(App(), new[] { sameName }, CancellationToken.None,
            folderRoots: new[] { programs }, shortcutRoots: Array.Empty<string>(),
            registryRoots: new[] { new RegistryRoot(RegistryHive.CurrentUser, RegistryView.Registry64, "Software") });
        Assert.Empty(result2.Removable);
        Assert.Contains(result2.Excluded, e => e.Kind == LeftoverKind.RegistryKey && e.ExcludedReason!.Contains("also matches"));
    }

    [Fact]
    public void Removal_backs_up_registry_keys_and_restore_brings_them_back()
    {
        var programs = _fx.Dir("PF2");
        var folder = _fx.Dir("PF2", AppName);
        _fx.File($"PF2\\{AppName}\\big.bin", 4096);
        CreateKey($"Software\\{AppName}", "original-value");

        var scan = LeftoverScanner.Scan(App(), Array.Empty<InstalledApp>(), CancellationToken.None,
            folderRoots: new[] { programs }, shortcutRoots: Array.Empty<string>(),
            registryRoots: new[] { new RegistryRoot(RegistryHive.CurrentUser, RegistryView.Registry64, "Software") });
        Assert.Equal(2, scan.Removable.Count);

        var backupDir = AppPaths.NewBackupFolder(AppName);
        var report = LeftoverRemover.Remove(scan.Removable, backupDir, useRecycleBin: false, CancellationToken.None);

        Assert.False(Directory.Exists(folder));
        Assert.Null(Registry.CurrentUser.OpenSubKey($"Software\\{AppName}"));
        var keyResult = report.Items.Single(i => i.Location.StartsWith("HKCU"));
        Assert.Equal(Outcome.BackedUpAndDeleted, keyResult.Outcome);
        Assert.True(keyResult.IsRegistryBackup);
        Assert.True(File.Exists(keyResult.Recovery));
        Assert.Equal(4096, report.BytesFreed);

        Assert.True(RegistryBackup.TryImport(keyResult.Recovery!, RegistryView.Registry64, out var err), err);
        using var restored = Registry.CurrentUser.OpenSubKey($"Software\\{AppName}");
        Assert.NotNull(restored);
        Assert.Equal("original-value", restored!.GetValue("Setting"));
        Assert.Equal(42, restored.OpenSubKey("Nested")!.GetValue("Deep"));

        var entry = HistoryEntry.From("Leftovers", "test", report, backupDir);
        HistoryStore.Add(entry);
        var loaded = HistoryStore.Load().First();
        Assert.Equal(entry.Id, loaded.Id);
        Assert.True(loaded.HasRegistryBackups);
        Assert.Equal(backupDir, loaded.BackupFolder);
    }

    [Fact]
    public void Excluded_or_vanished_items_are_skipped_on_removal()
    {
        var item = new LeftoverItem { Kind = LeftoverKind.Folder, Path = Path.Combine(_fx.Root, "gone"), AllowedRoot = _fx.Root, Reason = "t" };
        var excluded = new LeftoverItem { Kind = LeftoverKind.Folder, Path = _fx.Dir("kept"), AllowedRoot = _fx.Root, ExcludedReason = "shared" };
        var protectedKey = new LeftoverItem { Kind = LeftoverKind.RegistryKey, Hive = RegistryHive.CurrentUser, Path = "Software\\Microsoft", Reason = "t" };
        var report = LeftoverRemover.Remove(new[] { item, excluded, protectedKey }, Path.Combine(_fx.Root, "bk"), false, CancellationToken.None);
        Assert.Equal(3, report.Skipped);
        Assert.True(Directory.Exists(excluded.Path));
        Assert.NotNull(Registry.CurrentUser.OpenSubKey("Software\\Microsoft"));
    }

    public void Dispose()
    {
        foreach (var k in _keysToClean.Distinct())
            try { Registry.CurrentUser.DeleteSubKeyTree(k, false); } catch { }
        _fx.Dispose();
    }
}
