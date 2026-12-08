using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PcMaintenanceStudio.Core.Apps;

/// <summary>One row of "winget upgrade": a package WinGet says has a newer version.</summary>
public sealed record WingetUpgrade(string Name, string Id, string Version, string Available, string Source, bool RequiresExplicitTarget = false)
{
    public bool NameTruncated => Name.EndsWith('…');
    public bool IdTruncated => Id.EndsWith('…');
    public static bool IsKnownVersion(string v) => v.Length > 0 && char.IsAsciiDigit(v[0]);
    public bool VersionKnown => IsKnownVersion(Version);
    public bool AvailableKnown => IsKnownVersion(Available);
}

public enum UpdateMatch { Exact, Ambiguous, NotInstalledAsDesktopApp, NotTargetable }

/// <summary>A WinGet update linked (or not) to exactly one installed desktop app.</summary>
public sealed class UpdateCandidate
{
    public required WingetUpgrade Package { get; init; }
    public InstalledApp? App { get; init; }
    public UpdateMatch Match { get; init; }
    /// <summary>Why it is read-only, or how it matched (English).</summary>
    public string Why { get; init; } = "";
    public bool CanUpdate => Match == UpdateMatch.Exact;
}

public enum UpdateOutcomeKind
{
    Updated, UpdatedUnconfirmed, RestartRequired, RestartThenRetry, Cancelled, NotApplicable, InUse, NoNetwork,
    SourceUnavailable, BlockedByPolicy, NotFound, AgreementsNotAccepted, WingetMissing, Failed,
}

public sealed record UpdateOutcome(UpdateOutcomeKind Kind, long ExitCode, string Message, string Output)
{
    public bool Succeeded => Kind is UpdateOutcomeKind.Updated or UpdateOutcomeKind.UpdatedUnconfirmed or UpdateOutcomeKind.RestartRequired;
}

public sealed record DiscoveryResult(bool WingetAvailable, string WingetVersion, List<WingetUpgrade> Upgrades, int UnparsedRows, UpdateOutcomeKind? Problem, string Message, bool Cancelled);

/// <summary>Reads the fixed-width tables WinGet prints (column positions come from the header; wide characters count as two cells).</summary>
public static class WingetTable
{
    public static (List<WingetUpgrade> Rows, int Unparsed) Parse(string output, string defaultSource = "winget")
    {
        var rows = new List<WingetUpgrade>();
        int unparsed = 0, table = 0;
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(CleanLine).ToList();
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            if (!IsRule(lines[i + 1]) || lines[i].Trim().Length == 0) continue;
            var starts = ColumnStarts(lines[i]);
            if (starts.Count < 4) continue;
            table++;
            for (int r = i + 2; r < lines.Count; r++)
            {
                var line = lines[r];
                if (line.Trim().Length == 0 || (r + 1 < lines.Count && IsRule(lines[r + 1]))) break;
                if (CellWidth(line) <= starts[1]) break;   // a summary line such as "43 upgrades available." ends the table
                var f = Fields(line, starts);
                if (f.Count < 4 || f[1].Length == 0 || f[1].Contains(' ') || f[0].Length == 0) { unparsed++; continue; }
                rows.Add(new WingetUpgrade(f[0], f[1], f[2], f[3], f.Count > 4 && f[4].Length > 0 ? f[4] : defaultSource, table > 1));
                i = r;
            }
        }
        return (rows, unparsed);
    }

    /// <summary>Drops console progress (text before a carriage return, spinner backspaces).</summary>
    private static string CleanLine(string line)
    {
        int cr = line.LastIndexOf('\r');
        if (cr >= 0) line = line[(cr + 1)..];
        return line.Replace("\b", "");
    }

    private static bool IsRule(string line) => line.Trim().Length >= 10 && line.Trim().All(c => c == '-');

    /// <summary>Cell positions where columns start: header words separated by two or more spaces (or one space when that gives too few).</summary>
    public static List<int> ColumnStarts(string header)
    {
        var starts = Starts(header, new Regex(@"\S+(?: \S+)*"));
        if (starts.Count < 4) starts = Starts(header, new Regex(@"\S+"));
        return starts;
    }

    private static List<int> Starts(string header, Regex token)
    {
        var list = new List<int>();
        foreach (Match m in token.Matches(header)) list.Add(CellWidth(header.AsSpan(0, m.Index)));
        return list;
    }

    private static List<string> Fields(string line, List<int> starts)
    {
        var fields = new List<string>();
        for (int c = 0; c < starts.Count; c++)
        {
            int from = IndexAtCell(line, starts[c]);
            int to = c + 1 < starts.Count ? IndexAtCell(line, starts[c + 1]) : line.Length;
            fields.Add(from >= line.Length || to <= from ? "" : line[from..Math.Min(to, line.Length)].Trim());
        }
        return fields;
    }

    private static int IndexAtCell(string line, int cell)
    {
        int width = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (width >= cell) return i;
            width += CharWidth(line, ref i);
        }
        return line.Length;
    }

    public static int CellWidth(ReadOnlySpan<char> s)
    {
        int w = 0;
        var str = s.ToString();
        for (int i = 0; i < str.Length; i++) w += CharWidth(str, ref i);
        return w;
    }

    /// <summary>Console cells used by the character at i (East Asian wide and full-width characters and emoji take two).</summary>
    private static int CharWidth(string s, ref int i)
    {
        if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length) { i++; return 2; }
        int c = s[i];
        bool wide = c is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
            or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6;
        return wide ? 2 : 1;
    }
}

