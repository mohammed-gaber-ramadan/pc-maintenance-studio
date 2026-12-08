using System.Windows;
using System.Windows.Controls;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public sealed class UpdateRow(UpdateCandidate c)
{
    public UpdateCandidate Candidate { get; } = c;
    public string Name => Candidate.Package.Name;
    public string Publisher => Candidate.App?.Publisher is { Length: > 0 } p ? p : "—";
    public string Current => Candidate.Package.Version;
    public string Available => Candidate.Package.Available;
    public string Package => $"{Candidate.Package.Id} ({Candidate.Package.Source})";
    public string Scope => Candidate.App?.ScopeText ?? "—";
    public string MatchText => Loc.T(Candidate.Why) + (Candidate.Package.RequiresExplicitTarget ? " " + Loc.T("(pinned: updated only when chosen here)") : "");
    public bool CanUpdate => Candidate.CanUpdate;
    public string ActionText => Loc.T("Update…");
    public string ActionName => Loc.F("Update {0}", Name);
    public Visibility ActionVisibility => CanUpdate ? Visibility.Visible : Visibility.Collapsed;
    public override string ToString() => $"{Name} {Current} → {Available}, {MatchText}";
}

/// <summary>On-demand WinGet update discovery and individually approved updates.</summary>
public partial class UpdatesPanel : UserControl
{
    private List<UpdateRow> _rows = new();
    private CancellationTokenSource? _cts;

    public UpdatesPanel()
    {
        InitializeComponent();
        UiText.Translate(this);
        GridLook.Apply(UpdatesGrid);
    }

    /// <summary>The WinGet program to use (tests can point this at a stand-in).</summary>
    public WingetClient Client { get; set; } = new();
    public bool IsBusy { get; private set; }

    private void SetBusy(bool busy, bool checking)
    {
        IsBusy = busy;
        CheckButton.IsEnabled = !busy;
        CancelCheckButton.IsEnabled = busy && checking;
        CheckProgress.Visibility = busy && checking ? Visibility.Visible : Visibility.Collapsed;
        UpdatesGrid.IsEnabled = !busy;
    }

