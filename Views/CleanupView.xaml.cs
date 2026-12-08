using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public sealed class CategoryRow : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _state = "Not scanned yet";
    private CategoryScan? _scan;

    public CategoryRow(CleanupCategory category)
    {
        Category = category;
        _isSelected = category.DefaultSelected;
    }

    public CleanupCategory Category { get; }
    public string Name => Loc.T(Category.Name);
    public string Group => Loc.T(Category.Group);
    public string Description => Loc.T(Category.Description);

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnChanged(); } }
    }

    public CategoryScan? Scan
    {
        get => _scan;
        set { _scan = value; OnChanged(); OnChanged(nameof(FoundText)); OnChanged(nameof(SizeText)); OnChanged(nameof(Bytes)); OnChanged(nameof(ItemCount)); OnChanged(nameof(NoteText)); }
    }

    /// <summary>English state text; shown translated.</summary>
    public string State
    {
        get => _state;
        set { _state = value; OnChanged(); OnChanged(nameof(FoundText)); OnChanged(nameof(SizeText)); OnChanged(nameof(NoteText)); }
    }

    public override string ToString() => Name;

    public long Bytes => Scan?.TotalBytes ?? -1;
    public int ItemCount => Scan?.ItemCount ?? -1;
    public string FoundText => Scan == null ? "—" : Scan.ItemCount.ToString("N0");
    public string SizeText => Scan == null ? "—" : Format.Bytes(Scan.TotalBytes);

    public string LocationText => Category.IsRecycleBin
        ? Loc.T("Recycle Bin on all drives")
        : Category.Roots.Count == 1 ? Category.Roots[0] : $"{Category.Roots[0]} (+{Category.Roots.Count - 1})";

    public string LocationTooltip => Category.IsRecycleBin ? Loc.T("Recycle Bin on all drives") : string.Join(Environment.NewLine, Category.Roots);

    public string NoteText
    {
        get
        {
            var parts = new List<string>();
            if (Scan == null) parts.Add(Loc.T(State));
            if (Category.Note.Length > 0) parts.Add(Loc.T(Category.Note));
            if (Scan != null)
            {
                if (Scan.TooRecent > 0) parts.Add(Loc.F("{0:N0} recent files kept", Scan.TooRecent));
                if (Scan.Inaccessible > 0) parts.Add(Loc.F("{0:N0} folders not readable", Scan.Inaccessible));
                if (Scan.LinksSkipped > 0) parts.Add(Loc.F("{0:N0} links skipped", Scan.LinksSkipped));
                if (Scan.ProtectedSkipped > 0) parts.Add(Loc.F("{0:N0} system files kept", Scan.ProtectedSkipped));
                if (Scan.Error != null) parts.Add(Loc.T(Scan.Error));
                if (State.Length > 0 && State != "Scanned") parts.Add(Loc.T(State));
            }
            return string.Join(" · ", parts);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class CleanupResultRow(ItemResult item)
{
    public ItemResult Item { get; } = item;
    public string OutcomeText => Item.OutcomeText;
    public string Location => Item.Location;
    public string SizeText => Item.SizeText;
    public string DetailText => Item.DetailText;
    public bool CanShowAdvice => CleanupAdvice.IsBlocked(Item);
    public Visibility AdviceVisibility => CanShowAdvice ? Visibility.Visible : Visibility.Collapsed;
    public string AdviceText => Loc.T(CleanupAdvice.For(Item));
    public string ActionText => Loc.T("How to remove…");
}

public partial class CleanupView : UserControl
{
    private readonly ObservableCollection<CategoryRow> _rows = new();
    private CancellationTokenSource? _cts;
    private OperationReport? _lastReport;
    private bool _busy;

    public CleanupView()
    {
        InitializeComponent();
        UiText.Translate(this);
        GridLook.Apply(ResultsGrid);
        foreach (var c in CleanupCatalog.Build()) _rows.Add(new CategoryRow(c));
        var view = CollectionViewSource.GetDefaultView(_rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CategoryRow.Group)));
        CategoriesGrid.ItemsSource = view;
        ApplySettings();
        UpdateCleanButton();
    }

    public bool IsBusy => _busy;

    /// <summary>Picks up the default removal method from Settings (unless a cleanup is running).</summary>
    public void ApplySettings()
    {
        if (_busy) return;
        bool permanent = AppSettings.Current.DefaultCleanupMethod == "Permanent";
        PermanentOption.IsChecked = permanent;
        RecycleOption.IsChecked = !permanent;
    }

    /// <summary>Called when the page is shown.</summary>
    public void Opened()
    {
        if (AppSettings.Current.ScanWhenCleanupOpens && !_busy && _rows.All(r => r.Scan == null) && ResultsPanel.Visibility != Visibility.Visible)
            _ = ScanAsync();
    }

    public void StartScanFromDashboard()
    {
        if (!_busy) _ = ScanAsync();
    }

    /// <summary>Opened from a Storage finding: selects that one category so the person can scan, review and confirm it. Nothing is removed here.</summary>
    public void FocusCategory(string id)
    {
        var row = _rows.FirstOrDefault(r => r.Category.Id == id);
        if (row == null) return;
        if (!_busy) row.IsSelected = true;
        CategoriesGrid.ScrollIntoView(row);
        UpdateCleanButton();
        MainWindow.Shell?.SetStatus(Loc.F("\"{0}\" is selected. Scan, review what was found, then confirm before anything is removed.", row.Name));
    }

    private void ScanButton_Click(object sender, RoutedEventArgs e) => _ = ScanAsync();

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelButton.IsEnabled = false;
        MainWindow.Shell?.SetStatus(Loc.T("Cancelling… finishing the current item."));
    }

    private void CategoryCheck_Click(object sender, RoutedEventArgs e) => UpdateCleanButton();

    // Rows are chosen with their check boxes; a highlighted row would only be confused with "selected for cleaning".
    private void CategoriesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoriesGrid.SelectedItems.Count > 0) CategoriesGrid.UnselectAll();
    }

    private void Method_Changed(object sender, RoutedEventArgs e) => UpdateCleanButton();

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.IsSelected = true;
        UpdateCleanButton();
        MainWindow.Shell?.SetStatus(Loc.T("All categories selected. Review browser caches and the Recycle Bin before cleaning."));
    }

    private void SelectNoneButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.IsSelected = false;
        UpdateCleanButton();
        MainWindow.Shell?.SetStatus(Loc.T("No categories selected."));
    }

    private void UpdateCleanButton()
    {
        if (CleanButton == null) return;
        var ready = _rows.Where(r => r.IsSelected && r.Scan != null && r.Scan.ItemCount > 0).ToList();
        CleanButton.IsEnabled = !_busy && ready.Count > 0;
        CleanButton.Content = ready.Count > 0
            ? Loc.F("C_lean selected ({0})…", Format.Bytes(ready.Sum(r => r.Scan!.TotalBytes)))
            : Loc.T("C_lean selected…");
        SelectAllButton.IsEnabled = SelectNoneButton.IsEnabled = !_busy;
    }

    private void SetBusy(bool busy, string text)
    {
        _busy = busy;
        ScanButton.IsEnabled = RescanResultsButton.IsEnabled = !busy;
        ResultsGrid.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        CategoriesGrid.IsEnabled = !busy;
        RecycleOption.IsEnabled = PermanentOption.IsEnabled = !busy;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ProgressText.Text = text;
        if (text.Length > 0) MainWindow.Shell?.SetStatus(text);
        UpdateCleanButton();
    }

    private async Task ScanAsync()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true, Loc.T("Scanning…"));
        Progress.IsIndeterminate = false;
        Progress.Value = 0;
        foreach (var r in _rows) { r.Scan = null; r.State = "Waiting to scan"; }
        int done = 0;
        bool cancelled = false;
        try
        {
            foreach (var row in _rows)
            {
                ct.ThrowIfCancellationRequested();
                row.State = "Scanning…";
                ProgressText.Text = Loc.F("Scanning {0}…", row.Name);
                var scan = await Task.Run(() => CleanupScanner.Scan(row.Category, ct), ct);
                row.Scan = scan;
                row.State = "Scanned";
                done++;
                Progress.Value = done * 100.0 / _rows.Count;
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            foreach (var r in _rows.Where(r => r.Scan == null)) r.State = "Not scanned (cancelled)";
        }
        finally
        {
            var found = _rows.Where(r => r.Scan != null).ToList();
            var selectedBytes = found.Where(r => r.IsSelected).Sum(r => r.Scan!.TotalBytes);
            SetBusy(false, "");
            MainWindow.Shell?.SetStatus(cancelled
                ? Loc.F("Scan cancelled after {0} of {1} categories. Results shown are partial.", done, _rows.Count)
                : Loc.F("Scan complete: {0} found, {1} in the selected categories. Review, then clean.",
                    Format.Bytes(found.Sum(r => r.Scan!.TotalBytes)), Format.Bytes(selectedBytes)));
        }
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _rows.Where(r => r.IsSelected && r.Scan != null && r.Scan.ItemCount > 0).ToList();
        if (selected.Count == 0) return;
        var method = PermanentOption.IsChecked == true ? CleanupMethod.Permanent : CleanupMethod.RecycleBin;
        bool isAdmin = AppPaths.IsAdministrator();

        var sb = new StringBuilder();
        sb.AppendLine(Loc.F("Clean {0}, {1} in total:", Format.Count(selected.Count, "category", "categories"),
            Format.Bytes(selected.Sum(r => r.Scan!.TotalBytes))));
        sb.AppendLine();
        foreach (var r in selected)
        {
            var how = Loc.T(r.Category.AlwaysPermanent ? "PERMANENT" : method == CleanupMethod.Permanent ? "permanent" : "to Recycle Bin");
            sb.AppendLine($"•  {r.Name} — {Format.Bytes(r.Scan!.TotalBytes)} ({how})");
        }
        sb.AppendLine();
        if (selected.Any(r => !r.Category.AlwaysPermanent))
            sb.AppendLine(Loc.T(method == CleanupMethod.Permanent
                ? "Files will be DELETED PERMANENTLY and cannot be restored."
                : "Files will be moved to the Recycle Bin. You can restore them from there; the space is freed when the Recycle Bin is emptied."));
        if (selected.Any(r => r.Category.IsRecycleBin))
            sb.AppendLine().AppendLine(Loc.T("Emptying the Recycle Bin PERMANENTLY DELETES everything in it. This cannot be undone."));
        if (!isAdmin && selected.Any(r => r.Category.RequiresAdmin))
            sb.AppendLine().AppendLine(Loc.T("Some categories need administrator permission. Windows will ask you once."));
        sb.AppendLine().AppendLine(Loc.T("Files in use, changed since the scan, or reached through links will be skipped."));

        bool permanentAny = method == CleanupMethod.Permanent || selected.Any(r => r.Category.AlwaysPermanent);
        if (!Dialog.Confirm(this, sb.ToString(), Loc.T(permanentAny ? "Confirm permanent deletion" : "Confirm cleanup"), permanentAny))
        {
            MainWindow.Shell?.SetStatus(Loc.T("Cleanup not started. Nothing was changed."));
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true, Loc.T("Cleaning…"));
        var report = new OperationReport();
        var adminParts = new List<CleanupPart>();
        try
        {
            int total = selected.Sum(r => Math.Max(1, r.Scan!.Files.Count));
            int before = 0;
            foreach (var row in selected)
            {
                if (ct.IsCancellationRequested)
                {
                    report.Cancelled = true;
                    report.NotProcessed += row.Scan!.ItemCount;
                    row.State = "Not cleaned (cancelled)";
                    continue;
                }
                if (row.Category.RequiresAdmin && !isAdmin)
                {
                    adminParts.Add(new CleanupPart { CategoryId = row.Category.Id, Files = row.Scan!.Files.ToList() });
                    continue;
                }
                int offset = before;
                var progress = new Progress<CleanupProgress>(p =>
                {
                    Progress.Value = (offset + p.Done) * 100.0 / total;
                    ProgressText.Text = p.Current.Length > 0 ? $"{row.Name}: {p.Current}" : row.Name;
                });
                var scan = row.Scan!;
                var part = await StaTask.Run(() => CleanupExecutor.Clean(scan, method, progress, ct));
                report.Merge(part);
                row.State = "Cleaned · scan again to refresh";
                row.Scan = null;
                before += Math.Max(1, scan.Files.Count);
            }

            if (adminParts.Count > 0 && !ct.IsCancellationRequested)
            {
                Progress.IsIndeterminate = true;
                ProgressText.Text = Loc.T("Waiting for administrator permission and cleaning protected locations…");
                var job = new ElevatedJob { Kind = "cleanup", Method = method, Cleanups = adminParts };
                var elevated = await Elevation.RunAsync(job, ct);
                if (elevated == null)
                {
                    foreach (var p in adminParts)
                        report.Add(ItemResult.Skip(_rows.First(r => r.Category.Id == p.CategoryId).Category.Name,
                            $"Administrator permission was declined; {p.Files.Count:N0} files were not touched."));
                }
                else report.Merge(elevated);
                foreach (var p in adminParts)
                {
                    var row = _rows.First(r => r.Category.Id == p.CategoryId);
                    row.State = elevated == null ? "Not cleaned (permission declined)" : "Cleaned · scan again to refresh";
                    if (elevated != null) row.Scan = null;
                }
            }
            else if (adminParts.Count > 0)
            {
                report.Cancelled = true;
                report.NotProcessed += adminParts.Sum(p => p.Files.Count);
            }
        }
        catch (Exception ex)
        {
            report.Notes.Add(Loc.F("The cleanup stopped because of an error: {0}", ex.Message));
        }
        finally
        {
            Progress.IsIndeterminate = false;
            SetBusy(false, "");
        }

        ShowReport(report);
        var title = Loc.F("Disk cleanup: {0}", string.Join(Loc.IsArabic ? "، " : ", ", selected.Select(r => r.Name)));
        HistoryStore.Add(HistoryEntry.From("Cleanup", title.Length > 120 ? title[..117] + "…" : title, report));
        MainWindow.Shell?.HistoryChanged();
        MainWindow.Shell?.SetStatus(Loc.F("Cleanup finished: {0}", report.Summarize()));
    }

    private void ShowReport(OperationReport report)
    {
        _lastReport = report;
        ResultsPanel.Visibility = Visibility.Visible;
        Splitter.Visibility = Visibility.Visible;
        CategoriesRow.Height = new GridLength(1, GridUnitType.Star);
        SplitterRow.Height = GridLength.Auto;
        ResultsRow.Height = new GridLength(1, GridUnitType.Star);
        ResultsRow.MinHeight = 260;

        ResultTitle.Text = Loc.T(report.Cancelled ? "Cleanup cancelled" : report.Skipped + report.Failed > 0 ? "Cleanup finished with items left" : "Cleanup finished");
        var line = Loc.F("Freed now: {0}   ·   Moved to Recycle Bin: {1}   ·   {2:N0} removed   ·   {3:N0} skipped   ·   {4:N0} failed",
            Format.Bytes(report.BytesFreed), Format.Bytes(report.BytesRecycled), report.Succeeded, report.Skipped, report.Failed);
        if (report.Cancelled) line += "   ·   " + Loc.F("{0:N0} not processed (cancelled)", report.NotProcessed);
        ResultSummary.Text = line;

        var notes = report.Notes.Select(Loc.T).ToList();
        if (report.EmptyFoldersRemoved > 0) notes.Add(Loc.F("Removed {0} left behind.", Format.Count(report.EmptyFoldersRemoved, "empty folder")));
        if (report.BytesRecycled > 0) notes.Add(Loc.T("Recycled files still use space until the Recycle Bin is emptied; restore them from the Recycle Bin if needed."));
        if (report.Skipped + report.Failed > 0) notes.Add(Loc.T("Items left are listed below. Choose How to remove… for specific steps and to check which apps or services are using a locked file."));
        ResultNotes.Text = string.Join("  ", notes);
        ResultNotes.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowAllResults.IsChecked = report.Skipped + report.Failed == 0;
        BindResults();
    }

    private void HideResultsButton_Click(object sender, RoutedEventArgs e)
    {
        ResultsPanel.Visibility = Visibility.Collapsed;
        Splitter.Visibility = Visibility.Collapsed;
        SplitterRow.Height = new GridLength(0);
        ResultsRow.MinHeight = 0;
        ResultsRow.Height = new GridLength(0);
        CategoriesRow.Height = new GridLength(1, GridUnitType.Star);
    }

    private void ShowAllResults_Changed(object sender, RoutedEventArgs e) => BindResults();

    private void BindResults()
    {
        if (_lastReport == null) return;
        IEnumerable<ItemResult> items = _lastReport.Items;
        if (ShowAllResults.IsChecked != true) items = items.Where(i => i.Outcome is Outcome.Skipped or Outcome.Failed);
        ResultsGrid.ItemsSource = items.Take(5000).Select(i => new CleanupResultRow(i)).ToList();
    }

    private async void RemovalHelp_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button { DataContext: CleanupResultRow row } || !row.CanShowAdvice) return;
        var help = new CleanupHelpWindow(row.Item) { Owner = Window.GetWindow(this) };
        help.ShowDialog();
        if (help.RescanRequested && !_busy) await ScanAsync();
    }
}
