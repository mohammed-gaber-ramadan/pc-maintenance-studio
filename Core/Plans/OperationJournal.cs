using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core.Plans;

/// <summary>Receives what a cleanup is about to do and what it did, item by item.</summary>
public interface ICleanupJournal
{
    /// <summary>Called (and made durable) before the items are acted on.</summary>
    void Intent(IReadOnlyList<string> paths);
    void Outcome(ItemResult result);
}

public sealed class JournalItem
{
    public int I { get; set; }
    public string P { get; set; } = "";
    public long S { get; set; }
    public string C { get; set; } = "";
}

public sealed class JournalHeader
{
    public Guid PlanId { get; set; }
    public string Title { get; set; } = "";
    public DateTime StartedUtc { get; set; }
    public CleanupMethod Method { get; set; }
    public List<JournalItem> Items { get; set; } = new();
}

/// <summary>One line of the journal after the header.</summary>
public sealed class JournalLine
{
    /// <summary>i = intent, o = outcome, e = end, r = recovered.</summary>
    public string K { get; set; } = "";
    public List<int>? Is { get; set; }
    public int I { get; set; } = -1;
    public string? P { get; set; }
    public Outcome? O { get; set; }
    public string? D { get; set; }
    public long B { get; set; }
    public string? R { get; set; }
    public bool Cancelled { get; set; }
}

/// <summary>
/// Durable, append-only record of one plan's execution (%LOCALAPPDATA%\PC Maintenance Studio\Journal). Each intent
/// is flushed to disk before the action, each outcome after it, and an end line when the run finishes. A journal
/// without an end line means the app stopped mid-run; <see cref="JournalRecovery"/> reports it on the next start
/// without repeating anything. A plan id can only ever be started once.
/// </summary>
public sealed class OperationJournal : ICleanupJournal, IDisposable
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() },
    };

    private readonly FileStream _stream;
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private bool _ended;

    public static string Folder => Path.Combine(AppPaths.DataRoot, "Journal");
    public static string DoneFolder => Path.Combine(Folder, "Done");
    public string FilePath { get; }

    private OperationJournal(string file, FileStream stream, JournalHeader header)
    {
        FilePath = file;
        _stream = stream;
        foreach (var i in header.Items) _index.TryAdd(i.P, i.I);
    }

    public static bool WasStarted(Guid planId) =>
        File.Exists(Path.Combine(Folder, planId + ".journal")) || File.Exists(Path.Combine(DoneFolder, planId + ".journal"));

    /// <summary>Opens a new journal for a plan. Refuses a plan that was already started, so a plan can't run twice.</summary>
    public static OperationJournal Start(MaintenancePlan plan, string title)
    {
        Directory.CreateDirectory(Folder);
        if (WasStarted(plan.Id)) throw new InvalidOperationException("This plan was already run. Scan again to make a new plan.");
        var header = new JournalHeader
        {
            PlanId = plan.Id, Title = title, StartedUtc = DateTime.UtcNow, Method = plan.Method,
            Items = plan.ToExecute.Select(i => new JournalItem { I = i.Index, P = i.Path, S = i.Size, C = i.CategoryId }).ToList(),
        };
        var file = Path.Combine(Folder, plan.Id + ".journal");
        var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
        var j = new OperationJournal(file, fs, header);
        j.WriteLine(JsonSerializer.Serialize(header, Json));
        return j;
    }

    public void Intent(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        Write(new JournalLine { K = "i", Is = paths.Select(p => _index.TryGetValue(p, out var i) ? i : -1).ToList(),
            P = paths.Any(p => !_index.ContainsKey(p)) ? string.Join("|", paths.Where(p => !_index.ContainsKey(p))) : null });
    }

    public void Outcome(ItemResult r) =>
        Write(new JournalLine { K = "o", I = _index.TryGetValue(r.Location, out var i) ? i : -1, P = _index.ContainsKey(r.Location) ? null : r.Location,
            O = r.Outcome, D = r.Detail, B = r.Bytes, R = r.Recovery });

    /// <summary>Writes the end line and moves the journal to Done.</summary>
    public void Complete(bool cancelled)
    {
        Write(new JournalLine { K = "e", Cancelled = cancelled });
        _ended = true;
        _stream.Dispose();
        Directory.CreateDirectory(DoneFolder);
        try { File.Move(FilePath, Path.Combine(DoneFolder, Path.GetFileName(FilePath)), overwrite: false); } catch { }
    }

    private void Write(JournalLine line) => WriteLine(JsonSerializer.Serialize(line, Json));

    private void WriteLine(string json)
    {
        lock (_gate)
        {
            if (_ended) return;
            var bytes = Encoding.UTF8.GetBytes(json + "\n");
            _stream.Write(bytes);
            _stream.Flush(flushToDisk: true);
        }
    }

    /// <summary>Closes the file without an end line (what a crash leaves behind). Recovery picks it up on the next start.</summary>
    public void Dispose()
    {
        if (!_ended) _stream.Dispose();
    }
}

/// <summary>What recovery found for one interrupted run.</summary>
public sealed class InterruptedSession
{
    public required JournalHeader Header { get; init; }
    public required OperationReport Report { get; init; }
    public int Confirmed { get; init; }
    public int Unfinished { get; init; }
    public int NeverStarted { get; init; }
}

