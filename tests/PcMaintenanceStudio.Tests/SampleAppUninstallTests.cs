using Microsoft.Win32;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;

namespace PcMaintenanceStudio.Tests;

/// <summary>
/// End-to-end guided uninstall with a disposable per-user sample app: it is registered under HKCU only,
/// its "uninstaller" is a private copy of Windows' reg.exe that deletes the sample's own registration,
/// and its leftovers are a folder in LocalAppData and an HKCU key. Nothing machine-wide is touched.
/// </summary>
public class SampleAppUninstallTests : IDisposable
{
    private readonly string _id = new(Enumerable.Range(0, 8).Select(_ => (char)('a' + Random.Shared.Next(26))).ToArray());
    private readonly TempFixture _fx = new();
    private string KeyName => "PCMS-Sample-" + _id;
    private string Name => $"Pcmssample {_id} Notes";
    private string Publisher => $"Pcmssamplepub {_id}";
    private string UninstallKey => InstalledAppsProvider.UninstallRoot + "\\" + KeyName;
    private string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

    public SampleAppUninstallTests()
    {
        AppPaths.DataRoot = Path.Combine(_fx.Root, "appdata");
    }

    [Fact]
    public async Task Sample_app_is_listed_uninstalled_and_its_leftovers_reviewed()
    {
        // Install the sample.
        var installDir = _fx.Dir("Program", Name);
        var uninstaller = Path.Combine(installDir, "uninst.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "reg.exe"), uninstaller);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", Name);
            k.SetValue("Publisher", Publisher);
            k.SetValue("DisplayVersion", "2.1.0");
            k.SetValue("EstimatedSize", 12, RegistryValueKind.DWord);
            k.SetValue("InstallLocation", installDir);
            k.SetValue("UninstallString", $"\"{uninstaller}\" delete \"HKCU\\{UninstallKey}\" /f");
        }
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(Path.Combine(DataFolder, "settings.json"), "{}");
        using (var k = Registry.CurrentUser.CreateSubKey($"Software\\{Publisher}\\{Name}")) k.SetValue("LastRun", "today");

        // 1. Listed with name, publisher, version, size.
        var app = InstalledAppsProvider.GetInstalledApps().Single(a => a.KeyName == KeyName);
        Assert.Equal(Name, app.DisplayName);
        Assert.Equal(Publisher, app.Publisher);
        Assert.Equal("2.1.0", app.Version);
        Assert.Equal(12 * 1024, app.SizeBytes);
        Assert.False(app.IsMachineWide);

        // 2. Validated command, run, outcome.
        Assert.True(UninstallCommandParser.TryParse(app.UninstallString, out var cmd, out var err), err);
        var outcome = await UninstallRunner.RunAsync(app, cmd!, null, CancellationToken.None);
        Assert.Equal(UninstallStatus.Uninstalled, outcome.Status);
        Assert.Equal(0, outcome.ExitCode);
        Assert.False(app.IsStillRegistered());

        // 3. Leftover scan with the real default locations.
        var remaining = InstalledAppsProvider.GetInstalledApps();
        Assert.DoesNotContain(remaining, a => a.KeyName == KeyName);
        var scan = LeftoverScanner.Scan(app, remaining, CancellationToken.None);
        Assert.All(scan.Removable, r => Assert.False(r.IsSelected));
        Assert.Contains(scan.Removable, r => r.Path.Equals(DataFolder, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(scan.Removable, r => r.Path.Equals(installDir, StringComparison.OrdinalIgnoreCase) && r.Reason.Contains("Registered install location"));
        Assert.Contains(scan.Removable, r => r.Location == $"HKCU\\Software\\{Publisher}\\{Name}");

        // 4. Remove everything found (permanent here, to leave this test machine's Recycle Bin alone).
        var backup = AppPaths.NewBackupFolder(Name);
        var report = LeftoverRemover.Remove(scan.Removable, backup, useRecycleBin: false, CancellationToken.None);
        Assert.Equal(0, report.Failed);
        Assert.False(Directory.Exists(DataFolder));
        Assert.False(Directory.Exists(installDir));
        Assert.Null(Registry.CurrentUser.OpenSubKey($"Software\\{Publisher}\\{Name}"));
        Assert.Contains(report.Items, i => i.Outcome == Outcome.BackedUpAndDeleted && File.Exists(i.Recovery));
    }

    [Fact]
    public async Task Failing_uninstaller_is_reported_as_failed_and_the_app_stays()
    {
        var installDir = _fx.Dir("Program", Name);
        var uninstaller = Path.Combine(installDir, "uninst.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "reg.exe"), uninstaller);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", Name);
            // reg.exe fails (exit 1) on an unknown key, so the registration remains.
            k.SetValue("UninstallString", $"\"{uninstaller}\" delete \"HKCU\\Software\\PCMS-does-not-exist-{_id}\" /f");
        }
        var app = InstalledAppsProvider.GetInstalledApps().Single(a => a.KeyName == KeyName);
        Assert.True(UninstallCommandParser.TryParse(app.UninstallString, out var cmd, out _));
        var outcome = await UninstallRunner.RunAsync(app, cmd!, null, CancellationToken.None);
        Assert.Equal(UninstallStatus.Failed, outcome.Status);
        Assert.Equal(1, outcome.ExitCode);
        Assert.True(app.IsStillRegistered());
        Assert.False(outcome.Succeeded);
    }

    [Fact]
    public void App_list_has_names_and_valid_sources()
    {
        var apps = InstalledAppsProvider.GetInstalledApps();
        Assert.All(apps, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(a.UninstallString));
            Assert.True(a.IsStillRegistered());
        });
        // Release check: run with PCMS_EXPECT_INSTALLED=1 after installing the per-user MSI.
        if (Environment.GetEnvironmentVariable("PCMS_EXPECT_INSTALLED") == "1")
        {
            var self = Assert.Single(apps, a => a.DisplayName == "PC Maintenance Studio");
            Assert.True(self.IsPerUserInstallerEntry, "listed from " + self.RegistryLocation);
            Assert.False(self.IsMachineWide);
            Assert.True(UninstallCommandParser.TryParse(self.UninstallString, out var cmd, out _));
            Assert.True(cmd!.IsMsi);
        }
    }

    public void Dispose()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree($"Software\\{Publisher}", false); } catch { }
        try { if (Directory.Exists(DataFolder)) Directory.Delete(DataFolder, true); } catch { }
        _fx.Dispose();
    }
}
