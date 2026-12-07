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
}
