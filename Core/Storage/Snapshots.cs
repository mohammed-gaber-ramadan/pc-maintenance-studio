using System.IO.Compression;
using System.Text.Json;

namespace PcMaintenanceStudio.Core.Storage;

/// <summary>One folder's size in a snapshot.</summary>
public sealed record SnapshotFolder(string Path, long Allocated, long Logical, long Files);

/// <summary>
/// A metadata-only record of a storage scan: folder paths and sizes, volume totals and coverage. No file
/// names below the folder level, no file contents. Stored only on this PC.
/// </summary>
public sealed class StorageSnapshot
{
    public string Id { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public string RootPath { get; set; } = "";
    public bool WholeDrive { get; set; }
    public bool Complete { get; set; }
    /// <summary>How the snapshot was taken: "manual" or "scheduled".</summary>
    public string Origin { get; set; } = "manual";
    public uint VolumeSerial { get; set; }
    public long VolumeTotal { get; set; }
    public long VolumeFree { get; set; }
    public long ScannedAllocated { get; set; }
    public long ScannedLogical { get; set; }
    public long Files { get; set; }
    public long Folders { get; set; }
    public int InaccessibleFolders { get; set; }
    public int LinksSkipped { get; set; }
    public long CloudPlaceholderLogical { get; set; }
    public long HardLinkBytesCountedOnce { get; set; }
    /// <summary>Folders kept: every folder at least <see cref="SnapshotStore.KeepFolderMinimum"/> in size, plus the top two levels.</summary>
    public List<SnapshotFolder> FolderSizes { get; set; } = new();
    public long KeptFolderMinimum { get; set; }

    public long VolumeUsed => VolumeTotal - VolumeFree;

    public string Label => $"{CreatedUtc.ToLocalTime():g} · {ShortRoot}" + (Complete ? "" : " (partial)");

    /// <summary>The drive (C:\) or the last two parts of a folder (…\Parent\Folder).</summary>
    public string ShortRoot
    {
        get
        {
            var parts = RootPath.TrimEnd('\\').Split('\\');
            return parts.Length <= 3 ? RootPath : "…\\" + string.Join("\\", parts[^2..]);
        }
    }
    public override string ToString() => Label;

    public static StorageSnapshot From(StorageScanResult scan, string origin = "manual", long keepMinimum = SnapshotStore.KeepFolderMinimum)
    {
        var s = new StorageSnapshot
        {
            Id = $"{scan.FinishedUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
            CreatedUtc = scan.FinishedUtc, RootPath = scan.RootPath, WholeDrive = scan.IsWholeDrive, Complete = scan.Root.Complete,
            Origin = origin, VolumeSerial = scan.Volume?.Serial ?? 0, VolumeTotal = scan.Volume?.Total ?? 0, VolumeFree = scan.Volume?.Free ?? 0,
            ScannedAllocated = scan.Root.Allocated, ScannedLogical = scan.Root.Logical, Files = scan.Root.FileCount, Folders = scan.Root.FolderCount,
            InaccessibleFolders = scan.Coverage.InaccessibleFolders, LinksSkipped = scan.Coverage.LinksSkipped,
            CloudPlaceholderLogical = scan.Coverage.CloudPlaceholderLogical, HardLinkBytesCountedOnce = scan.Coverage.HardLinkBytesCountedOnce,
            KeptFolderMinimum = keepMinimum,
        };
        foreach (var n in scan.Root.SelfAndDescendants())
            if (n.Depth <= 2 || n.Allocated >= keepMinimum)
                s.FolderSizes.Add(new SnapshotFolder(n.FullPath, n.Allocated, n.Logical, n.FileCount));
        s.FolderSizes.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        return s;
    }
}

public static class SnapshotStore
{
    public const long KeepFolderMinimum = 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static string Folder => Path.Combine(AppPaths.DataRoot, "Snapshots");

    public static string Save(StorageSnapshot snapshot)
    {
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, snapshot.Id + ".json.gz");
        var tmp = file + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            JsonSerializer.Serialize(gz, snapshot, Json);
        File.Move(tmp, file, overwrite: true);
        return file;
    }

    public static StorageSnapshot? Load(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            return JsonSerializer.Deserialize<StorageSnapshot>(gz, Json);
        }
        catch { return null; }
    }

    /// <summary>Summaries of saved snapshots, newest first (folder lists are loaded too; files are small).</summary>
    public static List<StorageSnapshot> List()
    {
        if (!Directory.Exists(Folder)) return new();
        return Directory.EnumerateFiles(Folder, "*.json.gz").Select(Load).Where(s => s != null).Select(s => s!)
            .OrderByDescending(s => s.CreatedUtc).ToList();
    }

    public static bool Delete(string id)
    {
        var file = Path.Combine(Folder, id + ".json.gz");
        if (!File.Exists(file) || Path.GetDirectoryName(Path.GetFullPath(file)) != Path.GetFullPath(Folder)) return false;
        File.Delete(file);
        return true;
    }

    /// <summary>Keeps the newest <paramref name="keep"/> snapshots of each scanned location; deletes older ones. Returns how many were removed.</summary>
    public static int ApplyRetention(int keep)
    {
        if (keep < 1) keep = 1;
        int removed = 0;
        foreach (var group in List().GroupBy(s => s.RootPath, StringComparer.OrdinalIgnoreCase))
            foreach (var old in group.OrderByDescending(s => s.CreatedUtc).Skip(keep))
                if (Delete(old.Id)) removed++;
        return removed;
    }
}