public static class UpdateMatcher
{
    /// <summary>Links each WinGet update to exactly one installed desktop app, or keeps it read-only with the reason.</summary>
    public static List<UpdateCandidate> Match(IEnumerable<WingetUpgrade> upgrades, IReadOnlyList<InstalledApp> apps)
    {
        var list = new List<UpdateCandidate>();
        foreach (var u in upgrades)
        {
            if (u.IdTruncated)
            {
                list.Add(new UpdateCandidate { Package = u, Match = UpdateMatch.NotTargetable, Why = "WinGet shortened the package id, so it can't be targeted exactly. Update it from the app itself." });
                continue;
            }
            if (!u.VersionKnown || !u.AvailableKnown)
            {
                list.Add(new UpdateCandidate { Package = u, Match = UpdateMatch.NotTargetable, Why = "The installed or available version is unknown, so an update could reinstall or downgrade it. Use the app's own updater." });
                continue;
            }
            bool NameMatches(InstalledApp a) => u.NameTruncated
                ? a.DisplayName.StartsWith(u.Name.TrimEnd('…'), StringComparison.OrdinalIgnoreCase)
                : string.Equals(a.DisplayName, u.Name, StringComparison.OrdinalIgnoreCase);
            var byName = apps.Where(NameMatches).ToList();
            var exact = byName.Where(a => string.Equals(a.Version, u.Version, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1)
                list.Add(new UpdateCandidate { Package = u, App = exact[0], Match = UpdateMatch.Exact, Why = "Matches one installed app by name and version." });
            else if (exact.Count > 1)
                list.Add(new UpdateCandidate { Package = u, Match = UpdateMatch.Ambiguous, Why = $"{exact.Count} installed apps have this name and version; it isn't clear which one would change." });
            else if (byName.Count > 0)
                list.Add(new UpdateCandidate { Package = u, App = byName.Count == 1 ? byName[0] : null, Match = UpdateMatch.Ambiguous, Why = "An app with this name is installed, but its version doesn't match what WinGet reports." });
            else
                list.Add(new UpdateCandidate { Package = u, Match = UpdateMatch.NotInstalledAsDesktopApp, Why = "WinGet found it, but no installed desktop app here matches it exactly." });
        }
        return list;
    }
}

/// <summary>What WinGet's documented return codes mean for an update.</summary>
public static class WingetExitCodes
{
    public static (UpdateOutcomeKind Kind, string Message) Describe(long exitCode)
    {
        uint code = unchecked((uint)exitCode);
        return code switch
        {
            0 => (UpdateOutcomeKind.Updated, "WinGet reported the update as installed."),
            0x8A150109 => (UpdateOutcomeKind.RestartRequired, "Updated. Restart your PC to finish."),
            0x8A15010B => (UpdateOutcomeKind.RestartRequired, "Updated. Windows will restart to finish."),
            0x8A15010A => (UpdateOutcomeKind.RestartThenRetry, "Not updated: restart your PC, then try again."),
            0x8A15010C or 0x8A150005 => (UpdateOutcomeKind.Cancelled, "Cancelled. The app was not changed."),
            0x8A15002B or 0x8A15004F => (UpdateOutcomeKind.NotApplicable, "No applicable update was found (it may already be up to date)."),
            0x8A150014 => (UpdateOutcomeKind.NotFound, "WinGet could not find this package any more."),
            0x8A150101 or 0x8A150103 or 0x8A150111 => (UpdateOutcomeKind.InUse, "Not updated: the app or its files are in use. Close it, then try again."),
            0x8A150102 => (UpdateOutcomeKind.InUse, "Not updated: another installation is in progress. Try again later."),
            0x8A150107 => (UpdateOutcomeKind.NoNetwork, "Not updated: an internet connection is needed."),
            0x8A15000F or 0x8A150045 or 0x8A15003B or 0x8A150044 or 0x8A150015 or 0x8A15000B or 0x8A150040 or 0x8A15005E
                => (UpdateOutcomeKind.SourceUnavailable, "The WinGet source could not be reached or read."),
            0x8A15003A => (UpdateOutcomeKind.BlockedByPolicy, "Blocked by your organization's policy."),
            0x8A150041 or 0x8A150046 => (UpdateOutcomeKind.AgreementsNotAccepted, "The package or source agreements were not accepted."),
            0x8A150105 => (UpdateOutcomeKind.Failed, "Not updated: there isn't enough disk space."),
            0x8A150011 => (UpdateOutcomeKind.Failed, "Not updated: the downloaded installer didn't match its expected hash."),
            0x8A150008 => (UpdateOutcomeKind.Failed, "Not updated: the installer could not be downloaded."),
            0x8A150114 => (UpdateOutcomeKind.Failed, "Not updated: this installer can't upgrade an existing installation."),
            _ => (UpdateOutcomeKind.Failed, $"Not updated: WinGet exit code 0x{code:X8}."),
        };
    }
}

/// <summary>Runs WinGet on demand. Discovery only reads; an update runs only for one package the person approved.</summary>
public sealed class WingetClient
{
    public string Executable { get; init; } = "winget";

