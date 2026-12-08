using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Core.Storage;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public sealed record LocationItem(string? Path, string Label)
{
    public override string ToString() => Label;
}

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed class ChildRow
{
    public required string Name { get; init; }
    public FolderNode? Node { get; init; }
    public long Allocated { get; init; }
    public long Files { get; init; }
    public long ParentAllocated { get; init; }
    public string Note { get; init; } = "";
    public string AllocatedText => Format.Bytes(Allocated);
    public string ShareText => ParentAllocated > 0 ? $"{Allocated * 100.0 / ParentAllocated:0.#}%" : "—";
    public string FilesText => Files.ToString("N0");
    public override string ToString() => $"{Name}, {AllocatedText}";
}

public sealed class FileRow(LargeFile f)
{
    public LargeFile File { get; } = f;
    public string Name => System.IO.Path.GetFileName(File.Path);
    public string Folder => System.IO.Path.GetDirectoryName(File.Path) ?? "";
    public long Allocated => File.Allocated;
    public long Logical => File.Logical;
    public DateTime Changed => File.LastWriteUtc;
    public string AllocatedText => Format.Bytes(File.Allocated);
    public string LogicalText => Format.Bytes(File.Logical);
    public string ChangedText => File.LastWriteUtc.ToLocalTime().ToString("d");
    public string KindText => Loc.T(FileKinds.Name(File.Kind));
    public string Note => Loc.T(File.Note);
    public override string ToString() => $"{Name}, {AllocatedText}";
}

public sealed class FolderRow(FolderNode n, string cleanup)
{
    public FolderNode Node { get; } = n;
    public string Path => Node.FullPath;
    public long Allocated => Node.Allocated;
    public long Logical => Node.Logical;
    public long Files => Node.FileCount;
    public string AllocatedText => Format.Bytes(Node.Allocated);
    public string LogicalText => Format.Bytes(Node.Logical);
    public string FilesText => Node.FileCount.ToString("N0");
    public string CleanupText { get; } = cleanup;
    public override string ToString() => $"{Path}, {AllocatedText}";
}

public sealed class GrowthRow(int rank, FolderGrowth g, string cleanup, string root)
{
    public int Rank { get; } = rank;
    public FolderGrowth Growth { get; } = g;
    public string FullPath => Growth.Path;
    /// <summary>Shown relative to the scanned location; the full path is in <see cref="FullPath"/>.</summary>
    public string Path => string.Equals(Growth.Path, root, StringComparison.OrdinalIgnoreCase) || root.Length == 0
        ? Growth.Path
        : PathSafety.IsWithin(Growth.Path, root) ? System.IO.Path.GetRelativePath(root, Growth.Path) : Growth.Path;
    public long Delta => Growth.Delta;
    public string BeforeText => Growth.BeforeKnown ? Format.Bytes(Growth.Before) : Loc.T("under 1 MB or new");
    public string AfterText => Growth.AfterKnown ? Format.Bytes(Growth.After) : Loc.T("under 1 MB or removed");
    public string ChangeText => (Growth.Delta >= 0 ? "+" : "−") + Format.Bytes(Math.Abs(Growth.Delta));
    public string OwnText => Growth.Unexplained == Growth.Delta ? Loc.T("all of it") : Format.Bytes(Growth.Unexplained);
    public string CleanupText { get; } = cleanup;
    public override string ToString() => $"{Rank}. {Path}, {ChangeText}";
}

public partial class StorageView : UserControl
{
    private readonly IReadOnlyList<CleanupCategory> _categories = CleanupCatalog.Build();
    private StorageScanResult? _result;
    private FolderNode? _current;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _loadingLocations;
    private List<StorageSnapshot> _snapshots = new();
    private CleanupLink? _shownLink;