/// <summary>
/// Reports runs that stopped before finishing (the app closed, crashed or the PC restarted). It never repeats or
/// continues an action: items that were recorded as done keep their recorded outcome; items that were about to be
/// acted on are checked as they are now (still there, in the Recycle Bin, or gone); items never started are listed
/// as not processed. The journal is then closed so the same run is never reported or acted on again.
/// </summary>
public static class JournalRecovery
{
    /// <summary>Recovers every interrupted run, or only <paramref name="planId"/>.</summary>
    public static List<InterruptedSession> Recover(Guid? planId = null)
    {
        var sessions = new List<InterruptedSession>();
        if (!Directory.Exists(OperationJournal.Folder)) return sessions;
        var pattern = planId == null ? "*.journal" : planId + ".journal";
        foreach (var file in Directory.EnumerateFiles(OperationJournal.Folder, pattern).ToList())
        {
            var s = RecoverOne(file);
            if (s != null) sessions.Add(s);
        }
        return sessions;
    }

    private static InterruptedSession? RecoverOne(string file)
    {
        string[] lines;
        try
        {
            // Exclusive open: a run that is still going (another copy of the app) keeps the file open and is left alone.
            using var fs = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch { return null; }
        if (lines.Length == 0) { TryArchive(file); return null; }
        JournalHeader? header;
        try { header = JsonSerializer.Deserialize<JournalHeader>(lines[0], OperationJournal.Json); }
        catch { header = null; }
        if (header == null) { TryArchive(file); return null; }

        var outcomes = new Dictionary<int, JournalLine>();
        var extra = new List<JournalLine>();
        var intended = new HashSet<int>();
        bool ended = false;
        foreach (var raw in lines.Skip(1))
        {
            JournalLine? l;
            try { l = JsonSerializer.Deserialize<JournalLine>(raw, OperationJournal.Json); }
            catch { continue; }                      // a line cut short by the interruption
            if (l == null) continue;
            switch (l.K)
            {
                case "i": foreach (var i in l.Is ?? new()) if (i >= 0) intended.Add(i); break;
                case "o": if (l.I >= 0) outcomes[l.I] = l; else extra.Add(l); break;
                case "e": case "r": ended = true; break;
            }
        }
        if (ended) { TryArchive(file); return null; }

        var report = new OperationReport();
        int confirmed = 0, unfinished = 0, never = 0;
        foreach (var item in header.Items)
        {
            if (outcomes.TryGetValue(item.I, out var o) && o.O != null)
            {
                report.Add(new ItemResult { Location = item.P, Outcome = o.O.Value, Detail = o.D ?? "", Bytes = o.B, Recovery = o.R });
                confirmed++;
            }
            else if (intended.Contains(item.I))
            {
                report.Add(CheckNow(item, header));
                unfinished++;
            }
            else never++;
        }
        foreach (var o in extra.Where(e => e.O != null))
            report.Add(new ItemResult { Location = o.P ?? "", Outcome = o.O!.Value, Detail = o.D ?? "", Bytes = o.B, Recovery = o.R });
        report.NotProcessed = never;
        report.Cancelled = true;
        report.Notes.Add("The app stopped before this cleanup finished. Nothing was repeated; scan again to clean what was not processed.");

        // Close the journal: append the recovery marker and archive it so this run is never reported or acted on again.
        try { File.AppendAllText(file, JsonSerializer.Serialize(new JournalLine { K = "r" }, OperationJournal.Json) + "\n"); } catch { }
        TryArchive(file);
        return new InterruptedSession { Header = header, Report = report, Confirmed = confirmed, Unfinished = unfinished, NeverStarted = never };
    }

    /// <summary>An item that was about to be removed when the app stopped: report what is true now, without acting.</summary>
    private static ItemResult CheckNow(JournalItem item, JournalHeader header)
    {
        if (item.P.StartsWith("Recycle Bin", StringComparison.Ordinal))
            return ItemResult.Skip(item.P, "The app stopped while emptying the Recycle Bin; check the Recycle Bin. Nothing was repeated.");
        bool exists;
        try { exists = Path.Exists(item.P); } catch { exists = true; }
        if (exists)
            return ItemResult.Skip(item.P, "Not removed: the app stopped before this item was finished. It was not retried.", item.S);
        if (RecycleBinRestore.FindAll(item.P).Any(e => e.DeletedUtc >= header.StartedUtc.AddMinutes(-1)))
            return new ItemResult
            {
                Location = item.P, Outcome = Outcome.Recycled, Bytes = item.S, Recovery = "Recycle Bin (restore from there)",
                Detail = "Confirmed in the Recycle Bin after the interruption.",
            };
        // Gone, but the removal can't be confirmed: don't count it as freed space.
        return ItemResult.Skip(item.P, "No longer present, but its removal could not be confirmed after the interruption; not counted as freed.");
    }

    private static void TryArchive(string file)
    {
        try
        {
            Directory.CreateDirectory(OperationJournal.DoneFolder);
            File.Move(file, Path.Combine(OperationJournal.DoneFolder, Path.GetFileName(file)), overwrite: true);
        }
        catch { }
    }
}
