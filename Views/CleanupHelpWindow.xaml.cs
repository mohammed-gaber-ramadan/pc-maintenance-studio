using System.Diagnostics;
using System.Windows;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public partial class CleanupHelpWindow : Window
{
    private readonly ItemResult _item;
    private bool _closed;
    public bool RescanRequested { get; private set; }

    public CleanupHelpWindow(ItemResult item)
    {
        _item = item;
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 32);
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width - 32);
        FlowDirection = Loc.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        UiText.Translate(this);
        FilePath.Text = item.Location;
        Reason.Text = item.DetailText;
        Advice.Text = Loc.T(CleanupAdvice.For(item));
        if (CleanupAdvice.IsInUse(item))
        {
            LockPanel.Visibility = Visibility.Visible;
            Loaded += async (_, _) => await CheckLocksAsync();
        }
        Closed += (_, _) => _closed = true;
    }

    private async Task CheckLocksAsync()
    {
        CheckLocksButton.IsEnabled = false;
        LockDetails.Text = Loc.T("Checking which apps and services are using this file…");
        try
        {
            var result = await Task.Run(() => FileLockInspector.Inspect(_item.Location));
            if (_closed) return;
            LockDetails.Text = result.Error != null ? Loc.T(result.Error)
                : result.Owners.Count == 0 ? Loc.T("Windows did not report an owner. The lock may have ended, or its owner may not be visible. Close related apps or restart Windows, then scan again.")
                : string.Join(Environment.NewLine + Environment.NewLine, result.Owners.Select(owner =>
                {
                    var name = string.IsNullOrWhiteSpace(owner.Name) ? Loc.T("Unnamed process") : owner.Name;
                    var text = Loc.F("{0} (PID {1})", name, owner.ProcessId);
                    if (owner.ServiceName.Length > 0) text += Environment.NewLine + Loc.F("Service name: {0}", owner.ServiceName);
                    if (owner.IsCritical) text += Environment.NewLine + Loc.T("Critical Windows process — leave it running.");
                    return text;
                }));
        }
        catch (Exception)
        {
            if (!_closed) LockDetails.Text = Loc.T("Windows could not identify the programs using this file.");
        }
        finally { if (!_closed) CheckLocksButton.IsEnabled = true; }
    }

    private async void CheckLocks_Click(object sender, RoutedEventArgs e) => await CheckLocksAsync();

    private void TaskManager_Click(object sender, RoutedEventArgs e) => OpenTool("Taskmgr.exe");
    private void Services_Click(object sender, RoutedEventArgs e) => OpenTool("mmc.exe", "services.msc");
    private void ResourceMonitor_Click(object sender, RoutedEventArgs e) => OpenTool("resmon.exe");

    private void OpenTool(string file, string? argument = null)
    {
        try
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var info = new ProcessStartInfo(Path.Combine(system, file)) { UseShellExecute = true };
            if (argument != null) info.ArgumentList.Add(Path.Combine(system, argument));
            Process.Start(info);
        }
        catch (Exception ex)
        {
            Dialog.Info(this, Loc.F("Could not open the Windows tool: {0}", ex.Message), Loc.T("How to remove this item"));
        }
    }

    private void Rescan_Click(object sender, RoutedEventArgs e)
    {
        RescanRequested = true;
        DialogResult = true;
    }
}