    public StorageView()
    {
        InitializeComponent();
        UiText.Translate(this);
        GridLook.Apply(ChildrenGrid, FilesGrid, FoldersGrid, GrowGrid, ShrinkGrid);
        Map.ItemActivated += (_, item) =>
        {
            if (item.Tag is FolderNode n) { ShowFolder(n); }
        };
        KindFilter.ItemsSource = new[] { new Choice<FileKind?>(null, Loc.T("All kinds of files")) }
            .Concat(Enum.GetValues<FileKind>().Select(k => new Choice<FileKind?>(k, Loc.T(FileKinds.Name(k))))).ToList();
        var sizes = new[] { (0L, "Any size"), (10L << 20, "10 MB or more"), (100L << 20, "100 MB or more"), (1L << 30, "1 GB or more") };
        FileSizeFilter.ItemsSource = sizes.Select(s => new Choice<long>(s.Item1, Loc.T(s.Item2))).ToList();
        FolderSizeFilter.ItemsSource = sizes.Select(s => new Choice<long>(s.Item1, Loc.T(s.Item2))).ToList();
        AgeFilter.ItemsSource = new[] { (0, "Changed any time"), (30, "Not changed for 30 days"), (180, "Not changed for 6 months"), (365, "Not changed for a year") }
            .Select(a => new Choice<int>(a.Item1, Loc.T(a.Item2))).ToList();
        KindFilter.SelectedIndex = FileSizeFilter.SelectedIndex = AgeFilter.SelectedIndex = 0;
        FolderSizeFilter.SelectedIndex = 1;
        LoadLocations();
        LoadSnapshots();
    }

    public bool IsBusy => _busy;
    public bool IsReady => !_busy;

    public void Opened()
    {
        if (!_busy) LoadSnapshots();
    }

