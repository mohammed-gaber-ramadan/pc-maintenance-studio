using Microsoft.Win32;
using PcMaintenanceStudio.Core.Apps;

namespace PcMaintenanceStudio.Tests;

public class WingetTests
{
    // Same layout as real "winget upgrade --source winget" output (columns at 0, 61, 100, 116), with made-up packages.
    private static string Row(string name, string id, string version, string available) =>
        name.PadRight(61) + id.PadRight(39) + version.PadRight(16) + available;

    private static string Sample(params string[] rows) =>
        "   - \r   \\ \r" + "\n" +
        "Name".PadRight(61) + "Id".PadRight(39) + "Version".PadRight(16) + "Available" + "\n" +
        new string('-', 131) + "\n" +
        string.Join("\n", rows) + "\n" +
        $"{rows.Length} upgrades available.\n";

    private static InstalledApp App(string name, string version, string key = "") => new()
    {
        DisplayName = name, Version = version, KeyName = key.Length > 0 ? key : name, Hive = RegistryHive.CurrentUser, View = RegistryView.Registry64, Publisher = "Contoso",
    };

    [Fact]
    public void Parses_real_layout_including_versions_with_spaces_and_skips_progress_and_summary()
    {
        var (rows, unparsed) = WingetTable.Parse(Sample(
            Row("Contoso Notes 25.01", "Contoso.Notes", "25.01", "26.06"),
            Row("Fabrikam Meeting", "Fabrikam.Meeting.EXE", "7.1.9 (48550)", "7.2.5 (51704)"),
            Row("Tailspin Editor", "Tailspin.Editor", "Unknown", "3.0")));
        Assert.Equal(0, unparsed);
        Assert.Equal(3, rows.Count);
        Assert.Equal(new WingetUpgrade("Fabrikam Meeting", "Fabrikam.Meeting.EXE", "7.1.9 (48550)", "7.2.5 (51704)", "winget"), rows[1]);
        Assert.False(rows[2].VersionKnown);
    }

    [Fact]
    public void Wide_characters_take_two_columns()
    {
        // A name with CJK characters is padded by display width, not by character count.
        var name = "思维导图 Mind Map";
        var padded = name + new string(' ', 61 - WingetTable.CellWidth(name));
        var line = padded + "Contoso.MindMap".PadRight(39) + "5.3.1".PadRight(16) + "5.4.0";
        var (rows, _) = WingetTable.Parse(Sample(line));
        var r = Assert.Single(rows);
        Assert.Equal(name, r.Name);
        Assert.Equal("Contoso.MindMap", r.Id);
        Assert.Equal("5.3.1", r.Version);
    }

    [Fact]
    public void Second_table_is_marked_as_requiring_explicit_targeting_and_source_column_is_read()
    {
        var header = "Name".PadRight(20) + "Id".PadRight(20) + "Version".PadRight(10) + "Available".PadRight(12) + "Source";
        var text = header + "\n" + new string('-', 70) + "\n" +
                   "App One".PadRight(20) + "Contoso.One".PadRight(20) + "1.0".PadRight(10) + "2.0".PadRight(12) + "winget" + "\n\n" +
                   "The following packages have an upgrade available, but require explicit targeting for upgrade:\n" +
                   header + "\n" + new string('-', 70) + "\n" +
                   "Pinned App".PadRight(20) + "Contoso.Pinned".PadRight(20) + "3.0".PadRight(10) + "4.0".PadRight(12) + "winget" + "\n";
        var (rows, _) = WingetTable.Parse(text);
        Assert.Equal(2, rows.Count);
        Assert.False(rows[0].RequiresExplicitTarget);
        Assert.True(rows[1].RequiresExplicitTarget);
        Assert.Equal("winget", rows[1].Source);
    }

