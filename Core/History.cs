using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcMaintenanceStudio.Core;

public sealed class HistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Time { get; set; } = DateTime.Now;
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public long BytesFreed { get; set; }
    public long BytesRecycled { get; set; }
    public int Succeeded { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public string? BackupFolder { get; set; }
    public List<ItemResult> Items { get; set; } = new();
    public int ItemsOmitted { get; set; }

    [JsonIgnore] public string TimeText => Time.ToString("g");
    [JsonIgnore] public bool HasRecycled => Items.Any(i => i.Outcome == Outcome.Recycled);
    [JsonIgnore] public bool HasRegistryBackups => Items.Any(i => i.IsRegistryBackup);

    /// <summary>Builds an entry, keeping every skip/failure/backup and up to 2,000 successful file rows.</summary>
    public static HistoryEntry From(string kind, string title, OperationReport report, string? backupFolder = null)
    {
        var entry = new HistoryEntry
        {
            Kind = kind, Title = title, Summary = report.Summarize(), BytesFreed = report.BytesFreed,
            BytesRecycled = report.BytesRecycled, Succeeded = report.Succeeded, Skipped = report.Skipped,
            Failed = report.Failed, BackupFolder = backupFolder,
        };
        int kept = 0;
        foreach (var item in report.Items)
        {
            bool important = item.Outcome is Outcome.Skipped or Outcome.Failed || item.IsRegistryBackup || item.Recovery?.EndsWith(".reg") == true;
            if (important || kept < 2000) { entry.Items.Add(item); if (!important) kept++; }
            else entry.ItemsOmitted++;
        }
        return entry;
    }
}

public static class HistoryStore
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static List<HistoryEntry> Load()
    {
        lock (Gate)
        {
            try
            {
                if (!File.Exists(AppPaths.HistoryFile)) return new List<HistoryEntry>();
                return JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(AppPaths.HistoryFile), Json) ?? new List<HistoryEntry>();
            }
            catch { return new List<HistoryEntry>(); }
        }
    }

    public static void Add(HistoryEntry entry)
    {
        lock (Gate)
        {
            var all = Load();
            all.Insert(0, entry);
            if (all.Count > 200) all.RemoveRange(200, all.Count - 200);
            Save(all);
        }
    }

    public static void Clear()
    {
        lock (Gate) Save(new List<HistoryEntry>());
    }

    private static void Save(List<HistoryEntry> all)
    {
        Directory.CreateDirectory(AppPaths.DataRoot);
        var tmp = AppPaths.HistoryFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(all, Json));
        File.Move(tmp, AppPaths.HistoryFile, overwrite: true);
    }
}