    private sealed record RunResult(int ExitCode, string Output, bool Killed);

    private async Task<RunResult> RunAsync(IEnumerable<string> args, Action<string>? onLine, Func<bool> mayKill, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        var sb = new StringBuilder();
        void Add(string? line)
        {
            if (line == null) return;
            lock (sb) sb.AppendLine(line);
            onLine?.Invoke(line);
        }
        p.OutputDataReceived += (_, e) => Add(e.Data);
        p.ErrorDataReceived += (_, e) => Add(e.Data);
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        bool killed = false;
        using (ct.Register(() =>
        {
            if (!mayKill()) return;
            try { p.Kill(entireProcessTree: true); killed = true; } catch { }
        }))
        {
            await p.WaitForExitAsync(CancellationToken.None);
        }
        p.WaitForExit();
        lock (sb) return new RunResult(p.ExitCode, sb.ToString(), killed);
    }

    public async Task<(bool Available, string Version)> ProbeAsync(CancellationToken ct)
    {
        try
        {
            var r = await RunAsync(new[] { "--version" }, null, () => true, ct);
            var v = r.Output.Trim().Split('\n').LastOrDefault()?.Trim() ?? "";
            return (r.ExitCode == 0 && v.StartsWith('v'), v);
        }
        catch (Win32Exception) { return (false, ""); }
        catch (FileNotFoundException) { return (false, ""); }
    }

