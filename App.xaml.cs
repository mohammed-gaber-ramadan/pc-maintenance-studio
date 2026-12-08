using System.Windows;
using System.Windows.Threading;
using PcMaintenanceStudio.Core;

namespace PcMaintenanceStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var args = e.Args;
        // --data-dir <folder>: keep settings, history, snapshots and backups in another folder (tests and clean-machine checks).
        int dataDir = Array.IndexOf(args, "--data-dir");
        if (dataDir >= 0 && dataDir + 1 < args.Length) AppPaths.DataRoot = System.IO.Path.GetFullPath(args[dataDir + 1]);
        var settings = AppSettings.Load();
        Loc.SetLanguage(settings.Language);

        if (args.Length >= 3 && args[0] == Elevation.Argument)
        {
            // Elevated helper mode: no window, do the job, report, exit.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = Elevation.RunJobFile(args[1], args[2]);
            Shutdown(code);
            return;
        }

        if (Array.IndexOf(args, Core.Automation.SnapshotSchedule.Argument) >= 0)
        {
            // Scheduled read-only snapshot (started by Windows Task Scheduler): no window; does nothing if turned off.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var run = Core.Automation.ScheduledSnapshotRunner.Run(settings, CancellationToken.None);
            Shutdown(run.Result is "Failed" ? 1 : 0);
            return;
        }

        if (args.Length >= 2 && args[0] == "--self-test")
        {
            // Recovery self-test on disposable fixtures (used on clean test machines): no window, JSON result, exit code.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
            Shutdown(SelfTest.RunToFile(version, System.IO.Path.GetFullPath(args[1])));
            return;
        }

        string? screenshot = null, page = null, storageScan = null;
        bool scan = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--screenshot" && i + 1 < args.Length) screenshot = System.IO.Path.GetFullPath(args[++i]);
            else if (args[i] == "--page" && i + 1 < args.Length) page = args[++i];   // dashboard | cleanup | apps | history | settings | help
            else if (args[i] == "--scan") scan = true;                                // start a read-only cleanup scan
            else if (args[i] == "--scan-storage" && i + 1 < args.Length) storageScan = args[++i]; // open Storage and scan this drive or folder (read-only)
            else if (args[i] == "--lang" && i + 1 < args.Length) Loc.SetLanguage(args[++i]);          // en | ar, this run only
            else if (args[i] == "--theme" && i + 1 < args.Length) settings.Theme = args[++i] switch   // System | Light | Dark, this run only
            {
                "Light" or "light" => "Light", "Dark" or "dark" => "Dark", _ => "System",
            };
        }

        ApplyTheme(settings.Theme);
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
        var window = new MainWindow(screenshot);
        MainWindow = window;
        window.Show();
        int appsTab = Array.IndexOf(args, "--apps-tab");                                   // store | updates (updates also checks, read-only)
        if (appsTab >= 0 && appsTab + 1 < args.Length) window.ShowAppsTab(args[appsTab + 1]);
        else if (Array.IndexOf(args, "--storage-compare") >= 0) window.CompareStorageSnapshots();  // Storage > Growth with the two newest snapshots
        else if (storageScan != null) window.ScanStorage(System.IO.Path.GetFullPath(storageScan));
        else if (scan) window.NavigateAndScan();
        else if (page != null) window.Navigate(page);
    }

    /// <summary>System follows Windows; Light and Dark override it. Applies to open windows immediately.</summary>
    public static void ApplyTheme(string theme)
    {
#pragma warning disable WPF0001
        Current.ThemeMode = theme switch
        {
            "Light" => ThemeMode.Light,
            "Dark" => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
#pragma warning restore WPF0001
    }

    /// <summary>Reopens the main window so a new language and reading direction take effect everywhere.</summary>
    public static void ReopenMainWindow(string page)
    {
        var old = Current.MainWindow;
        var window = new MainWindow(null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        if (old != null)
        {
            window.Left = old.Left;
            window.Top = old.Top;
            window.Width = old.Width;
            window.Height = old.Height;
            window.WindowState = old.WindowState;
        }
        Current.MainWindow = window;
        window.Show();
        window.Navigate(page);
        old?.Close();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            File.AppendAllText(Path.Combine(AppPaths.DataRoot, "errors.log"), $"{DateTime.Now:u} {e.Exception}\n\n");
        }
        catch { }
        Ui.Dialog.Info(MainWindow!, Loc.F("Something went wrong: {0}", e.Exception.Message) + "\n\n" +
                       Loc.T("Nothing further was changed. Details were saved to errors.log in the app's data folder."),
            Loc.T("PC Maintenance Studio"), MessageBoxImage.Error);
        e.Handled = true;
    }
}
