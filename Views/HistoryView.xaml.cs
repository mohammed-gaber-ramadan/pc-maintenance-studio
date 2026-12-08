using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public partial class HistoryView : UserControl
{
    private List<HistoryEntry> _entries = new();

    public HistoryView()
    {
        InitializeComponent();
        UiText.Translate(this);
        GridLook.Apply(ItemsGrid);
    }

    public void Reload()
    {
        var selectedId = (Entries.SelectedItem as HistoryEntry)?.Id;
        _entries = HistoryStore.Load();
        Entries.ItemsSource = _entries;
        EmptyText.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = _entries.Count > 0;
        var again = _entries.FirstOrDefault(e => e.Id == selectedId) ?? _entries.FirstOrDefault();
        Entries.SelectedItem = again;
        if (again == null) ShowEntry(null);
    }

    private void Entries_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowEntry(Entries.SelectedItem as HistoryEntry);

    private void ShowEntry(HistoryEntry? entry)
    {
        NoDetail.Visibility = entry == null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = entry == null ? Visibility.Collapsed : Visibility.Visible;
        if (entry == null) return;
        DetailTitle.Text = entry.Title;
        DetailTime.Text = entry.Time.ToString("F");
        DetailSummary.Text = entry.Summary + (entry.ItemsOmitted > 0 ? "  " + Loc.F("({0:N0} more removed files not listed.)", entry.ItemsOmitted) : "");
        var recovery = new List<string>();
        if (entry.HasRecycled) recovery.Add(Loc.T("Files and folders marked \"Moved to Recycle Bin\" can be put back with Restore until the Recycle Bin is emptied."));
        if (entry.HasRegistryBackups)
            recovery.Add(entry.BackupFolder != null
                ? Loc.F("Registry keys were backed up before removal to {0}. Select one below and choose Restore.", entry.BackupFolder)
                : Loc.T("Registry keys were backed up before removal. Select one below and choose Restore."));
        if (entry.Items.Any(i => i.Outcome == Outcome.Deleted) && entry.Kind == "Cleanup")
            recovery.Add(Loc.T("Items marked \"Deleted permanently\" cannot be restored."));
        DetailRecovery.Text = string.Join(Environment.NewLine, recovery);
        DetailRecovery.Visibility = recovery.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenBinButton.Visibility = entry.HasRecycled ? Visibility.Visible : Visibility.Collapsed;
        RestoreAllButton.Visibility = RestoreFileButton.Visibility = entry.HasRecycled ? Visibility.Visible : Visibility.Collapsed;
        RestoreAllButton.IsEnabled = entry.HasRecycled;
        RestoreFileButton.IsEnabled = false;
        OpenBackupButton.Visibility = entry.BackupFolder != null && Directory.Exists(entry.BackupFolder) ? Visibility.Visible : Visibility.Collapsed;
        RestoreButton.Visibility = entry.HasRegistryBackups ? Visibility.Visible : Visibility.Collapsed;
        ItemsGrid.ItemsSource = entry.Items;
        RestoreButton.IsEnabled = false;
    }

    private void ItemsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RestoreButton.IsEnabled = ItemsGrid.SelectedItem is ItemResult { IsRegistryBackup: true };
        RestoreFileButton.IsEnabled = ItemsGrid.SelectedItem is ItemResult { Outcome: Outcome.Recycled };
    }

    private async void RestoreFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is HistoryEntry entry && ItemsGrid.SelectedItem is ItemResult { Outcome: Outcome.Recycled } item)
            await RestoreFromRecycleBinAsync(entry, new[] { item });
    }

    private async void RestoreAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not HistoryEntry entry) return;
        var items = entry.Items.Where(i => i.Outcome == Outcome.Recycled).ToList();
        if (items.Count == 0) return;
        if (!Dialog.Confirm(this, Loc.F("Put {0} back from the Recycle Bin to where they were?", Format.Count(items.Count, "item")) + "\n\n" +
                                  Loc.T("Items no longer in the Recycle Bin, or whose original place is now taken, are left as they are; nothing is overwritten."),
                Loc.T("Restore from the Recycle Bin"))) return;
        await RestoreFromRecycleBinAsync(entry, items);
    }

    /// <summary>Restores recycled items of one History entry and records the outcome as a new History entry.</summary>
    private async Task RestoreFromRecycleBinAsync(HistoryEntry entry, IReadOnlyList<ItemResult> items)
    {
        RestoreAllButton.IsEnabled = RestoreFileButton.IsEnabled = false;
        MainWindow.Shell?.SetStatus(Loc.T("Restoring from the Recycle Bin…"));
        // Only copies recycled during that entry's operation: up to a day before it was recorded, matching size.
        var until = entry.Time.ToUniversalTime();
        var report = await Task.Run(() =>
        {
            var r = new OperationReport();
            foreach (var i in items)
            {
                var res = RecycleBinRestore.Restore(i.Location, until.AddDays(-1), i.Bytes > 0 ? i.Bytes : null, until);
                r.Add(res.Outcome == RestoreOutcome.Restored
                    ? new ItemResult { Location = res.OriginalPath, Outcome = Outcome.Restored, Bytes = i.Bytes, Detail = res.Detail }
                    : res.Outcome == RestoreOutcome.Failed ? ItemResult.Fail(res.OriginalPath, res.Detail, i.Bytes) : ItemResult.Skip(res.OriginalPath, res.Detail, i.Bytes));
            }
            return r;
        });
        int restored = report.Items.Count(i => i.Outcome == Outcome.Restored);
        var summary = Loc.F("{0} restored, {1} left as they are.", Format.Count(restored, "item"), report.Items.Count - restored);
        var record = HistoryEntry.From("Restore", Loc.F("Restore from the Recycle Bin: {0}", entry.Title), report);
        record.Summary = summary;
        HistoryStore.Add(record);
        MainWindow.Shell?.SetStatus(summary);
        Dialog.Info(this, summary + (report.Items.Count > restored ? "\n\n" + Loc.T("Details for each item are in the new History entry.") : ""),
            Loc.T("Restore from the Recycle Bin"), restored == report.Items.Count ? MessageBoxImage.Information : MessageBoxImage.Warning);
        MainWindow.Shell?.HistoryChanged();
    }

    private void OpenBinButton_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder") { UseShellExecute = false });

    private void OpenBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is HistoryEntry { BackupFolder: { } dir } && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { dir }, UseShellExecute = false });
    }

    private async void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not ItemResult { IsRegistryBackup: true } item || item.Recovery == null) return;
        if (!File.Exists(item.Recovery))
        {
            Dialog.Info(this, Loc.T("The backup file no longer exists:") + "\n" + item.Recovery, Loc.T("Can't restore"), MessageBoxImage.Warning);
            return;
        }
        var question = Loc.T("Restore this registry key from its backup?") + "\n\n" + item.Location + "\n\n" + Loc.F("Backup: {0}", item.Recovery);
        if (!Dialog.Confirm(this, question, Loc.T("Restore registry key"))) return;

        RestoreButton.IsEnabled = false;
        bool ok;
        string error = "";
        if (RegistryBackup.BackupTouchesMachine(item.Recovery) && !AppPaths.IsAdministrator())
        {
            var r = await Elevation.RunAsync(new ElevatedJob { Kind = "regimport", ImportFile = item.Recovery, Import32Bit = item.Is32BitRegistry }, CancellationToken.None);
            ok = r != null && r.Failed == 0 && r.Items.Count > 0;
            error = r == null ? Loc.T("Administrator permission was declined.") : string.Join(" ", r.Items.Select(i => i.DetailText).Concat(r.Notes.Select(Loc.T)));
        }
        else
        {
            var file = item.Recovery;
            var view = item.Is32BitRegistry ? RegistryView.Registry32 : RegistryView.Registry64;
            (ok, error) = await Task.Run(() => (RegistryBackup.TryImport(file, view, out var err), err));
        }

        var report = new OperationReport();
        report.Add(ok
            ? new ItemResult { Location = item.Location, Outcome = Outcome.Restored, Detail = "Restored from backup.", Recovery = item.Recovery }
            : ItemResult.Fail(item.Location, "Restore failed: " + error));
        var entry = HistoryEntry.From("Restore", Loc.F("Restore registry key: {0}", item.Location), report);
        entry.Summary = ok ? Loc.T("The registry key was restored from its backup.") : Loc.F("Restore failed: {0}", error);
        HistoryStore.Add(entry);
        MainWindow.Shell?.SetStatus(entry.Summary);
        Dialog.Info(this, entry.Summary, Loc.T(ok ? "Restored" : "Restore failed"), ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        Reload();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialog.Confirm(this, Loc.T("Clear the activity list?") + "\n\n" +
                                  Loc.T("Registry backup files are kept in the app's Backups folder, and the Recycle Bin is not touched."),
                Loc.T("Clear history"))) return;
        HistoryStore.Clear();
        MainWindow.Shell?.HistoryChanged();
        MainWindow.Shell?.SetStatus(Loc.T("History cleared. Backup files were kept."));
    }
}