    /// <summary>Lists available updates from the "winget" source (read-only; WinGet may refresh its source index).</summary>
    public async Task<DiscoveryResult> DiscoverAsync(CancellationToken ct)
    {
        var (ok, version) = await ProbeAsync(ct);
        if (!ok) return new DiscoveryResult(false, "", new(), 0, UpdateOutcomeKind.WingetMissing,
            "WinGet (App Installer) is not available on this PC. Install or update App Installer from the Microsoft Store to check for updates here.", false);
        RunResult r;
        try
        {
            r = await RunAsync(new[] { "upgrade", "--include-unknown", "--source", "winget", "--accept-source-agreements", "--disable-interactivity" }, null, () => true, ct);
        }
        catch (Exception ex) { return new DiscoveryResult(true, version, new(), 0, UpdateOutcomeKind.Failed, "WinGet could not be started: " + ex.Message, false); }
        if (r.Killed || ct.IsCancellationRequested) return new DiscoveryResult(true, version, new(), 0, null, "Check for updates cancelled.", true);
        var (rows, unparsed) = WingetTable.Parse(r.Output);
        uint code = unchecked((uint)r.ExitCode);
        if (code == 0 || code == 0x8A150014 || rows.Count > 0)
            return new DiscoveryResult(true, version, rows, unparsed, null, "", false);
        var (kind, message) = WingetExitCodes.Describe(r.ExitCode);
        return new DiscoveryResult(true, version, rows, unparsed, kind, message, false);
    }

    /// <summary>
    /// Updates one package by its exact id from its source. Cancel stops it only while WinGet is still downloading
    /// (nothing installed yet); once the installer has started it is left to finish and its result is reported.
    /// </summary>
    public async Task<UpdateOutcome> UpdateAsync(WingetUpgrade package, Action<string>? onLine, CancellationToken ct)
    {
        bool downloading = false, installing = false;
        void Watch(string line)
        {
            if (line.Contains("Downloading", StringComparison.OrdinalIgnoreCase)) downloading = true;
            if (line.Contains("Starting package install", StringComparison.OrdinalIgnoreCase) || line.Contains("Successfully verified installer hash", StringComparison.OrdinalIgnoreCase))
                installing = true;
            onLine?.Invoke(line);
        }
        RunResult r;
        try
        {
            r = await RunAsync(new[]
            {
                "upgrade", "--id", package.Id, "--exact", "--source", package.Source,
                "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity",
            }, Watch, () => downloading && !installing, ct);
        }
        catch (Win32Exception) { return new UpdateOutcome(UpdateOutcomeKind.WingetMissing, -1, "WinGet is not available on this PC.", ""); }
        if (r.Killed) return new UpdateOutcome(UpdateOutcomeKind.Cancelled, r.ExitCode, "Cancelled while downloading. Nothing was installed.", r.Output);
        var (kind, message) = WingetExitCodes.Describe(r.ExitCode);
        return new UpdateOutcome(kind, r.ExitCode, message, r.Output);
    }

    /// <summary>After WinGet reports success, checks the app's registered version so success isn't claimed without evidence.</summary>
    public static UpdateOutcome Confirm(UpdateOutcome outcome, UpdateCandidate candidate, IReadOnlyList<InstalledApp> appsNow)
    {
        if (outcome.Kind != UpdateOutcomeKind.Updated || candidate.App == null) return outcome;
        var now = appsNow.FirstOrDefault(a => a.Hive == candidate.App.Hive && a.View == candidate.App.View
                                              && string.Equals(a.KeyName, candidate.App.KeyName, StringComparison.OrdinalIgnoreCase))
                  ?? appsNow.FirstOrDefault(a => string.Equals(a.DisplayName, candidate.App.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (now != null && !string.Equals(now.Version, candidate.Package.Version, StringComparison.OrdinalIgnoreCase))
            return outcome with { Message = $"Updated: Windows now lists version {now.Version}." };
        return outcome with
        {
            Kind = UpdateOutcomeKind.UpdatedUnconfirmed,
            Message = "WinGet reported success, but Windows still lists the old version. Check the app, or restart and refresh.",
        };
    }
}
