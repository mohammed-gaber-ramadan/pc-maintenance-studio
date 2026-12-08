using System.Windows;
using System.Windows.Controls;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public partial class DashboardView : UserControl
{
    private bool _loading;

    public DashboardView()
    {
        InitializeComponent();
        UiText.Translate(this);
    }

    /// <summary>True once the real data has been shown (used by the screenshot check).</summary>
    public bool IsReady { get; private set; }

    public async void Refresh()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var drive = new DriveInfo(Path.GetPathRoot(windows) ?? "C:\\");
            DriveTitle.Text = Loc.F("System drive ({0})", drive.Name.TrimEnd('\\'));
            if (drive.IsReady)
            {
                long used = drive.TotalSize - drive.AvailableFreeSpace;
                DriveFree.Text = Loc.F("{0} free", Format.Bytes(drive.AvailableFreeSpace));
                DriveDetail.Text = Loc.F("{0} used of {1}", Format.Bytes(used), Format.Bytes(drive.TotalSize));
                DriveBar.Value = drive.TotalSize > 0 ? used * 100.0 / drive.TotalSize : 0;
            }

            var (binBytes, binCount) = await Task.Run(RecycleBin.Query);
            BinSize.Text = Format.Bytes(binBytes);
            BinDetail.Text = binCount == 0 ? Loc.T("Empty") : Loc.F("{0:N0} items on all drives", binCount);

            var history = HistoryStore.Load();
            var last = history.FirstOrDefault(h => h.Kind == "Cleanup");
            LastCleanup.Text = last == null ? Loc.T("No cleanup has been run with this app yet.") : Loc.F("Last cleanup {0}: {1}", last.TimeText, last.Summary);
            Recent.ItemsSource = history.Take(5).ToList();
            NoActivity.Visibility = history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var alerts = Core.Automation.AlertStore.Active().Take(5).ToList();
            AlertsList.ItemsSource = alerts;
            AlertsCard.Visibility = alerts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            var apps = await Task.Run(InstalledAppsProvider.GetInstalledApps);
            AppsCount.Text = apps.Count.ToString("N0");
            int machine = apps.Count(a => a.IsMachineWide);
            AppsDetail.Text = Loc.F("{0:N0} for all users · {1:N0} for you only", machine, apps.Count - machine);
        }
        catch (Exception ex)
        {
            MainWindow.Shell?.SetStatus(Loc.F("Could not read some dashboard details: {0}", ex.Message));
        }
        finally
        {
            _loading = false;
            IsReady = true;
        }
    }

    private void ScanButton_Click(object sender, RoutedEventArgs e) => MainWindow.Shell?.NavigateAndScan();

    private void ShowAlert_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Core.Automation.StorageAlert a }) MainWindow.Shell?.ShowStorageComparison(a.OlderSnapshotId, a.NewerSnapshotId);
    }

    private void DismissAlert_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Core.Automation.StorageAlert a }) return;
        Core.Automation.AlertStore.Dismiss(a.Id);
        Refresh();
        MainWindow.Shell?.SetStatus(Loc.T("Alert dismissed."));
    }

    private void AppsButton_Click(object sender, RoutedEventArgs e) => MainWindow.Shell?.Navigate("apps");
}
