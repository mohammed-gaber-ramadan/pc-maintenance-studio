namespace PcMaintenanceStudio.Core.Storage;

/// <summary>What kind of file it is, for the largest-files filter.</summary>
public enum FileKind { Video, Pictures, Music, Archives, Programs, Documents, DiskImages, Other }

/// <summary>One folder in a storage scan. Files are aggregated into their folder; only the largest files are kept individually.</summary>
public sealed class FolderNode
{
    public FolderNode(string name, string fullPath, FolderNode? parent)
    {
        Name = name;
        FullPath = fullPath;
        Parent = parent;
        Depth = parent == null ? 0 : parent.Depth + 1;
    }

    public string Name { get; }
    public string FullPath { get; }
    public FolderNode? Parent { get; }
    public int Depth { get; }
    public List<FolderNode> Children { get; } = new();

    /// <summary>Totals including every subfolder (filled in when the folder is finished).</summary>
    public long Logical { get; internal set; }
    public long Allocated { get; internal set; }
    public long FileCount { get; internal set; }
    public long FolderCount { get; internal set; }

    /// <summary>Files directly in this folder.</summary>
    public long OwnLogical { get; internal set; }
    public long OwnAllocated { get; internal set; }
    public long OwnFileCount { get; internal set; }

    public bool Inaccessible { get; internal set; }
    /// <summary>True once this folder and everything below it has been measured.</summary>
    public bool Complete { get; internal set; }

    public IEnumerable<FolderNode> SelfAndDescendants()
    {
        var stack = new Stack<FolderNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            foreach (var c in n.Children) stack.Push(c);
        }
    }

    public override string ToString() => FullPath;
}

public sealed record LargeFile(string Path, long Logical, long Allocated, DateTime LastWriteUtc, FileKind Kind, string Note);

/// <summary>Coverage and size semantics of one scan: what was measured, estimated, or left out, and why.</summary>
public sealed class ScanCoverage
{
    public long Files;
    public long Folders;
    public int InaccessibleFolders;
    public List<string> InaccessibleSamples = new();
    public int LinksSkipped;
    public List<string> LinkSamples = new();
    /// <summary>Extra names of a file already counted (hard links): logical size counted per name, disk space once.</summary>
    public long HardLinkExtraNames;
    public long HardLinkBytesCountedOnce;
    /// <summary>Cloud placeholder files (OneDrive and similar): their full size is online-only and isn't downloaded to measure it.</summary>
    public long CloudPlaceholderFiles;
    public long CloudPlaceholderLogical;
    public long CloudPlaceholderAllocated;
    public long SparseFiles;
    public long CompressedFiles;
    /// <summary>Bytes saved on disk by sparse and compressed files (logical minus allocated).</summary>
    public long SparseOrCompressedSavings;
    public int ClusterSize;
    public bool Cancelled;
    public TimeSpan Duration;
}

public sealed class StorageScanResult
{
    public required string RootPath { get; init; }
    public required FolderNode Root { get; init; }
    public required ScanCoverage Coverage { get; init; }
    public required IReadOnlyList<LargeFile> LargestFiles { get; init; }
    public required IReadOnlyDictionary<FileKind, (long Files, long Allocated)> ByKind { get; init; }
    public VolumeInfo? Volume { get; init; }
    public DateTime FinishedUtc { get; init; } = DateTime.UtcNow;
    public bool IsWholeDrive => PathSafety.TrimTrailingSeparator(RootPath).Length <= 3;
}

public sealed record VolumeInfo(string Root, long Total, long Free, uint Serial, string Label, string FileSystem);

/// <summary>Live progress for preliminary results.</summary>
public readonly record struct StorageProgress(long Files, long Folders, long Allocated, string Current, IReadOnlyList<FolderNode> FinishedTopFolders);

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> Map = Build();

    private static Dictionary<string, FileKind> Build()
    {
        var m = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind k, params string[] exts) { foreach (var e in exts) m["." + e] = k; }
        Add(FileKind.Video, "mp4", "mkv", "mov", "avi", "wmv", "webm", "m4v", "mpg", "mpeg", "ts", "flv");
        Add(FileKind.Pictures, "jpg", "jpeg", "png", "gif", "bmp", "tif", "tiff", "heic", "webp", "raw", "cr2", "nef", "dng", "psd");
        Add(FileKind.Music, "mp3", "wav", "flac", "aac", "m4a", "ogg", "wma", "opus");
        Add(FileKind.Archives, "zip", "7z", "rar", "tar", "gz", "bz2", "xz", "cab", "zst");
        Add(FileKind.Programs, "exe", "msi", "msix", "appx", "dll", "sys", "msp", "msu");
        Add(FileKind.Documents, "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "odt", "csv", "md");
        Add(FileKind.DiskImages, "iso", "img", "vhd", "vhdx", "vmdk", "vdi", "wim", "esd", "qcow2");
        return m;
    }

    public static FileKind Of(string fileName) => Map.TryGetValue(Path.GetExtension(fileName), out var k) ? k : FileKind.Other;

    public static string Name(FileKind k) => k switch
    {
        FileKind.Video => "Videos",
        FileKind.Pictures => "Pictures",
        FileKind.Music => "Music",
        FileKind.Archives => "Archives",
        FileKind.Programs => "Programs and installers",
        FileKind.Documents => "Documents",
        FileKind.DiskImages => "Disk images",
        _ => "Other files",
    };
}