    private void CancelCheckButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelCheckButton.IsEnabled = false;
    }

    private void CheckButton_Click(object sender, RoutedEventArgs e) => _ = CheckAsync();

    public async Task CheckAsync()
    {
        if (IsBusy) return;
        _cts = new CancellationTokenSource();
        SetBusy(true, checking: true);
        CheckStatus.Text = Loc.T("Asking WinGet for updates… this can take a minute.");
        MainWindow.Shell?.SetStatus(CheckStatus.Text);
        try
        {
            var result = await Client.DiscoverAsync(_cts.Token);
            if (result.Cancelled) { CheckStatus.Text = Loc.T("Check for updates cancelled. Nothing was changed."); return; }
            if (result.Problem != null && result.Upgrades.Count == 0)
            {
                CheckStatus.Text = Loc.T(result.Message);
                _rows = new();
                UpdatesGrid.ItemsSource = null;
                return;
            }
            var apps = await Task.Run(InstalledAppsProvider.GetInstalledApps);
            _rows = UpdateMatcher.Match(result.Upgrades, apps).Select(c => new UpdateRow(c)).ToList();
            Bind();
            int runnable = _rows.Count(r => r.CanUpdate);
            CheckStatus.Text = _rows.Count == 0
                ? Loc.F("No updates found (WinGet {0}).", result.WingetVersion)
                : Loc.F("{0} found by WinGet {1}: {2} can be updated from here; {3} stay read-only (reason shown).",
                    Format.Count(_rows.Count, "update"), result.WingetVersion, runnable, _rows.Count - runnable)
                  + (result.UnparsedRows > 0 ? " " + Loc.F("{0:N0} lines of WinGet's output could not be read and were left out.", result.UnparsedRows) : "");
        }
        catch (Exception ex) { CheckStatus.Text = Loc.F("The check could not run: {0}", ex.Message); }
        finally
        {
            SetBusy(false, checking: true);
            MainWindow.Shell?.SetStatus(CheckStatus.Text);
        }
    }

    private void ShowReadOnly_Changed(object sender, RoutedEventArgs e) => Bind();

    private void Bind()
    {
        if (UpdatesGrid == null) return;
        UpdatesGrid.ItemsSource = ShowReadOnly.IsChecked == true ? _rows : _rows.Where(r => r.CanUpdate).ToList();
    }

    private async void UpdateRow_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy || sender is not Button { DataContext: UpdateRow { CanUpdate: true } row }) return;
        var c = row.Candidate;
        var question = Loc.F("Update {0} from {1} to {2}?", c.Package.Name, c.Package.Version, c.Package.Available) + "\n\n" +
                       Loc.F("Package: {0} from the {1} source", c.Package.Id, c.Package.Source) + "\n" +
                       Loc.F("Publisher: {0}", row.Publisher) + "\n" +
                       Loc.F("Installed for: {0}", row.Scope) + "\n\n" +
                       Loc.T("WinGet downloads the installer published for this package and runs it. The installer may show its own window or ask for administrator permission. You can cancel while it downloads; once the installer starts it finishes on its own.");
        if (!Dialog.Confirm(this, question, Loc.T("Update app"))) return;
        await RunUpdateAsync(row);
    }

    public async Task RunUpdateAsync(UpdateRow row)
    {
        var c = row.Candidate;
        _cts = new CancellationTokenSource();
        SetBusy(true, checking: false);
        UpdatePanel.Visibility = Visibility.Visible;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateTitle.Text = Loc.F("Updating {0} to {1}…", c.Package.Name, c.Package.Available);
        UpdateResult.Text = "";
        UpdateOutput.Text = "";
        CancelUpdateButton.IsEnabled = true;
        MainWindow.Shell?.SetStatus(UpdateTitle.Text);
        UpdateOutcome outcome;
        try
        {
            outcome = await Client.UpdateAsync(c.Package, line => Dispatcher.BeginInvoke(() =>
            {
                if (line.Trim().Length > 0) UpdateOutput.Text = line.Trim();
                if (line.Contains("Starting package install", StringComparison.OrdinalIgnoreCase)) CancelUpdateButton.IsEnabled = false;
            }), _cts.Token);
            if (outcome.Kind == UpdateOutcomeKind.Updated)
                outcome = WingetClient.Confirm(outcome, c, await Task.Run(InstalledAppsProvider.GetInstalledApps));
        }
        catch (Exception ex) { outcome = new UpdateOutcome(UpdateOutcomeKind.Failed, -1, "The update could not run: " + ex.Message, ""); }
        finally
        {
            SetBusy(false, checking: false);
            UpdateProgress.Visibility = Visibility.Collapsed;
            CancelUpdateButton.IsEnabled = false;
        }

        UpdateTitle.Text = Loc.T(outcome.Kind switch
        {
            UpdateOutcomeKind.Updated => "Updated",
            UpdateOutcomeKind.UpdatedUnconfirmed => "Update reported, not confirmed",
            UpdateOutcomeKind.RestartRequired => "Updated – restart required",
            UpdateOutcomeKind.Cancelled => "Update cancelled",
            UpdateOutcomeKind.NotApplicable => "No update applied",
            _ => "Update not completed",
        }) + ": " + c.Package.Name;
        UpdateResult.Text = Loc.T(outcome.Message);
        var item = new ItemResult
        {
            Location = $"{c.Package.Name} ({c.Package.Id})",
            Outcome = outcome.Succeeded ? Outcome.Updated : outcome.Kind is UpdateOutcomeKind.Cancelled or UpdateOutcomeKind.NotApplicable ? Outcome.Skipped : Outcome.Failed,
            Detail = outcome.Message,
        };
        var report = new OperationReport();
        report.Add(item);
        var entry = HistoryEntry.From("Update", Loc.F("Update {0}: {1} → {2}", c.Package.Name, c.Package.Version, c.Package.Available), report);
        entry.Summary = Loc.T(outcome.Message);
        HistoryStore.Add(entry);
        MainWindow.Shell?.HistoryChanged();
        MainWindow.Shell?.SetStatus(UpdateTitle.Text + ". " + UpdateResult.Text);
        if (outcome.Succeeded) _ = CheckAsync();
    }

    private void CancelUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelUpdateButton.IsEnabled = false;
        UpdateResult.Text = Loc.T("Cancelling… if the installer has already started, it is left to finish and its result is shown.");
    }
}
