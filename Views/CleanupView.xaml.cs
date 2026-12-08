using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Core.Plans;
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

    private long? _lastFreeChange;

    /// <summary>Free space on all fixed drives, to report the real change after a cleanup.</summary>
    private static long FreeSpace()
    {
        long sum = 0;
        foreach (var d in DriveInfo.GetDrives())
            try { if (d.IsReady && d.DriveType == DriveType.Fixed) sum += d.TotalFreeSpace; } catch { }
        return sum;
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _rows.Where(r => r.IsSelected && r.Scan != null && r.Scan.ItemCount > 0).ToList();
        if (selected.Count == 0) return;
        var method = PermanentOption.IsChecked == true ? CleanupMethod.Permanent : CleanupMethod.RecycleBin;

        // 1. Build the plan: every item checked (read-only) for eligibility.
        SetBusy(true, Loc.T("Preparing the cleanup plan… checking each item."));
        CancelButton.IsEnabled = false;
        Progress.IsIndeterminate = true;
        MaintenancePlan plan;
        try
        {
            var scans = selected.Select(r => r.Scan!).ToList();
            plan = await Task.Run(() => PlanBuilder.Build(scans, method));
        }
        catch (Exception ex)
        {
            MainWindow.Shell?.SetStatus(Loc.F("The plan could not be prepared: {0}", ex.Message));
            return;
        }
        finally
        {
            Progress.IsIndeterminate = false;
            SetBusy(false, "");
        }

        // 2. Review and confirm.
        var review = new PlanReviewWindow(plan) { Owner = Window.GetWindow(this) };
        if (review.ShowDialog() != true || !plan.ToExecute.Any())
        {
            MainWindow.Shell?.SetStatus(Loc.T("Cleanup not started. Nothing was changed."));
            return;
        }

        // 3. Run it once, journaled, revalidating every item.
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true, Loc.T("Cleaning…"));
        var title = Loc.F("Disk cleanup: {0}", string.Join(Loc.IsArabic ? "، " : ", ", selected.Select(r => r.Name)));
        if (title.Length > 120) title = title[..117] + "…";
        int total = Math.Max(1, plan.ToExecute.Count());
        var done = new Dictionary<string, int>();
        long freeBefore = FreeSpace();
        OperationReport report;
        try
        {
            report = await PlanExecutor.ExecuteAsync(plan, title, Elevation.RunAsync, (category, p) => Dispatcher.BeginInvoke(() =>
            {
                done[category] = p.Done;
                Progress.Value = done.Values.Sum() * 100.0 / total;
                ProgressText.Text = p.Current.Length > 0 ? $"{Loc.T(category)}: {p.Current}" : Loc.T(category);
            }), ct);
        }
        catch (Exception ex)
        {
            report = new OperationReport();
            report.Notes.Add(Loc.F("The cleanup stopped because of an error: {0}", ex.Message));
        }
        finally
        {
            Progress.IsIndeterminate = false;
            SetBusy(false, "");
        }
        _lastFreeChange = FreeSpace() - freeBefore;

        foreach (var row in selected)
        {
            bool declined = report.Items.Any(i => i.Location == row.Category.Name && i.Detail.Contains("declined", StringComparison.Ordinal));
            row.State = declined ? "Not cleaned (permission declined)" : report.Cancelled ? "Stopped · scan again to refresh" : "Cleaned · scan again to refresh";
            row.Scan = null;
        }

        ShowReport(report);
        HistoryStore.Add(HistoryEntry.From("Cleanup", title, report));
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
        if (_lastFreeChange is long change)
            notes.Add(Loc.F("Measured change in free disk space: {0}{1} (other programs can also change it).", change >= 0 ? "+" : "−", Format.Bytes(Math.Abs(change))));
        _lastFreeChange = null;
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
