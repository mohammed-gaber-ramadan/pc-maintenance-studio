using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using PcMaintenanceStudio.Core.Storage;

namespace PcMaintenanceStudio.Core.Automation;

/// <summary>A self-contained HTML report comparing two storage snapshots (before and after). Created only when the person saves it.</summary>
public static class BeforeAfterReport
{
    public static string Html(GrowthExplanation x)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        static string Signed(long v) => (v >= 0 ? "+" : "−") + Format.Bytes(Math.Abs(v));
        bool rtl = Loc.IsArabic;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(rtl ? "ar" : "en").Append("\" dir=\"").Append(rtl ? "rtl" : "ltr").Append("\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>").Append(E(Loc.T("Storage before and after"))).Append("</title><style>");
        sb.Append("body{font-family:'Segoe UI',sans-serif;margin:32px;color:#1f2937}h1{font-size:24px}h2{font-size:18px;margin-top:28px}");
        sb.Append("table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #e5e7eb;padding:6px 8px;text-align:start}");
        sb.Append("td.path{direction:ltr;unicode-bidi:embed;font-family:Consolas,monospace;font-size:12px}.num{white-space:nowrap}.note{color:#6b7280}</style></head><body>");
        sb.Append("<h1>").Append(E(Loc.T("Storage before and after"))).Append("</h1>");
        sb.Append("<p>").Append(E(Loc.F("Location: {0}", x.Newer.RootPath))).Append("<br>");
        sb.Append(E(Loc.F("Before: {0} ({1})", x.Older.CreatedUtc.ToLocalTime().ToString("g"), Loc.T(x.Older.Origin == "scheduled" ? "scheduled" : "manual")))).Append("<br>");
        sb.Append(E(Loc.F("After: {0} ({1})", x.Newer.CreatedUtc.ToLocalTime().ToString("g"), Loc.T(x.Newer.Origin == "scheduled" ? "scheduled" : "manual")))).Append("</p>");
        sb.Append("<h2>").Append(E(Loc.T("Summary"))).Append("</h2><table>");
        void Row(string k, string v) => sb.Append("<tr><th>").Append(E(k)).Append("</th><td class=\"num\">").Append(E(v)).Append("</td></tr>");
        Row(Loc.T("Measured size of the location"), $"{Format.Bytes(x.Older.ScannedAllocated)} → {Format.Bytes(x.Newer.ScannedAllocated)} ({Signed(x.ScannedChange)})");
        if (x.SameVolume)
        {
            Row(Loc.T("Free space on the drive"), $"{Format.Bytes(x.Older.VolumeFree)} → {Format.Bytes(x.Newer.VolumeFree)}");
            Row(Loc.T("Change in used space"), Signed(x.VolumeUsedChange));
            Row(Loc.T("Explained by the scanned folders"), Signed(x.ScannedChange));
            Row(Loc.T("Not accounted for"), Signed(x.Unaccounted));
        }
        Row(Loc.T("Files"), $"{x.Older.Files:N0} → {x.Newer.Files:N0}");
        sb.Append("</table><p class=\"note\">").Append(E(Loc.T("Why some change may not be accounted for:"))).Append("</p><ul class=\"note\">");
        foreach (var r in x.UnaccountedReasons) sb.Append("<li>").Append(E(Loc.T(r))).Append("</li>");
        sb.Append("</ul>");
        void Table(string title, IEnumerable<FolderGrowth> rows)
        {
            sb.Append("<h2>").Append(E(title)).Append("</h2><table><tr><th>#</th><th>").Append(E(Loc.T("Folder"))).Append("</th><th>")
              .Append(E(Loc.T("Before"))).Append("</th><th>").Append(E(Loc.T("After"))).Append("</th><th>").Append(E(Loc.T("Change"))).Append("</th></tr>");
            int i = 0;
            foreach (var g in rows)
                sb.Append("<tr><td>").Append(++i).Append("</td><td class=\"path\">").Append(E(g.Path)).Append("</td><td class=\"num\">").Append(E(Format.Bytes(g.Before)))
                  .Append("</td><td class=\"num\">").Append(E(Format.Bytes(g.After))).Append("</td><td class=\"num\">").Append(E(Signed(g.Delta))).Append("</td></tr>");
            if (i == 0) sb.Append("<tr><td colspan=\"5\" class=\"note\">").Append(E(Loc.T("None."))).Append("</td></tr>");
            sb.Append("</table>");
        }
        Table(Loc.T("Folders that grew the most"), x.TopGrowing);
        Table(Loc.T("Folders that shrank the most"), x.TopShrinking.Take(10));
        sb.Append("<p class=\"note\">").Append(E(Loc.F("Created by PC Maintenance Studio {0} from snapshots stored on this PC. Snapshots contain folder sizes only.",
            Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)))).Append("</p></body></html>");
        return sb.ToString();
    }
}