    [Fact]
    public void Only_exact_single_matches_can_be_updated()
    {
        var apps = new[]
        {
            App("Contoso Notes 25.01", "25.01"),
            App("Twin App", "1.0", "a"), App("Twin App", "1.0", "b"),
            App("Drifted App", "9.9"),
        };
        var ups = new[]
        {
            new WingetUpgrade("Contoso Notes 25.01", "Contoso.Notes", "25.01", "26.06", "winget"),
            new WingetUpgrade("Twin App", "Contoso.Twin", "1.0", "2.0", "winget"),
            new WingetUpgrade("Drifted App", "Contoso.Drifted", "1.0", "2.0", "winget"),
            new WingetUpgrade("Not Here", "Contoso.NotHere", "1.0", "2.0", "winget"),
            new WingetUpgrade("Unknown Version", "Contoso.Unknown", "Unknown", "2.0", "winget"),
            new WingetUpgrade("Long name", "Contoso.VeryLongIdentifi…", "1.0", "2.0", "winget"),
        };
        var c = UpdateMatcher.Match(ups, apps);
        Assert.Equal(UpdateMatch.Exact, c[0].Match);
        Assert.True(c[0].CanUpdate);
        Assert.Same(apps[0], c[0].App);
        Assert.Equal(UpdateMatch.Ambiguous, c[1].Match);
        Assert.Equal(UpdateMatch.Ambiguous, c[2].Match);
        Assert.Equal(UpdateMatch.NotInstalledAsDesktopApp, c[3].Match);
        Assert.Equal(UpdateMatch.NotTargetable, c[4].Match);
        Assert.Equal(UpdateMatch.NotTargetable, c[5].Match);
        Assert.Equal(1, c.Count(x => x.CanUpdate));
    }

    [Fact]
    public void Truncated_names_match_by_prefix_only_when_unique()
    {
        var apps = new[] { App("Contoso Suite Professional Edition 2026", "4.2") };
        var c = UpdateMatcher.Match(new[] { new WingetUpgrade("Contoso Suite Professional…", "Contoso.Suite", "4.2", "4.3", "winget") }, apps);
        Assert.Equal(UpdateMatch.Exact, c[0].Match);
    }

    [Theory]
    [InlineData(0u, UpdateOutcomeKind.Updated)]
    [InlineData(0x8A150109u, UpdateOutcomeKind.RestartRequired)]
    [InlineData(0x8A15010Bu, UpdateOutcomeKind.RestartRequired)]
    [InlineData(0x8A15010Au, UpdateOutcomeKind.RestartThenRetry)]
    [InlineData(0x8A15010Cu, UpdateOutcomeKind.Cancelled)]
    [InlineData(0x8A150005u, UpdateOutcomeKind.Cancelled)]
    [InlineData(0x8A15002Bu, UpdateOutcomeKind.NotApplicable)]
    [InlineData(0x8A150101u, UpdateOutcomeKind.InUse)]
    [InlineData(0x8A150107u, UpdateOutcomeKind.NoNetwork)]
    [InlineData(0x8A150045u, UpdateOutcomeKind.SourceUnavailable)]
    [InlineData(0x8A15003Au, UpdateOutcomeKind.BlockedByPolicy)]
    [InlineData(1603u, UpdateOutcomeKind.Failed)]
    public void Documented_exit_codes_map_to_outcomes(uint code, UpdateOutcomeKind expected) =>
        Assert.Equal(expected, WingetExitCodes.Describe(unchecked((int)code)).Kind);

    // ---------- Running a stand-in WinGet (a disposable script), never the real one ----------

    private static string FakeWinget(TempFixture fx, string body)
    {
        var path = Path.Combine(fx.Root, "fake-winget.cmd");
        File.WriteAllText(path, "@echo off\r\nif \"%1\"==\"--version\" (echo v1.30.310& exit /b 0)\r\n" + body + "\r\n");
        return path;
    }

    private static readonly WingetUpgrade Notes = new("Contoso Notes 25.01", "Contoso.Notes", "25.01", "26.06", "winget");

    [Fact]
    public async Task Missing_winget_is_reported_not_thrown()
    {
        var client = new WingetClient { Executable = @"C:\does-not-exist\winget.exe" };
        var d = await client.DiscoverAsync(CancellationToken.None);
        Assert.False(d.WingetAvailable);
        Assert.Equal(UpdateOutcomeKind.WingetMissing, d.Problem);
        var u = await client.UpdateAsync(Notes, null, CancellationToken.None);
        Assert.Equal(UpdateOutcomeKind.WingetMissing, u.Kind);
    }

