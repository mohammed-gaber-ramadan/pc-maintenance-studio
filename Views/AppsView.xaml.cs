using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public partial class AppsView : UserControl
{
    private List<InstalledApp> _apps = new();
    private ICollectionView? _view;
    private bool _loaded;
    private bool _loading;

    private InstalledApp? _current;
    private UninstallCommand? _command;
    private CancellationTokenSource? _waitCts;
    private CancellationTokenSource? _leftoverCts;
    private LeftoverScanResult? _leftovers;
    private string? _backupFolder;

    public AppsView()
    {
        InitializeComponent();
        UiText.Translate(this);
        GridLook.Apply(AppsGrid, LeftoverGrid, ExcludedGrid, RemovalGrid);
    }

    public bool IsReady => _loaded && !_loading && (AppTabs.SelectedIndex != 1 || StorePanel.IsListLoaded) && !UpdatesTab.IsBusy;

    /// <summary>True while an uninstaller, leftover scan, removal or update check/update is running.</summary>
    public bool IsBusy => (FlowMode.Visibility == Visibility.Visible && !BackButton.IsEnabled) || UpdatesTab.IsBusy;

    private void AppTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != AppTabs) return;
        if (AppTabs.SelectedIndex == 1 && !StorePanel.IsListLoaded) _ = StorePanel.LoadAsync();
    }

    /// <summary>Opens one of the lists: 0 desktop apps, 1 Store apps, 2 updates (used by command-line checks).</summary>
    public void ShowTab(int index) => AppTabs.SelectedIndex = index;

    public StoreAppsPanel Store => StorePanel;
    public UpdatesPanel Updates => UpdatesTab;

    public void EnsureLoaded()
    {
        if (!_loaded) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        RefreshButton.IsEnabled = false;
        CountText.Text = Loc.T("Reading installed apps…");
        MainWindow.Shell?.SetStatus(Loc.T("Reading installed apps from Windows…"));
        try
        {
            _apps = await Task.Run(InstalledAppsProvider.GetInstalledApps);
            _view = CollectionViewSource.GetDefaultView(_apps);
            _view.Filter = Filter;
            _view.SortDescriptions.Add(new SortDescription(nameof(InstalledApp.DisplayName), ListSortDirection.Ascending));
            AppsGrid.ItemsSource = _view;
            _loaded = true;
            UpdateCount();
            MainWindow.Shell?.SetStatus(Loc.F("Found {0}.", Format.Count(_apps.Count, "installed app")));
        }
        catch (Exception ex)
        {
            CountText.Text = Loc.T("Could not read the app list.");
            MainWindow.Shell?.SetStatus(Loc.F("Could not read the app list: {0}", ex.Message));
        }
        finally
        {
            _loading = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private bool Filter(object o)
    {
        var q = SearchBox.Text.Trim();
        if (q.Length == 0) return true;
        var a = (InstalledApp)o;
        return a.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
               a.Publisher.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private void UpdateCount()
    {
        if (_view == null) return;
        int shown = _view.Cast<object>().Count();
        CountText.Text = shown == _apps.Count ? Format.Count(_apps.Count, "app") : Loc.F("{0:N0} of {1:N0} apps", shown, _apps.Count);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _view?.Refresh();
        UpdateCount();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void AppsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppsGrid.SelectedItem is not InstalledApp app)
        {
            NoSelectionText.Visibility = Visibility.Visible;
            SelectionPanel.Visibility = Visibility.Collapsed;
            return;
        }
        NoSelectionText.Visibility = Visibility.Collapsed;
        SelectionPanel.Visibility = Visibility.Visible;
        SelName.Text = string.IsNullOrEmpty(app.Version) ? app.DisplayName : $"{app.DisplayName}  ·  {app.Version}";
        if (UninstallCommandParser.TryParse(app.UninstallString, out var cmd, out var error))
        {
            SelCommand.Text = Loc.F(cmd!.IsMsi ? "Windows Installer: {0}" : "Uninstaller: {0}", cmd.Display);
            UninstallButton.IsEnabled = true;
            SettingsButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            SelCommand.Text = Loc.F("Can't run this uninstaller: {0}", Loc.T(error));
            UninstallButton.IsEnabled = false;
            SettingsButton.Visibility = Visibility.Visible;
        }
        var loc = app.InstallLocation.Length > 0 ? app.InstallLocation : Loc.T("not registered");
        SelDetail.Text = Loc.F("Installed for: {0}   ·   Location: {1}   ·   Registered at {2}", app.ScopeText, loc, app.RegistryLocation);
        OpenFolderButton.IsEnabled = app.InstallLocation.Length > 0 && Directory.Exists(app.InstallLocation);
    }

    private void AppsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AppsGrid.SelectedItem is InstalledApp && UninstallButton.IsEnabled) UninstallButton_Click(sender, e);
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppsGrid.SelectedItem is InstalledApp app && Directory.Exists(app.InstallLocation))
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { app.InstallLocation }, UseShellExecute = false });
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });

    // ===== Guided uninstall =====

    private void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppsGrid.SelectedItem is not InstalledApp app) return;
        if (!UninstallCommandParser.TryParse(app.UninstallString, out var cmd, out var error))
        {
            Dialog.Info(this, Loc.T(error), Loc.T("Can't uninstall"));
            return;
        }
        var msg = Loc.F("Uninstall {0}?", app.DisplayName) + "\n\n" + Loc.T("This runs the app's own uninstaller:") + "\n" + cmd!.Display + "\n\n" +
                  Loc.T("Follow the steps in its window. When it finishes you can review leftovers; nothing else is removed without your confirmation.");
        if (!Dialog.Confirm(this, msg, Loc.T("Confirm uninstall")))
        {
            MainWindow.Shell?.SetStatus(Loc.T("Uninstall not started."));
            return;
        }
        _current = app;
        _command = cmd;
        ResetFlow();
        ListMode.Visibility = Visibility.Collapsed;
        FlowMode.Visibility = Visibility.Visible;
        FlowTitle.Text = Loc.F("Uninstall {0}", app.DisplayName);
        FlowSubtitle.Text = $"{(app.Publisher.Length > 0 ? app.Publisher + " · " : "")}{(app.Version.Length > 0 ? Loc.F("version {0}", app.Version) + " · " : "")}{app.ScopeText}";
        _ = RunUninstallAsync();
    }

    private void ResetFlow()
    {
        OutcomePanel.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Collapsed;
        LeftoverCard.Visibility = Visibility.Collapsed;
        LeftoverResults.Visibility = Visibility.Collapsed;
        RemovalCard.Visibility = Visibility.Collapsed;
        LeftoverStatus.Text = "";
        ScanLeftoversButton.IsEnabled = true;
        _leftovers = null;
        _backupFolder = null;
    }

    private async Task RunUninstallAsync()
    {
        var app = _current!;
        _waitCts = new CancellationTokenSource();
        BackButton.IsEnabled = false;
        RetryButton.Visibility = Visibility.Collapsed;
        OutcomePanel.Visibility = Visibility.Collapsed;
        RunProgress.Visibility = Visibility.Visible;
        StopWaitingButton.Visibility = Visibility.Visible;
        StopWaitingButton.IsEnabled = true;
        RunStatus.Text = Loc.T("Starting the uninstaller…");
        var status = new Progress<string>(s => { RunStatus.Text = Loc.T(s); MainWindow.Shell?.SetStatus(Loc.T(s)); });

        UninstallOutcome outcome;
        try { outcome = await UninstallRunner.RunAsync(app, _command!, status, _waitCts.Token); }
        catch (Exception ex) { outcome = new UninstallOutcome(UninstallStatus.CouldNotStart, null, ex.Message); }

        RunProgress.Visibility = Visibility.Collapsed;
        StopWaitingButton.Visibility = Visibility.Collapsed;
        BackButton.IsEnabled = true;
        RunStatus.Text = Loc.F("Ran: {0}", _command!.Display);
        OutcomePanel.Visibility = Visibility.Visible;
        OutcomeTitle.Text = Loc.T(outcome.Title) + (outcome.ExitCode is int c ? "  " + Loc.F("(exit code {0})", c) : "");
        OutcomeTitle.SetResourceReference(TextBlock.ForegroundProperty,
            outcome.Succeeded ? "SystemFillColorSuccessBrush" :
            outcome.Status is UninstallStatus.Failed or UninstallStatus.CouldNotStart ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush");
        OutcomeText.Text = Loc.T(outcome.Message);
        MainWindow.Shell?.SetStatus($"{app.DisplayName}: {Loc.T(outcome.Title)}. {Loc.T(outcome.Message)}");

        var report = new OperationReport();
        report.Add(new ItemResult
        {
            Location = app.RegistryLocation,
            Outcome = outcome.Succeeded ? Outcome.Deleted : outcome.Status is UninstallStatus.Failed or UninstallStatus.CouldNotStart ? Outcome.Failed : Outcome.Skipped,
            Detail = outcome.Title + ": " + outcome.Message,
        });
        var entry = HistoryEntry.From("Uninstall", Loc.F("Uninstall {0}", app.DisplayName) + ": " + Loc.T(outcome.Title), report);
        entry.Summary = Loc.T(outcome.Message);
        HistoryStore.Add(entry);
        MainWindow.Shell?.HistoryChanged();

        if (outcome.Succeeded)
        {
            LeftoverCard.Visibility = Visibility.Visible;
            _loaded = false; // the list changed
        }
        else if (outcome.Status is UninstallStatus.NotRemoved or UninstallStatus.Failed or UninstallStatus.Cancelled or UninstallStatus.StoppedWaiting)
        {
            RetryButton.Visibility = Visibility.Visible;
        }
    }

    private void StopWaitingButton_Click(object sender, RoutedEventArgs e)
    {
        _waitCts?.Cancel();
        StopWaitingButton.IsEnabled = false;
    }

    private void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        if (!_current.IsStillRegistered())
        {
            Dialog.Info(this, Loc.T("The app is no longer registered, so its uninstaller can't be run again."), Loc.T("Already removed"));
            LeftoverCard.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Collapsed;
            return;
        }
        _ = RunUninstallAsync();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        _leftoverCts?.Cancel();
        FlowMode.Visibility = Visibility.Collapsed;
        ListMode.Visibility = Visibility.Visible;
        if (!_loaded) _ = LoadAsync();
    }

    // ===== Leftovers =====

    private async void ScanLeftoversButton_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var app = _current;
        _leftoverCts = new CancellationTokenSource();
        var ct = _leftoverCts.Token;
        ScanLeftoversButton.IsEnabled = false;
        CancelLeftoversButton.IsEnabled = true;
        BackButton.IsEnabled = false;
        LeftoverStatus.Text = Loc.T("Scanning program folders, app data folders, shortcuts and registry…");
        MainWindow.Shell?.SetStatus(LeftoverStatus.Text);
        try
        {
            var remaining = await Task.Run(InstalledAppsProvider.GetInstalledApps, ct);
            _leftovers = await Task.Run(() => LeftoverScanner.Scan(app, remaining, ct), ct);
            ShowLeftovers();
        }
        catch (OperationCanceledException)
        {
            LeftoverStatus.Text = Loc.T("Leftover scan cancelled. Nothing was changed.");
            ScanLeftoversButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            LeftoverStatus.Text = Loc.F("The leftover scan failed: {0}", ex.Message);
            ScanLeftoversButton.IsEnabled = true;
        }
        finally
        {
            CancelLeftoversButton.IsEnabled = false;
            BackButton.IsEnabled = true;
            MainWindow.Shell?.SetStatus(LeftoverStatus.Text);
        }
    }

    private void ShowLeftovers()
    {
        var r = _leftovers!;
        LeftoverResults.Visibility = Visibility.Visible;
        LeftoverGrid.ItemsSource = r.Removable;
        ExcludedGrid.ItemsSource = r.Excluded;
        ExcludedHeader.Text = Loc.F("Found but not offered for removal ({0}) – shared, protected or ambiguous", r.Excluded.Count);
        ExcludedExpander.Visibility = r.Excluded.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var notes = r.Notes.Count > 0 ? " " + string.Join(" ", r.Notes.Select(Loc.T)) : "";
        LeftoverStatus.Text = r.Removable.Count == 0
            ? Loc.T("No leftovers could be reliably tied to this app.") + notes
            : Loc.F("Found {0} tied to this app ({1} on disk). Select what to remove.", Format.Count(r.Removable.Count, "leftover"), Format.Bytes(r.Removable.Sum(i => i.Size))) + notes;
        UpdateRemoveButton();
    }

    private void LeftoverCheck_Click(object sender, RoutedEventArgs e) => UpdateRemoveButton();

    private void UpdateRemoveButton()
    {
        int n = _leftovers?.Removable.Count(i => i.IsSelected) ?? 0;
        RemoveButton.IsEnabled = n > 0;
        RemoveButton.Content = new AccessText { Text = n > 0 ? Loc.F("_Remove selected ({0})…", n) : Loc.T("_Remove selected…") };
    }

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_leftovers == null) return;
        foreach (var i in _leftovers.Removable) i.IsSelected = true;
        UpdateRemoveButton();
    }

    private void ClearSelectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_leftovers == null) return;
        foreach (var i in _leftovers.Removable) i.IsSelected = false;
        UpdateRemoveButton();
    }

    private void CancelLeftoversButton_Click(object sender, RoutedEventArgs e)
    {
        _leftoverCts?.Cancel();
        CancelLeftoversButton.IsEnabled = false;
    }

    private async void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_leftovers == null || _current == null) return;
        var selected = _leftovers.Removable.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) return;
        bool isAdmin = AppPaths.IsAdministrator();
        int files = selected.Count(i => i.Kind != LeftoverKind.RegistryKey);
        int keys = selected.Count - files;

        var sb = new StringBuilder();
        sb.AppendLine(Loc.F("Remove {0} of {1}?", Format.Count(selected.Count, "selected leftover"), _current.DisplayName));
        sb.AppendLine();
        if (files > 0) sb.AppendLine("•  " + Loc.F("{0} ({1}) will be moved to the Recycle Bin.", Format.Count(files, "file or folder", "files and folders"), Format.Bytes(selected.Where(i => i.Kind != LeftoverKind.RegistryKey).Sum(i => i.Size))));
        if (keys > 0) sb.AppendLine("•  " + Loc.F("{0} will be backed up to a .reg file, then removed. You can restore them from History.", Format.Count(keys, "registry key")));
        if (!isAdmin && selected.Any(i => i.RequiresAdmin)) sb.AppendLine().AppendLine(Loc.T("Some items need administrator permission. Windows will ask you once."));
        sb.AppendLine().AppendLine(Loc.T("Each item is checked again just before it is removed."));
        if (!Dialog.Confirm(this, sb.ToString(), Loc.T("Confirm leftover removal")))
        {
            MainWindow.Shell?.SetStatus(Loc.T("Nothing was removed."));
            return;
        }

        _leftoverCts = new CancellationTokenSource();
        var ct = _leftoverCts.Token;
        RemoveButton.IsEnabled = false;
        BackButton.IsEnabled = false;
        CancelLeftoversButton.IsEnabled = true;
        LeftoverStatus.Text = Loc.T("Removing selected leftovers…");
        MainWindow.Shell?.SetStatus(LeftoverStatus.Text);

        _backupFolder = keys > 0 ? AppPaths.NewBackupFolder(_current.DisplayName) : null;
        var backup = _backupFolder ?? Path.Combine(AppPaths.BackupsRoot, "unused");
        var mine = selected.Where(i => !i.RequiresAdmin || isAdmin).ToList();
        var elevated = selected.Except(mine).ToList();
        var report = new OperationReport();
        try
        {
            if (mine.Count > 0)
                report.Merge(await StaTask.Run(() => LeftoverRemover.Remove(mine, backup, useRecycleBin: true, ct)));
            if (elevated.Count > 0)
            {
                if (ct.IsCancellationRequested) { report.Cancelled = true; report.NotProcessed += elevated.Count; }
                else
                {
                    LeftoverStatus.Text = Loc.T("Waiting for administrator permission…");
                    var job = new ElevatedJob { Kind = "leftovers", Leftovers = elevated, BackupFolder = backup, UseRecycleBin = true };
                    var r = await Elevation.RunAsync(job, ct);
                    if (r == null)
                        foreach (var i in elevated) report.Add(ItemResult.Skip(i.Location, "Administrator permission was declined; left alone."));
                    else report.Merge(r);
                }
            }
        }
        catch (Exception ex) { report.Notes.Add(Loc.F("Removal stopped because of an error: {0}", ex.Message)); }
        finally
        {
            CancelLeftoversButton.IsEnabled = false;
            BackButton.IsEnabled = true;
        }

        // Keep only what is still there in the review list.
        var done = new HashSet<string>(report.Items.Where(i => i.Outcome is Outcome.Recycled or Outcome.Deleted or Outcome.BackedUpAndDeleted)
            .Select(i => i.Location), StringComparer.OrdinalIgnoreCase);
        _leftovers.Removable.RemoveAll(i => done.Contains(i.Location) || done.Contains(i.Path));
        foreach (var i in _leftovers.Removable) i.IsSelected = false;
        LeftoverGrid.ItemsSource = null;
        LeftoverGrid.ItemsSource = _leftovers.Removable;
        UpdateRemoveButton();

        RemovalCard.Visibility = Visibility.Visible;
        RemovalSummary.Text = report.Summarize() + (report.Notes.Count > 0 ? " " + string.Join(" ", report.Notes.Select(Loc.T)) : "") +
                              (_backupFolder != null ? "\n" + Loc.F("Registry backups: {0}", _backupFolder) : "");
        RemovalGrid.ItemsSource = report.Items;
        OpenBackupButton.Visibility = _backupFolder != null && Directory.Exists(_backupFolder) ? Visibility.Visible : Visibility.Collapsed;
        LeftoverStatus.Text = _leftovers.Removable.Count > 0 ? Loc.F("{0} leftovers remain listed.", _leftovers.Removable.Count) : Loc.T("All listed leftovers were handled.");

        HistoryStore.Add(HistoryEntry.From("Leftovers", Loc.F("Leftovers of {0}", _current.DisplayName), report, _backupFolder));
        MainWindow.Shell?.HistoryChanged();
        MainWindow.Shell?.SetStatus(Loc.F("Leftover removal finished: {0}", report.Summarize()));
    }

    private void OpenBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_backupFolder != null && Directory.Exists(_backupFolder))
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _backupFolder }, UseShellExecute = false });
    }

    private void ViewHistoryButton_Click(object sender, RoutedEventArgs e) => MainWindow.Shell?.Navigate("history");
}