/// <summary>
/// A diagnostic report the person can read before saving: app and Windows versions, settings, recent activity
/// counts, scheduled-run log and the error log, with personal details replaced. Nothing is sent anywhere.
/// </summary>
public static class DiagnosticReport
{
    public sealed record Section(string Title, string Body);

    public static List<Section> Build()
    {
        var s = AppSettings.Current;
        var sections = new List<Section>
        {
            new("App and Windows", string.Join("\n", new[]
            {
                $"PC Maintenance Studio {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}",
                $"Windows {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})",
                RuntimeInformation.FrameworkDescription,
                $"Running as administrator: {AppPaths.IsAdministrator()}",
                $"Language: {Loc.Language}; culture: {System.Globalization.CultureInfo.InstalledUICulture.Name}",
            })),
            new("Settings", string.Join("\n", new[]
            {
                $"Theme: {s.Theme}; default cleanup method: {s.DefaultCleanupMethod}; scan when Disk Cleanup opens: {s.ScanWhenCleanupOpens}",
                $"Scheduled snapshots: {(s.ScheduleEnabled ? "on" : "off")} ({s.ScheduleFrequency} at {s.ScheduleTime}, location {s.ScheduleRoot}, keep {s.SnapshotsToKeep})",
                $"Alerts: folder growth {s.AlertFolderGrowthMB} MB, drive growth {s.AlertDriveGrowthMB} MB, repeat after {s.AlertSuppressDays} days",
            })),
        };
        var history = HistoryStore.Load();
        sections.Add(new("Recent activity (counts only)", history.Count == 0 ? "No activity." : string.Join("\n",
            history.Take(20).Select(h => $"{h.Time:yyyy-MM-dd HH:mm}  {h.Kind,-8} done {h.Succeeded}, skipped {h.Skipped}, failed {h.Failed}, freed {h.BytesFreed:N0} bytes, recycled {h.BytesRecycled:N0} bytes"))));
        var log = ScheduledSnapshotRunner.Log();
        sections.Add(new("Scheduled snapshot runs", log.Count == 0 ? "None." : string.Join("\n",
            log.Take(20).Select(r => $"{r.StartedUtc:yyyy-MM-dd HH:mm}Z  {r.Result}: {r.Detail} (alerts {r.Alerts}, suppressed {r.AlertsSuppressed}, old snapshots removed {r.SnapshotsRemoved})"))));
        var snaps = SnapshotStore.List();
        sections.Add(new("Snapshots", snaps.Count == 0 ? "None." : string.Join("\n",
            snaps.Take(20).Select(x => $"{x.CreatedUtc:yyyy-MM-dd HH:mm}Z  {x.RootPath}  {x.Origin}  {(x.Complete ? "complete" : "partial")}  {x.ScannedAllocated:N0} bytes  {x.FolderSizes.Count:N0} folders"))));
        var errors = Path.Combine(AppPaths.DataRoot, "errors.log");
        string tail = "None.";
        try
        {
            if (File.Exists(errors))
            {
                var text = File.ReadAllText(errors);
                tail = text.Length > 20_000 ? "…" + text[^20_000..] : text;
            }
        }
        catch (Exception ex) { tail = "Could not read the error log: " + ex.Message; }
        sections.Add(new("Error log (most recent part)", tail.Trim()));
        return sections.Select(x => new Section(x.Title, Redactor.Redact(x.Body))).ToList();
    }

    public static string Text(IEnumerable<Section> sections) =>
        "PC Maintenance Studio diagnostic report\nCreated " + DateTime.UtcNow.ToString("u") + "\nPersonal details are replaced with placeholders such as <user>.\n\n" +
        string.Join("\n\n", sections.Select(s => "== " + s.Title + " ==\n" + s.Body)) + "\n";
}

/// <summary>Replaces personal details in diagnostic text.</summary>
public static class Redactor
{
    public static string Redact(string text, string? userName = null, string? machineName = null, string? profile = null)
    {
        if (string.IsNullOrEmpty(text)) return text;
        userName ??= Environment.UserName;
        machineName ??= Environment.MachineName;
        profile ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 3) text = Regex.Replace(text, Regex.Escape(profile), "%USERPROFILE%", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"[A-Za-z]:\\Users\\[^\\\r\n""<>|]+", m => m.Value[..9] + "<user>", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", "<email>");
        text = Regex.Replace(text, @"S-1-5-21-\d+-\d+-\d+-\d+", "<sid>");
        if (machineName.Length >= 3) text = Regex.Replace(text, @"\b" + Regex.Escape(machineName) + @"\b", "<computer>", RegexOptions.IgnoreCase);
        if (userName.Length >= 3) text = Regex.Replace(text, @"\b" + Regex.Escape(userName) + @"\b", "<user>", RegexOptions.IgnoreCase);
        return text;
    }
}