    [Fact]
    public async Task Discovery_reads_the_table_and_reports_an_unreachable_source()
    {
        using var fx = new TempFixture();
        var lines = Sample(Row("Contoso Notes 25.01", "Contoso.Notes", "25.01", "26.06")).Split('\n').Where(l => l.Length > 0 && !l.Contains('\r'));
        var ok = new WingetClient { Executable = FakeWinget(fx, string.Join("\r\n", lines.Select(l => "echo " + l.Replace("(", "^(").Replace(")", "^)"))) + "\r\nexit /b 0") };
        var d = await ok.DiscoverAsync(CancellationToken.None);
        Assert.True(d.WingetAvailable);
        Assert.Null(d.Problem);
        Assert.Equal("Contoso.Notes", Assert.Single(d.Upgrades).Id);

        var offline = new WingetClient { Executable = FakeWinget(fx, $"echo Failed when searching source: winget\r\nexit /b {unchecked((int)0x8A150045)}") };
        var d2 = await offline.DiscoverAsync(CancellationToken.None);
        Assert.Equal(UpdateOutcomeKind.SourceUnavailable, d2.Problem);
        Assert.Empty(d2.Upgrades);
    }

    [Fact]
    public async Task Update_targets_the_exact_id_and_reports_restart_required()
    {
        using var fx = new TempFixture();
        var args = Path.Combine(fx.Root, "args.txt");
        var client = new WingetClient { Executable = FakeWinget(fx, $"echo %* > \"{args}\"\r\necho Starting package install...\r\nexit /b {unchecked((int)0x8A150109)}") };
        var r = await client.UpdateAsync(Notes, null, CancellationToken.None);
        Assert.Equal(UpdateOutcomeKind.RestartRequired, r.Kind);
        Assert.True(r.Succeeded);
        var used = File.ReadAllText(args);
        Assert.Contains("upgrade --id Contoso.Notes --exact --source winget", used);
    }

    [Fact]
    public async Task Cancel_while_downloading_stops_before_anything_is_installed()
    {
        using var fx = new TempFixture();
        var client = new WingetClient { Executable = FakeWinget(fx, "echo Downloading https://example.invalid/setup.exe\r\nping -n 20 127.0.0.1 >nul\r\necho Starting package install...\r\nexit /b 0") };
        using var cts = new CancellationTokenSource();
        var task = client.UpdateAsync(Notes, line => { if (line.Contains("Downloading")) cts.Cancel(); }, cts.Token);
        var r = await task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(UpdateOutcomeKind.Cancelled, r.Kind);
        Assert.DoesNotContain("Starting package install", r.Output);
    }

    [Fact]
    public async Task Cancel_after_the_installer_started_waits_for_the_real_result()
    {
        using var fx = new TempFixture();
        var client = new WingetClient { Executable = FakeWinget(fx, "echo Downloading x\r\necho Successfully verified installer hash\r\necho Starting package install...\r\nping -n 3 127.0.0.1 >nul\r\nexit /b 0") };
        using var cts = new CancellationTokenSource();
        var r = await client.UpdateAsync(Notes, line => { if (line.Contains("Starting package install")) cts.Cancel(); }, cts.Token);
        Assert.Equal(UpdateOutcomeKind.Updated, r.Kind);
    }

    [Fact]
    public void Success_is_confirmed_against_the_registered_version()
    {
        var before = App("Contoso Notes 25.01", "25.01", "notes");
        var candidate = UpdateMatcher.Match(new[] { Notes }, new[] { before })[0];
        var ok = new UpdateOutcome(UpdateOutcomeKind.Updated, 0, "", "");
        Assert.Equal(UpdateOutcomeKind.Updated, WingetClient.Confirm(ok, candidate, new[] { App("Contoso Notes 26.06", "26.06", "notes") }).Kind);
        Assert.Equal(UpdateOutcomeKind.UpdatedUnconfirmed, WingetClient.Confirm(ok, candidate, new[] { before }).Kind);
    }
}
