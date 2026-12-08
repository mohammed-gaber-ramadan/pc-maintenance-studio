using System.Text.Json.Serialization;

namespace PcMaintenanceStudio.Core;

public enum Outcome { Deleted, Recycled, BackedUpAndDeleted, Skipped, Failed, Restored, Updated }

/// <summary>What happened to one file, folder or registry key.</summary>
public sealed class ItemResult
{
    public string Location { get; set; } = "";
    public Outcome Outcome { get; set; }
    public string Detail { get; set; } = "";
    public long Bytes { get; set; }
    /// <summary>How to get it back: "Recycle Bin" or the path of a registry backup file.</summary>
    public string? Recovery { get; set; }
    /// <summary>For registry backups: restore into the 32-bit registry view.</summary>
    public bool Is32BitRegistry { get; set; }

    [JsonIgnore]
    public bool IsRegistryBackup => Outcome == Outcome.BackedUpAndDeleted && Recovery != null && Recovery.EndsWith(".reg", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string OutcomeText => Loc.T(Outcome switch
    {
        Outcome.Deleted => "Deleted permanently",
        Outcome.Recycled => "Moved to Recycle Bin",
        Outcome.BackedUpAndDeleted => "Backed up, then removed",
        Outcome.Skipped => "Skipped",
        Outcome.Restored => "Restored",
        Outcome.Updated => "Updated",
        _ => "Failed",
    });

    /// <summary>The reason in the current language.</summary>
    [JsonIgnore] public string DetailText => Loc.T(Detail);

    [JsonIgnore] public string RecoveryText => Recovery == null ? "" : Loc.T(Recovery);

    [JsonIgnore]
    public string SizeText => Bytes > 0 ? Format.Bytes(Bytes) : "";

    public override string ToString() => $"{OutcomeText}: {Location}";

    public static ItemResult Skip(string location, string why, long bytes = 0) =>
        new() { Location = location, Outcome = Outcome.Skipped, Detail = why, Bytes = bytes };

    public static ItemResult Fail(string location, string why, long bytes = 0) =>
        new() { Location = location, Outcome = Outcome.Failed, Detail = why, Bytes = bytes };
}

/// <summary>Accurate totals for one operation: only items verified gone count as reclaimed.</summary>
public sealed class OperationReport
{
    public List<ItemResult> Items { get; set; } = new();
    public bool Cancelled { get; set; }
    public int NotProcessed { get; set; }
    public List<string> Notes { get; set; } = new();
    /// <summary>Empty folders removed after their files were cleaned.</summary>
    public int EmptyFoldersRemoved { get; set; }

    [JsonIgnore] public long BytesFreed => Items.Where(i => i.Outcome is Outcome.Deleted or Outcome.BackedUpAndDeleted).Sum(i => i.Bytes);
    [JsonIgnore] public long BytesRecycled => Items.Where(i => i.Outcome == Outcome.Recycled).Sum(i => i.Bytes);
    [JsonIgnore] public int Succeeded => Items.Count(i => i.Outcome is Outcome.Deleted or Outcome.Recycled or Outcome.BackedUpAndDeleted or Outcome.Restored or Outcome.Updated);
    [JsonIgnore] public int Skipped => Items.Count(i => i.Outcome == Outcome.Skipped);
    [JsonIgnore] public int Failed => Items.Count(i => i.Outcome == Outcome.Failed);

    public void Add(ItemResult r) => Items.Add(r);

    public void Merge(OperationReport other)
    {
        Items.AddRange(other.Items);
        Cancelled |= other.Cancelled;
        NotProcessed += other.NotProcessed;
        EmptyFoldersRemoved += other.EmptyFoldersRemoved;
        Notes.AddRange(other.Notes);
    }

    public string Summarize()
    {
        var parts = new List<string>();
        if (BytesFreed > 0) parts.Add(Loc.F("{0} freed", Format.Bytes(BytesFreed)));
        if (BytesRecycled > 0) parts.Add(Loc.F("{0} moved to the Recycle Bin", Format.Bytes(BytesRecycled)));
        parts.Add(Loc.F("{0} done", Format.Count(Succeeded, "item")));
        if (Skipped > 0) parts.Add(Loc.F("{0:N0} skipped", Skipped));
        if (Failed > 0) parts.Add(Loc.F("{0:N0} failed", Failed));
        if (Cancelled) parts.Add(Loc.F("cancelled ({0:N0} not processed)", NotProcessed));
        return string.Join(Loc.IsArabic ? "، " : ", ", parts) + ".";
    }
}
