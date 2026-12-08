using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;

namespace PcMaintenanceStudio.Core.Storage;

public sealed class StorageScanOptions
{
    /// <summary>Files at least this large are checked for hard links (opened for attributes only) so shared data is counted once.</summary>
    public long HardLinkCheckMinimum { get; init; } = 1024 * 1024;
    /// <summary>How many of the largest files are kept for each kind of file.</summary>
    public int LargestPerKind { get; init; } = 200;
    public int Parallelism { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
}

/// <summary>How a file's space on disk was measured.</summary>
public enum SizeSemantics { Rounded, Measured, CloudPlaceholderNotOpened, CloudPlaceholderMeasured }

/// <summary>
/// Read-only storage scan. It lists folders and file sizes only: it never opens file contents, never follows
/// junctions or symbolic links, never downloads cloud placeholders, and counts hard-linked data once.
/// </summary>
public static class StorageScanner
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false, RecurseSubdirectories = false, AttributesToSkip = 0, ReturnSpecialDirectories = false,
    };

    private readonly record struct Entry(string Name, FileAttributes Attributes, long Length, DateTime LastWriteUtc, bool IsDirectory);

    public static bool IsCloudPlaceholder(FileAttributes a) => (a & (RecallOnOpen | RecallOnDataAccess | FileAttributes.Offline)) != 0;

    /// <summary>Decides how a file's on-disk size is measured, from its attributes alone.</summary>
    public static SizeSemantics Classify(FileAttributes a)
    {
        if ((a & RecallOnOpen) != 0) return SizeSemantics.CloudPlaceholderNotOpened;
        if ((a & (RecallOnDataAccess | FileAttributes.Offline)) != 0) return SizeSemantics.CloudPlaceholderMeasured;
        if ((a & (FileAttributes.SparseFile | FileAttributes.Compressed)) != 0) return SizeSemantics.Measured;
        return SizeSemantics.Rounded;
    }

    public static long RoundToCluster(long length, int cluster) =>
        length <= 0 || cluster <= 0 ? Math.Max(0, length) : (length + cluster - 1) / cluster * cluster;

    public static VolumeInfo? ReadVolume(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return null;
            var d = new DriveInfo(root);
            if (!d.IsReady) return null;
            NativeMethods.GetVolumeInformationW(root, null, 0, out var serial, out _, out _, null, 0);
            return new VolumeInfo(root, d.TotalSize, d.TotalFreeSpace, serial, d.VolumeLabel, d.DriveFormat);
        }
        catch { return null; }
    }

    public static int ClusterSize(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return 4096;
        return NativeMethods.GetDiskFreeSpaceW(root, out var spc, out var bps, out _, out _) ? (int)(spc * bps) : 4096;
    }

    public static StorageScanResult Scan(string rootPath, IProgress<StorageProgress>? progress, CancellationToken ct, StorageScanOptions? options = null)
    {
        options ??= new StorageScanOptions();
        if (!PathSafety.TryCanonicalize(rootPath, out var root, out var reason)) throw new ArgumentException(reason);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var state = new ScanState(options, ClusterSize(root), progress, ct);
        var sw = Stopwatch.StartNew();
        var rootNode = new FolderNode(root.Length <= 3 ? root : Path.GetFileName(root), root, null);

        // The root's own files and its folders; then each folder in parallel.
        var subfolders = ReadFolder(rootNode, state);
        Parallel.ForEach(subfolders, new ParallelOptions { MaxDegreeOfParallelism = options.Parallelism }, child =>
        {
            if (ct.IsCancellationRequested) return;
            Walk(child, state);
            state.TopFolderFinished(child);
        });
        Total(rootNode, ct.IsCancellationRequested ? false : true);
        state.Coverage.Cancelled = ct.IsCancellationRequested;
        state.Coverage.Duration = sw.Elapsed;
        state.Report(force: true, rootNode.FullPath);

        return new StorageScanResult
        {
            RootPath = root, Root = rootNode, Coverage = state.Coverage, LargestFiles = state.Largest(),
            ByKind = state.KindTotals(), Volume = ReadVolume(root), FinishedUtc = DateTime.UtcNow,
        };
    }

    /// <summary>Measures a folder's own files and creates nodes for its subfolders (links are counted, never entered).</summary>
    private static List<FolderNode> ReadFolder(FolderNode node, ScanState state)
    {
        var subfolders = new List<FolderNode>();
        Interlocked.Increment(ref state.Coverage.Folders);
        IEnumerator<Entry> e;
        try
        {
            e = new FileSystemEnumerable<Entry>(node.FullPath,
                (ref FileSystemEntry x) => new Entry(x.FileName.ToString(), x.Attributes, x.Length, x.LastWriteTimeUtc.UtcDateTime, x.IsDirectory),
                Options).GetEnumerator();
        }
        catch (Exception) { MarkInaccessible(node, state); return subfolders; }
        using (e)
        {
            while (true)
            {
                Entry x;
                try
                {
                    if (!e.MoveNext()) break;
                    x = e.Current;
                }
                catch (Exception) { MarkInaccessible(node, state); break; }

                var full = Path.Combine(node.FullPath, x.Name);
                if ((x.Attributes & FileAttributes.ReparsePoint) != 0 && (x.IsDirectory || !IsCloudPlaceholder(x.Attributes)))
                {
                    // Junctions, symbolic links and mount points: never followed or sized.
                    state.Link(full);
                    continue;
                }
                if (x.IsDirectory) { subfolders.Add(new FolderNode(x.Name, full, node)); continue; }
                long alloc = Measure(full, x, state);
                node.OwnLogical += x.Length;
                node.OwnAllocated += alloc;
                node.OwnFileCount++;
                state.File(full, x.Length, alloc, x.LastWriteUtc);
            }
        }
        node.Children.AddRange(subfolders);
        state.Report(force: false, node.FullPath);
        return subfolders;
    }

    private static void Walk(FolderNode node, ScanState state)
    {
        if (state.Ct.IsCancellationRequested) return;
        foreach (var child in ReadFolder(node, state))
        {
            if (state.Ct.IsCancellationRequested) break;
            Walk(child, state);
        }
        Total(node, !state.Ct.IsCancellationRequested, recurse: false);
    }

    /// <summary>Adds up a folder from its own files and (already totalled) children.</summary>
    private static void Total(FolderNode node, bool complete, bool recurse = true)
    {
        if (recurse) foreach (var c in node.Children) if (!c.Complete) Total(c, false);
        long logical = node.OwnLogical, alloc = node.OwnAllocated, files = node.OwnFileCount, folders = node.Children.Count;
        foreach (var c in node.Children)
        {
            logical += c.Logical; alloc += c.Allocated; files += c.FileCount; folders += c.FolderCount;
        }
        node.Logical = logical; node.Allocated = alloc; node.FileCount = files; node.FolderCount = folders;
        node.Complete = complete && node.Children.All(c => c.Complete);
    }

    private static void MarkInaccessible(FolderNode node, ScanState state)
    {
        node.Inaccessible = true;
        lock (state.Coverage)
        {
            state.Coverage.InaccessibleFolders++;
            if (state.Coverage.InaccessibleSamples.Count < 200) state.Coverage.InaccessibleSamples.Add(node.FullPath);
        }
    }

    private static long Measure(string path, Entry x, ScanState state)
    {
        var c = state.Coverage;
        long alloc;
        switch (Classify(x.Attributes))
        {
            case SizeSemantics.CloudPlaceholderNotOpened:
                alloc = 0;
                Interlocked.Increment(ref c.CloudPlaceholderFiles);
                Interlocked.Add(ref c.CloudPlaceholderLogical, x.Length);
                return 0;
            case SizeSemantics.CloudPlaceholderMeasured:
                alloc = CompressedSize(path) ?? 0;
                Interlocked.Increment(ref c.CloudPlaceholderFiles);
                Interlocked.Add(ref c.CloudPlaceholderLogical, x.Length);
                Interlocked.Add(ref c.CloudPlaceholderAllocated, alloc);
                return alloc;
            case SizeSemantics.Measured:
                alloc = CompressedSize(path) ?? RoundToCluster(x.Length, state.Cluster);
                if ((x.Attributes & FileAttributes.SparseFile) != 0) Interlocked.Increment(ref c.SparseFiles);
                if ((x.Attributes & FileAttributes.Compressed) != 0) Interlocked.Increment(ref c.CompressedFiles);
                if (alloc < x.Length) Interlocked.Add(ref c.SparseOrCompressedSavings, x.Length - alloc);
                break;
            default:
                alloc = RoundToCluster(x.Length, state.Cluster);
                break;
        }
        if (x.Length >= state.Options.HardLinkCheckMinimum && state.IsExtraHardLink(path))
        {
            Interlocked.Increment(ref c.HardLinkExtraNames);
            Interlocked.Add(ref c.HardLinkBytesCountedOnce, alloc);
            return 0;
        }
        return alloc;
    }

    private static long? CompressedSize(string path)
    {
        uint low = NativeMethods.GetCompressedFileSizeW(path, out var high);
        if (low == 0xFFFFFFFF && System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 0) return null;
        return ((long)high << 32) | low;
    }

    private sealed class ScanState
    {
        public ScanState(StorageScanOptions options, int cluster, IProgress<StorageProgress>? progress, CancellationToken ct)
        {
            Options = options; Cluster = cluster; Progress = progress; Ct = ct;
            Coverage.ClusterSize = cluster;
            foreach (FileKind k in Enum.GetValues<FileKind>()) _largest[k] = new PriorityQueue<LargeFile, long>();
        }

        public StorageScanOptions Options { get; }
        public int Cluster { get; }
        public IProgress<StorageProgress>? Progress { get; }
        public CancellationToken Ct { get; }
        public ScanCoverage Coverage { get; } = new();

        private readonly ConcurrentDictionary<(uint, ulong), byte> _linked = new();
        private readonly Dictionary<FileKind, PriorityQueue<LargeFile, long>> _largest = new();
        private readonly long[] _kindFiles = new long[Enum.GetValues<FileKind>().Length];
        private readonly long[] _kindBytes = new long[Enum.GetValues<FileKind>().Length];
        private readonly List<FolderNode> _finishedTop = new();
        private long _allocated;
        private long _lastReport;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public void Link(string path)
        {
            lock (Coverage)
            {
                Coverage.LinksSkipped++;
                if (Coverage.LinkSamples.Count < 100) Coverage.LinkSamples.Add(path);
            }
        }

        /// <summary>True when this name is another hard link to data already counted.</summary>
        public bool IsExtraHardLink(string path)
        {
            var h = NativeMethods.CreateFileW(path, NativeMethods.FILE_READ_ATTRIBUTES, NativeMethods.FILE_SHARE_ALL, IntPtr.Zero,
                NativeMethods.OPEN_EXISTING, NativeMethods.FILE_FLAG_BACKUP_SEMANTICS | NativeMethods.FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            if (h == NativeMethods.INVALID_HANDLE_VALUE) return false;
            try
            {
                if (!NativeMethods.GetFileInformationByHandle(h, out var info) || info.NumberOfLinks <= 1) return false;
                var key = (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
                return !_linked.TryAdd(key, 0);
            }
            finally { NativeMethods.CloseHandle(h); }
        }

        public void File(string path, long logical, long alloc, DateTime lastWrite)
        {
            Interlocked.Increment(ref Coverage.Files);
            Interlocked.Add(ref _allocated, alloc);
            var kind = FileKinds.Of(path);
            Interlocked.Increment(ref _kindFiles[(int)kind]);
            Interlocked.Add(ref _kindBytes[(int)kind], alloc);
            var q = _largest[kind];
            long key = Math.Max(alloc, logical);
            lock (q)
            {
                if (q.Count < Options.LargestPerKind) q.Enqueue(Make(), key);
                else if (q.TryPeek(out _, out var min) && key > min) q.EnqueueDequeue(Make(), key);
            }
            LargeFile Make() => new(path, logical, alloc, lastWrite, kind, alloc < logical ? "Uses less space on disk than its size (cloud, sparse or compressed)." : "");
        }

        public void TopFolderFinished(FolderNode node)
        {
            lock (_finishedTop) _finishedTop.Add(node);
            Report(force: true, node.FullPath);
        }

        public void Report(bool force, string current)
        {
            if (Progress == null) return;
            long now = _clock.ElapsedMilliseconds;
            long last = Interlocked.Read(ref _lastReport);
            if (!force && now - last < 250) return;
            if (!force && Interlocked.CompareExchange(ref _lastReport, now, last) != last) return;
            if (force) Interlocked.Exchange(ref _lastReport, now);
            List<FolderNode> done;
            lock (_finishedTop) done = _finishedTop.ToList();
            Progress.Report(new StorageProgress(Interlocked.Read(ref Coverage.Files), Interlocked.Read(ref Coverage.Folders),
                Interlocked.Read(ref _allocated), current, done));
        }

        public IReadOnlyList<LargeFile> Largest()
        {
            var all = new List<LargeFile>();
            foreach (var q in _largest.Values) all.AddRange(q.UnorderedItems.Select(i => i.Element));
            return all.OrderByDescending(f => Math.Max(f.Allocated, f.Logical)).ToList();
        }

        public IReadOnlyDictionary<FileKind, (long, long)> KindTotals() =>
            Enum.GetValues<FileKind>().ToDictionary(k => k, k => (_kindFiles[(int)k], _kindBytes[(int)k]));
    }
}
