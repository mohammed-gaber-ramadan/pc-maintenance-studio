using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public partial class SettingsView : UserControl
{
    private bool _loading;

    public SettingsView()
    {
        InitializeComponent();
        UiText.Translate(this);
        Load();
    }

    /// <summary>Shows the saved settings.</summary>
    public void Load()
    {
        _loading = true;
        var s = AppSettings.Current;
        ThemeSystem.IsChecked = s.Theme == "System";
        ThemeLight.IsChecked = s.Theme == "Light";
        ThemeDark.IsChecked = s.Theme == "Dark";
        LangEnglish.IsChecked = !Loc.IsArabic;
        LangArabic.IsChecked = Loc.IsArabic;
        MethodRecycle.IsChecked = s.DefaultCleanupMethod != "Permanent";
        MethodPermanent.IsChecked = s.DefaultCleanupMethod == "Permanent";
        ScanOnOpen.IsChecked = s.ScanWhenCleanupOpens;
        DataFolderText.Text = AppPaths.DataRoot;
        OpenBackupsButton.IsEnabled = Directory.Exists(AppPaths.BackupsRoot);
        LanguageBusy.Visibility = Visibility.Collapsed;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
        AboutVersion.Text = Loc.F("Version {0} · Windows x64", version);
        AboutRuntime.Text = Loc.F("Runtime: {0}", RuntimeInformation.FrameworkDescription);
        LoadSchedule();
        _loading = false;
        Dispatcher.BeginInvoke(() => Scroller.ScrollToTop(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Save(string status)
    {
        try
        {
            AppSettings.Current.Save();
            MainWindow.Shell?.SetStatus(status);
        }
        catch (Exception ex)
        {
            MainWindow.Shell?.SetStatus(Loc.F("Settings could not be saved: {0}", ex.Message));
        }
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string theme }) return;
        AppSettings.Current.Theme = theme;
        App.ApplyTheme(theme);
        Save(Loc.T(theme switch { "Light" => "Light theme applied.", "Dark" => "Dark theme applied.", _ => "The theme now follows Windows." }));
    }

    private void Language_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string lang }) return;
        if (lang == Loc.Language) return;
        if (MainWindow.Shell?.IsBusy == true)
        {
            LanguageBusy.Visibility = Visibility.Visible;
            _loading = true;
            LangEnglish.IsChecked = !Loc.IsArabic;
            LangArabic.IsChecked = Loc.IsArabic;
            _loading = false;
            return;
        }
        AppSettings.Current.Language = lang;
        try { AppSettings.Current.Save(); } catch { }
        Loc.SetLanguage(lang);
        // Reopen after this click finishes so the new window is built in the new language.
        Dispatcher.BeginInvoke(() => App.ReopenMainWindow("settings"));
    }

    private void Method_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string method }) return;
        AppSettings.Current.DefaultCleanupMethod = method;
        MainWindow.Shell?.SettingsChanged();
        Save(Loc.T(method == "Permanent"
            ? "Disk Cleanup will delete permanently by default."
            : "Disk Cleanup will move files to the Recycle Bin by default."));
    }

    private void ScanOnOpen_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.ScanWhenCleanupOpens = ScanOnOpen.IsChecked == true;
        Save(Loc.T("Settings saved."));
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.DataRoot);
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { AppPaths.DataRoot }, UseShellExecute = false });
    }

    private void OpenBackups_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(AppPaths.BackupsRoot))
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { AppPaths.BackupsRoot }, UseShellExecute = false });
    }

    private void OpenHelp_Click(object sender, RoutedEventArgs e) => MainWindow.Shell?.OpenHelp();

    // ---------------- Scheduled snapshots and alerts ----------------

    /// <summary>The task scheduler used (UI checks can swap in a stand-in).</summary>
    public Core.Automation.ITaskScheduler Scheduler { get; set; } = new Core.Automation.SchtasksScheduler();

    private static readonly (int Mb, string Label)[] FolderAlerts = { (0, "Off"), (1024, "1 GB"), (2048, "2 GB"), (5120, "5 GB"), (10240, "10 GB") };
    private static readonly (int Mb, string Label)[] DriveAlerts = { (0, "Off"), (5120, "5 GB"), (10240, "10 GB"), (20480, "20 GB"), (51200, "50 GB") };

    private void LoadSchedule()
    {
        var s = AppSettings.Current;
        var drives = DriveInfo.GetDrives().Where(d => { try { return d.IsReady && d.DriveType == DriveType.Fixed; } catch { return false; } })
            .Select(d => d.RootDirectory.FullName).ToList();
        if (!drives.Contains(s.ScheduleRoot, StringComparer.OrdinalIgnoreCase)) drives.Add(s.ScheduleRoot);
        ScheduleRootBox.ItemsSource = drives;
        ScheduleRootBox.SelectedItem = drives.First(d => string.Equals(d, s.ScheduleRoot, StringComparison.OrdinalIgnoreCase));
        var freq = new[] { new Choice<string>("Daily", Loc.T("Every day")), new Choice<string>("Weekly", Loc.T("Every Sunday")) };
        ScheduleFrequencyBox.ItemsSource = freq;
        ScheduleFrequencyBox.SelectedItem = freq.First(f => f.Value == s.ScheduleFrequency);
        ScheduleTimeBox.Text = s.ScheduleTime;
        var keep = new[] { 5, 10, 20, 50 }.Union(new[] { s.SnapshotsToKeep }).OrderBy(k => k).Select(k => new Choice<int>(k, Loc.F("{0} snapshots", k))).ToList();
        KeepBox.ItemsSource = keep;
        KeepBox.SelectedItem = keep.First(k => k.Value == s.SnapshotsToKeep);
        Choice<int> Pick(IEnumerable<(int Mb, string Label)> options, int value, out List<Choice<int>> list)
        {
            list = options.Select(o => new Choice<int>(o.Mb, Loc.T(o.Label))).ToList();
            if (list.All(c => c.Value != value)) list.Add(new Choice<int>(value, Format.Bytes(value * 1024L * 1024)));
            return list.First(c => c.Value == value);
        }
        var fa = Pick(FolderAlerts, s.AlertFolderGrowthMB, out var faList);
        FolderAlertBox.ItemsSource = faList;
        FolderAlertBox.SelectedItem = fa;
        var da = Pick(DriveAlerts, s.AlertDriveGrowthMB, out var daList);
        DriveAlertBox.ItemsSource = daList;
        DriveAlertBox.SelectedItem = da;
        ScheduleOn.IsChecked = s.ScheduleEnabled;
        UpdateScheduleStatus();
    }

    private void UpdateScheduleStatus()
    {
        var s = AppSettings.Current;
        ScheduleOptions.IsEnabled = FolderAlertBox.IsEnabled = DriveAlertBox.IsEnabled = s.ScheduleEnabled;
        RunNowButton.IsEnabled = s.ScheduleEnabled;
        var last = Core.Automation.ScheduledSnapshotRunner.Log().FirstOrDefault();
        var lastText = last == null ? Loc.T("No scheduled run yet.")
            : Loc.F("Last run {0}: {1}", last.StartedUtc.ToLocalTime().ToString("g"), Loc.T(last.Detail));
        ScheduleStatus.Text = s.ScheduleEnabled
            ? Loc.F(s.ScheduleFrequency == "Daily" ? "On: every day at {0} for {1}." : "On: every Sunday at {0} for {1}.", s.ScheduleTime, s.ScheduleRoot) + " " + lastText
            : Loc.T("Off. No task is scheduled and no scheduled scan will run.") + (last != null ? " " + lastText : "");
    }

    private void ApplySchedule(string savedMessage)
    {
        var exe = Environment.ProcessPath ?? "";
        var (ok, message) = Core.Automation.SnapshotSchedule.Apply(AppSettings.Current, Scheduler, exe);
        if (!ok)
        {
            // Keep the setting truthful: if Windows refused, the schedule is not on.
            if (AppSettings.Current.ScheduleEnabled)
            {
                AppSettings.Current.ScheduleEnabled = false;
                _loading = true;
                ScheduleOn.IsChecked = false;
                _loading = false;
            }
            Save(Loc.F("Windows did not accept the schedule: {0}", message));
        }
        else Save(savedMessage);
        UpdateScheduleStatus();
    }

    private void ScheduleOn_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.ScheduleEnabled = ScheduleOn.IsChecked == true;
        ApplySchedule(Loc.T(AppSettings.Current.ScheduleEnabled
            ? "Scheduled snapshots are on."
            : "Scheduled snapshots are off; the Windows task was removed."));
    }

    private void ScheduleOption_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ScheduleRootBox.SelectedItem == null) return;
        var s = AppSettings.Current;
        s.ScheduleRoot = (string)ScheduleRootBox.SelectedItem;
        s.ScheduleFrequency = (ScheduleFrequencyBox.SelectedItem as Choice<string>)?.Value ?? s.ScheduleFrequency;
        s.SnapshotsToKeep = (KeepBox.SelectedItem as Choice<int>)?.Value ?? s.SnapshotsToKeep;
        s.AlertFolderGrowthMB = (FolderAlertBox.SelectedItem as Choice<int>)?.Value ?? s.AlertFolderGrowthMB;
        s.AlertDriveGrowthMB = (DriveAlertBox.SelectedItem as Choice<int>)?.Value ?? s.AlertDriveGrowthMB;
        if (s.ScheduleEnabled && (sender == ScheduleFrequencyBox)) ApplySchedule(Loc.T("Schedule updated."));
        else { Save(Loc.T("Settings saved.")); UpdateScheduleStatus(); }
    }

    private void ScheduleTime_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (!TimeOnly.TryParseExact(ScheduleTimeBox.Text.Trim(), "H:mm", out var t))
        {
            ScheduleTimeBox.Text = AppSettings.Current.ScheduleTime;
            MainWindow.Shell?.SetStatus(Loc.T("Enter the time as hours and minutes, for example 12:30."));
            return;
        }
        var value = t.ToString("HH:mm");
        ScheduleTimeBox.Text = value;
        if (value == AppSettings.Current.ScheduleTime) return;
        AppSettings.Current.ScheduleTime = value;
        if (AppSettings.Current.ScheduleEnabled) ApplySchedule(Loc.T("Schedule updated."));
        else Save(Loc.T("Settings saved."));
    }

    private async void RunNowButton_Click(object sender, RoutedEventArgs e)
    {
        RunNowButton.IsEnabled = false;
        ScheduleStatus.Text = Loc.F("Taking a read-only snapshot of {0}…", AppSettings.Current.ScheduleRoot);
        MainWindow.Shell?.SetStatus(ScheduleStatus.Text);
        var settings = AppSettings.Current;
        var r = await Task.Run(() => Core.Automation.ScheduledSnapshotRunner.Run(settings, CancellationToken.None));
        UpdateScheduleStatus();
        MainWindow.Shell?.SetStatus(Loc.T(r.Detail) + (r.Alerts > 0 ? " " + Loc.F("{0} new alerts on the Dashboard.", r.Alerts) : ""));
        MainWindow.Shell?.HistoryChanged();
    }

    private void ApplyRetentionButton_Click(object sender, RoutedEventArgs e)
    {
        int removed = Core.Storage.SnapshotStore.ApplyRetention(AppSettings.Current.SnapshotsToKeep);
        MainWindow.Shell?.SetStatus(Loc.F("{0:N0} old snapshots deleted; the newest {1} of each location are kept.", removed, AppSettings.Current.SnapshotsToKeep));
    }

    private void Diagnostics_Click(object sender, RoutedEventArgs e) =>
        new DiagnosticWindow { Owner = Window.GetWindow(this) }.ShowDialog();
}