    /// <summary>Starts a scan of a location (used by command-line checks).</summary>
    public void StartScan(string path)
    {
        if (_busy) return;
        var item = (LocationBox.ItemsSource as List<LocationItem>)?.FirstOrDefault(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase));
        if (item == null && Directory.Exists(path))
        {
            var list = (List<LocationItem>)LocationBox.ItemsSource;
            item = new LocationItem(path, path);
            list.Insert(list.Count - 1, item);
            LocationBox.Items.Refresh();
        }
        if (item == null) return;
        _loadingLocations = true;
        LocationBox.SelectedItem = item;
        _loadingLocations = false;
        _ = ScanAsync(path);
    }

    // ---------------- Locations ----------------

    private void LoadLocations()
    {
        var list = new List<LocationItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? Loc.T(d.DriveType == DriveType.Fixed ? "Local disk" : "Removable drive") : d.VolumeLabel;
                list.Add(new LocationItem(d.RootDirectory.FullName,
                    Loc.F("{0} {1} — {2} free of {3}", d.Name.TrimEnd('\\'), label, Format.Bytes(d.TotalFreeSpace), Format.Bytes(d.TotalSize))));
            }
            catch { }
        }
        list.Add(new LocationItem(null, Loc.T("Choose a folder…")));
        _loadingLocations = true;
        LocationBox.ItemsSource = list;
        var system = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        LocationBox.SelectedItem = list.FirstOrDefault(l => string.Equals(l.Path, system, StringComparison.OrdinalIgnoreCase)) ?? list[0];
        _loadingLocations = false;
    }

    private LocationItem? _lastLocation;

    private void LocationBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingLocations || LocationBox.SelectedItem is not LocationItem item) return;
        if (item.Path != null) { _lastLocation = item; return; }
        var dialog = new OpenFolderDialog { Title = Loc.T("Choose a folder to scan") };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && PathSafety.TryCanonicalize(dialog.FolderName, out var folder, out _))
        {
            var list = (List<LocationItem>)LocationBox.ItemsSource;
            var existing = list.FirstOrDefault(l => string.Equals(l.Path, folder, StringComparison.OrdinalIgnoreCase));
            if (existing == null) { existing = new LocationItem(folder, folder); list.Insert(list.Count - 1, existing); LocationBox.Items.Refresh(); }
            _loadingLocations = true;
            LocationBox.SelectedItem = existing;
            _loadingLocations = false;
            _lastLocation = existing;
        }
        else
        {
            _loadingLocations = true;
            LocationBox.SelectedItem = _lastLocation ?? ((List<LocationItem>)LocationBox.ItemsSource)[0];
            _loadingLocations = false;
        }
    }

    // ---------------- Scan ----------------

    private void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (LocationBox.SelectedItem is LocationItem { Path: { } path }) _ = ScanAsync(path);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelButton.IsEnabled = false;
        MainWindow.Shell?.SetStatus(Loc.T("Cancelling… the results so far stay on screen."));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ScanButton.IsEnabled = LocationBox.IsEnabled = CompareButton.IsEnabled = DeleteSnapshotButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ScanAsync(string path)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true);
        _result = null;
        _current = null;
        SummaryPanel.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Collapsed;
        MapEmpty.Visibility = Visibility.Collapsed;
        Map.SetItems(Array.Empty<TreemapItem>());
        ChildrenGrid.ItemsSource = null;
        CurrentPath.Text = path;
        UpButton.IsEnabled = false;
        ProgressText.Text = Loc.F("Scanning {0}…", path);
        MainWindow.Shell?.SetStatus(Loc.F("Scanning {0}… preliminary results appear as folders finish.", path));
        int lastShown = -1;
        var progress = new Progress<StorageProgress>(p =>
        {
            if (!_busy) return;
            ProgressText.Text = Loc.F("Preliminary: {0:N0} files in {1:N0} folders, {2} so far · {3}", p.Files, p.Folders, Format.Bytes(p.Allocated), p.Current);
            if (p.FinishedTopFolders.Count != lastShown)
            {
                lastShown = p.FinishedTopFolders.Count;
                ShowPreliminary(p.FinishedTopFolders);
            }
        });
        StorageScanResult? result = null;
        string? error = null;
        try
        {
            result = await Task.Run(() =>
            {
                // Holding the scan lock makes a scheduled snapshot skip instead of running at the same time.
                var gate = Core.Automation.ScheduledSnapshotRunner.TryLock();
                try { return StorageScanner.Scan(path, progress, ct); }
                finally { gate?.ReleaseMutex(); gate?.Dispose(); }
            }, CancellationToken.None);
        }
        catch (Exception ex) { error = ex.Message; }
        SetBusy(false);
        if (result == null)
        {
            MapEmpty.Visibility = Visibility.Visible;
            MainWindow.Shell?.SetStatus(Loc.F("The scan could not run: {0}", error));
            return;
        }
        _result = result;
        ShowSummary(result);
        ShowFolder(result.Root);
        ApplyFilters();
        string saved = "";
        if (SaveSnapshotCheck.IsChecked == true && result.Root.Complete)
        {
            try
            {
                SnapshotStore.Save(StorageSnapshot.From(result));
                saved = " " + Loc.T("Snapshot saved.");
                LoadSnapshots();
            }
            catch (Exception ex) { saved = " " + Loc.F("The snapshot could not be saved: {0}", ex.Message); }
        }
        else if (SaveSnapshotCheck.IsChecked == true) saved = " " + Loc.T("No snapshot was saved because the scan is partial.");
        MainWindow.Shell?.SetStatus((result.Coverage.Cancelled
            ? Loc.F("Scan cancelled. Partial results: {0} in {1:N0} files.", Format.Bytes(result.Root.Allocated), result.Root.FileCount)
            : Loc.F("Scan complete: {0} on disk in {1:N0} files, {2}.", Format.Bytes(result.Root.Allocated), result.Root.FileCount, FormatDuration(result.Coverage.Duration))) + saved);
    }

    private static string FormatDuration(TimeSpan t) => t.TotalMinutes >= 1 ? Loc.F("{0:0} min {1:0} s", Math.Floor(t.TotalMinutes), t.Seconds) : Loc.F("{0:0.0} s", t.TotalSeconds);

    /// <summary>While scanning: show the top folders that are already finished.</summary>
    private void ShowPreliminary(IReadOnlyList<FolderNode> finished)
    {
        long total = finished.Sum(f => f.Allocated);
        var rows = finished.OrderByDescending(f => f.Allocated)
            .Select(f => new ChildRow { Name = f.Name, Node = f, Allocated = f.Allocated, Files = f.FileCount, ParentAllocated = total, Note = Loc.T("Preliminary") }).ToList();
        ChildrenGrid.ItemsSource = rows;
        Map.SetItems(rows.Select(r => new TreemapItem(r.Name, r.Allocated, null)).ToList());
    }

    private void ShowSummary(StorageScanResult r)
    {
        SummaryPanel.Visibility = Visibility.Visible;
        SumAllocated.Text = Format.Bytes(r.Root.Allocated);
        SumLogical.Text = Format.Bytes(r.Root.Logical);
        SumCounts.Text = Loc.F("{0:N0} · {1:N0}", r.Root.FileCount, r.Root.FolderCount);
        SumVolume.Text = r.Volume == null ? "—" : Loc.F("{0} free of {1}", Format.Bytes(r.Volume.Free), Format.Bytes(r.Volume.Total));
        var c = r.Coverage;
        var parts = new List<string>();
        parts.Add(c.Cancelled ? Loc.T("Partial scan (cancelled).") : Loc.T("Complete scan."));
        parts.Add(Loc.F("Space on disk is measured for compressed, sparse and cloud files and rounded up to the {0} cluster size for others.", Format.Bytes(c.ClusterSize)));
        if (c.InaccessibleFolders > 0) parts.Add(Loc.F("{0:N0} folders could not be read (not counted).", c.InaccessibleFolders));
        if (c.LinksSkipped > 0) parts.Add(Loc.F("{0:N0} junctions or links were not followed.", c.LinksSkipped));
        if (c.HardLinkExtraNames > 0) parts.Add(Loc.F("{0:N0} hard-linked files share data already counted ({1} counted once).", c.HardLinkExtraNames, Format.Bytes(c.HardLinkBytesCountedOnce)));
        if (c.CloudPlaceholderFiles > 0) parts.Add(Loc.F("{0:N0} cloud files: {1} online, {2} on this PC (never downloaded to measure).", c.CloudPlaceholderFiles, Format.Bytes(c.CloudPlaceholderLogical), Format.Bytes(c.CloudPlaceholderAllocated)));
        if (c.SparseOrCompressedSavings > 0) parts.Add(Loc.F("Sparse and compressed files save {0}.", Format.Bytes(c.SparseOrCompressedSavings)));
        if (r.IsWholeDrive && r.Volume != null)
        {
            long used = r.Volume.Total - r.Volume.Free;
            long gap = used - r.Root.Allocated;
            if (gap > 0) parts.Add(Loc.F("The drive reports {0} used; {1} of that is outside what could be measured (unreadable folders, restore points, file system data).", Format.Bytes(used), Format.Bytes(gap)));
        }
        SumCoverage.Text = string.Join("  ", parts);
    }

    // ---------------- Map ----------------

    private void ShowFolder(FolderNode node)
    {
        _current = node;
        CurrentPath.Text = node.FullPath;
        UpButton.IsEnabled = node.Parent != null;
        MapEmpty.Visibility = Visibility.Collapsed;
        var rows = node.Children.OrderByDescending(c => c.Allocated)
            .Select(c => new ChildRow
            {
                Name = c.Name, Node = c, Allocated = c.Allocated, Files = c.FileCount, ParentAllocated = node.Allocated,
                Note = NoteFor(c),
            }).ToList();
        if (node.OwnFileCount > 0)
            rows.Add(new ChildRow
            {
                Name = Loc.T("(files in this folder)"), Allocated = node.OwnAllocated, Files = node.OwnFileCount, ParentAllocated = node.Allocated,
            });
        rows = rows.OrderByDescending(r => r.Allocated).ToList();
        ChildrenGrid.ItemsSource = rows;
        Map.SetItems(rows.Select(r => new TreemapItem(r.Name, r.Allocated, r.Node, r.Node == null)).ToList());
        ShowDetail(node);
        if (node.Children.Count == 0 && node.OwnFileCount == 0)
        {
            MapEmpty.Text = Loc.T(node.Inaccessible ? "This folder could not be read." : "This folder is empty.");
            MapEmpty.Visibility = Visibility.Visible;
        }
    }

    private string NoteFor(FolderNode n)
    {
        var parts = new List<string>();
        if (n.Inaccessible) parts.Add(Loc.T("Not readable"));
        if (!n.Complete) parts.Add(Loc.T("Partial"));
        var link = StorageCleanupLinks.For(n.FullPath, _categories).FirstOrDefault();
        if (link != null) parts.Add(Loc.T(link.FolderIsInsideCategory ? "Disk Cleanup: " : "Contains Disk Cleanup: ") + Loc.T(link.CategoryName));
        return string.Join(" · ", parts);
    }

    private void ShowDetail(FolderNode node)
    {
        DetailPanel.Visibility = Visibility.Visible;
        DetailTitle.Text = node.FullPath;
        DetailText.Text = Loc.F("{0} on disk · {1} in files · {2:N0} files · {3:N0} folders", Format.Bytes(node.Allocated), Format.Bytes(node.Logical), node.FileCount, node.FolderCount)
                          + (node.Inaccessible ? " · " + Loc.T("Not readable") : "") + (node.Complete ? "" : " · " + Loc.T("Partial"));
        // At the top of a drive every category is "contained"; only name categories for folders below it.
        _shownLink = StorageCleanupLinks.For(node.FullPath, _categories)
            .FirstOrDefault(l => l.FolderIsInsideCategory || node.Parent != null);
        if (_shownLink != null)
        {
            DetailCleanup.Text = Loc.F(_shownLink.FolderIsInsideCategory
                ? "Recognized: this is cleaned by the Disk Cleanup category \"{0}\". Review it there before anything is removed."
                : "Contains the Disk Cleanup category \"{0}\" ({1}).", Loc.T(_shownLink.CategoryName), _shownLink.Root);
            CleanupLinkButton.Content = Loc.T("Review in Disk Cleanup…");
            CleanupLinkButton.Visibility = Visibility.Visible;
        }
        else
        {
            DetailCleanup.Text = "";
            CleanupLinkButton.Visibility = Visibility.Collapsed;
        }
    }

    private void UpButton_Click(object sender, RoutedEventArgs e) => GoUp();

    private void GoUp()
    {
        if (_current?.Parent is { } p) ShowFolder(p);
    }

    private void ChildrenGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChildrenGrid.SelectedItem is ChildRow { Node: { } n }) { Map.Highlight(n); ShowDetail(n); }
        else Map.Highlight(null);
    }

    private void ChildrenGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ChildrenGrid.SelectedItem is ChildRow { Node: { } n } && !_busy) ShowFolder(n);
    }

    private void ChildrenGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_busy) return;
        if (e.Key == Key.Enter && ChildrenGrid.SelectedItem is ChildRow { Node: { } n }) { ShowFolder(n); e.Handled = true; }
        else if (e.Key == Key.Back) { GoUp(); e.Handled = true; }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var path = DetailTitle.Text;
        if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
    }

    private void CleanupLinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (_shownLink != null) MainWindow.Shell?.ReviewCleanupCategory(_shownLink.CategoryId);
    }

    // ---------------- Largest files and folders ----------------

    private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilters();

    private void ApplyFilters()
    {
        if (FileNameHint == null) return;
        FileNameHint.Visibility = FileNameFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FolderNameHint.Visibility = FolderNameFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_result == null) { FilesGrid.ItemsSource = null; FoldersGrid.ItemsSource = null; return; }

        var kind = (KindFilter.SelectedItem as Choice<FileKind?>)?.Value;
        long minFile = (FileSizeFilter.SelectedItem as Choice<long>)?.Value ?? 0;
        int days = (AgeFilter.SelectedItem as Choice<int>)?.Value ?? 0;
        var cutoff = DateTime.UtcNow.AddDays(-days);
        var name = FileNameFilter.Text.Trim();
        var files = _result.LargestFiles
            .Where(f => kind == null || f.Kind == kind)
            .Where(f => Math.Max(f.Allocated, f.Logical) >= minFile)
            .Where(f => days == 0 || f.LastWriteUtc < cutoff)
            .Where(f => name.Length == 0 || Path.GetFileName(f.Path).Contains(name, StringComparison.OrdinalIgnoreCase))
            .Take(500).Select(f => new FileRow(f)).ToList();
        FilesGrid.ItemsSource = files;
        FilesCount.Text = Loc.F("{0:N0} files shown", files.Count);

        long minFolder = (FolderSizeFilter.SelectedItem as Choice<long>)?.Value ?? 0;
        var path = FolderNameFilter.Text.Trim();
        bool deepest = DeepestOnly.IsChecked == true;
        var folders = _result.Root.SelfAndDescendants()
            .Where(n => n.Parent != null && n.Allocated >= minFolder)
            .Where(n => path.Length == 0 || n.FullPath.Contains(path, StringComparison.OrdinalIgnoreCase))
            .Where(n => !deepest || n.Children.All(c => c.Allocated < SnapshotComparison.DominantShare * n.Allocated))
            .OrderByDescending(n => n.Allocated).Take(500)
            .Select(n => new FolderRow(n, CleanupText(n.FullPath))).ToList();
        FoldersGrid.ItemsSource = folders;
        FoldersCount.Text = Loc.F("{0:N0} folders shown", folders.Count);
    }

    private string CleanupText(string path)
    {
        var link = StorageCleanupLinks.For(path, _categories).FirstOrDefault();
        return link == null ? "" : (link.FolderIsInsideCategory ? "" : Loc.T("Contains: ")) + Loc.T(link.CategoryName);
    }

    private void ShowInMapButton_Click(object sender, RoutedEventArgs e)
    {
        if (FoldersGrid.SelectedItem is not FolderRow row) return;
        Tabs.SelectedIndex = 0;
        ShowFolder(row.Node.Parent ?? row.Node);
        var match = (ChildrenGrid.ItemsSource as List<ChildRow>)?.FirstOrDefault(r => r.Node == row.Node);
        if (match != null) { ChildrenGrid.SelectedItem = match; ChildrenGrid.ScrollIntoView(match); }
    }

    // ---------------- Growth ----------------

    private void LoadSnapshots()
    {
        try { _snapshots = SnapshotStore.List(); } catch { _snapshots = new(); }
        var beforeId = (BeforeBox.SelectedItem as StorageSnapshot)?.Id;
        var afterId = (AfterBox.SelectedItem as StorageSnapshot)?.Id;
        BeforeBox.ItemsSource = _snapshots;
        AfterBox.ItemsSource = _snapshots;
        var newest = _snapshots.FirstOrDefault();
        AfterBox.SelectedItem = _snapshots.FirstOrDefault(s => s.Id == afterId) ?? newest;
        BeforeBox.SelectedItem = _snapshots.FirstOrDefault(s => s.Id == beforeId)
                                 ?? _snapshots.Skip(1).FirstOrDefault(s => newest != null && string.Equals(s.RootPath, newest.RootPath, StringComparison.OrdinalIgnoreCase))
                                 ?? _snapshots.Skip(1).FirstOrDefault();
        SnapshotsHint.Text = _snapshots.Count < 2
            ? Loc.F("{0:N0} snapshots saved. Scan the same drive again later (for example in a week) to see what grew. Snapshots keep folder sizes only, on this PC.", _snapshots.Count)
            : Loc.F("{0:N0} snapshots saved on this PC (folder sizes only).", _snapshots.Count);
        CompareButton.IsEnabled = DeleteSnapshotButton.IsEnabled = !_busy && _snapshots.Count > 0;
    }

    private GrowthExplanation? _shownComparison;

    /// <summary>Opens the Growth tab on two given snapshots (from a Dashboard alert).</summary>
    public void CompareIds(string olderId, string newerId)
    {
        LoadSnapshots();
        Tabs.SelectedIndex = 3;
        var a = _snapshots.FirstOrDefault(s => s.Id == olderId);
        var b = _snapshots.FirstOrDefault(s => s.Id == newerId);
        if (a == null || b == null)
        {
            MainWindow.Shell?.SetStatus(Loc.T("Those snapshots are no longer kept (older ones are removed after each scheduled run)."));
            return;
        }
        BeforeBox.SelectedItem = a;
        AfterBox.SelectedItem = b;
        ShowComparison(SnapshotComparison.Compare(a, b));
    }

    private void SaveReportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_shownComparison == null) return;
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Save the before-and-after report"), Filter = Loc.T("Web page") + " (*.html)|*.html",
            FileName = $"storage-report-{_shownComparison.Newer.CreatedUtc.ToLocalTime():yyyy-MM-dd}.html",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Core.Automation.BeforeAfterReport.Html(_shownComparison), new System.Text.UTF8Encoding(true));
            MainWindow.Shell?.SetStatus(Loc.F("Report saved: {0}", dialog.FileName));
        }
        catch (Exception ex) { MainWindow.Shell?.SetStatus(Loc.F("The report could not be saved: {0}", ex.Message)); }
    }

    /// <summary>Opens the Growth tab and compares the two newest snapshots of the same location (command-line checks).</summary>
    public void CompareLatest()
    {
        LoadSnapshots();
        Tabs.SelectedIndex = 3;
        var newest = _snapshots.FirstOrDefault();
        var older = _snapshots.Skip(1).FirstOrDefault(s => newest != null && string.Equals(s.RootPath, newest.RootPath, StringComparison.OrdinalIgnoreCase));
        if (newest == null || older == null) return;
        BeforeBox.SelectedItem = older;
        AfterBox.SelectedItem = newest;
        ShowComparison(SnapshotComparison.Compare(older, newest));
    }

    private void CompareButton_Click(object sender, RoutedEventArgs e)
    {
        if (BeforeBox.SelectedItem is not StorageSnapshot a || AfterBox.SelectedItem is not StorageSnapshot b) return;
        if (a.Id == b.Id)
        {
            MainWindow.Shell?.SetStatus(Loc.T("Choose two different snapshots to compare."));
            return;
        }
        ShowComparison(SnapshotComparison.Compare(a, b));
    }

    public void ShowComparison(GrowthExplanation x)
    {
        _shownComparison = x;
        SaveReportButton.IsEnabled = true;
        GrowthPanel.Visibility = Visibility.Visible;
        GrowthTitle.Text = Loc.F("{0} → {1}", x.Older.CreatedUtc.ToLocalTime().ToString("g"), x.Newer.CreatedUtc.ToLocalTime().ToString("g"));
        static string Signed(long v) => (v >= 0 ? "+" : "−") + Format.Bytes(Math.Abs(v));
        GrowthVolume.Text = x.SameVolume
            ? Loc.F("Used space on {0} changed by {1} (free space {2} → {3}).", x.Newer.RootPath.Length <= 3 ? x.Newer.RootPath : Path.GetPathRoot(x.Newer.RootPath), Signed(x.VolumeUsedChange), Format.Bytes(x.Older.VolumeFree), Format.Bytes(x.Newer.VolumeFree))
            : Loc.T("The snapshots are from different drives, so free space isn't compared.");
        GrowthScanned.Text = Loc.F("Folders in {0} changed by {1}.", x.Newer.RootPath, Signed(x.ScannedChange));
        if (x.SameVolume)
        {
            GrowthUnaccounted.Text = x.VolumeUsedChange == 0
                ? Loc.T("Used space did not change.")
                : Loc.F("Explained by the scanned folders: {0}. Not accounted for: {1}.", Signed(x.ScannedChange), Signed(x.Unaccounted));
            GrowthUnaccounted.Visibility = Visibility.Visible;
        }
        else GrowthUnaccounted.Visibility = Visibility.Collapsed;
        GrowthReasons.Text = Loc.T("Why some change may not be accounted for:") + "\n" + string.Join("\n", x.UnaccountedReasons.Select(r => "•  " + Loc.T(r)));
        GrowGrid.ItemsSource = x.TopGrowing.Select((g, i) => new GrowthRow(i + 1, g, CleanupText(g.Path), x.Newer.RootPath)).ToList();
        ShrinkGrid.ItemsSource = x.TopShrinking.Take(5).Select((g, i) => new GrowthRow(i + 1, g, "", x.Newer.RootPath)).ToList();
        MainWindow.Shell?.SetStatus(x.TopGrowing.Count > 0
            ? Loc.F("Largest growth: {0} ({1}).", x.TopGrowing[0].Path, Signed(x.TopGrowing[0].Delta))
            : Loc.T("No folder grew between these snapshots."));
    }

    private void GrowGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GrowGrid.SelectedItem is not GrowthRow row || _result == null) return;
        var node = _result.Root.SelfAndDescendants().FirstOrDefault(n => string.Equals(n.FullPath, row.FullPath, StringComparison.OrdinalIgnoreCase));
        if (node == null) { MainWindow.Shell?.SetStatus(Loc.T("That folder is not in the current scan. Scan the same location to open it in the map.")); return; }
        Tabs.SelectedIndex = 0;
        ShowFolder(node);
    }

    private void DeleteSnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        if (BeforeBox.SelectedItem is not StorageSnapshot s) return;
        if (!Dialog.Confirm(this, Loc.F("Delete the snapshot from {0}?", s.Label) + "\n\n" + Loc.T("Only the saved folder sizes are deleted. Your files are not touched."), Loc.T("Delete snapshot"))) return;
        SnapshotStore.Delete(s.Id);
        GrowthPanel.Visibility = Visibility.Collapsed;
        LoadSnapshots();
        MainWindow.Shell?.SetStatus(Loc.T("Snapshot deleted."));
    }
}
