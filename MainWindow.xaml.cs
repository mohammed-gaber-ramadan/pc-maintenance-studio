using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Ui;
using PcMaintenanceStudio.Views;

namespace PcMaintenanceStudio;

public partial class MainWindow : Window
{
    public static MainWindow? Shell { get; private set; }

    private readonly DashboardView _dashboard = new();
    private readonly StorageView _storage = new();
    private readonly CleanupView _cleanup = new();
    private readonly AppsView _apps = new();
    private readonly HistoryView _history = new();
    private readonly SettingsView _settings = new();
    private readonly HelpView _help = new();
    private readonly string? _screenshotPath;
    private int _frames;
    private DateTime _shotStarted;

    public MainWindow(string? screenshotPath)
    {
        Shell = this;
        _screenshotPath = screenshotPath;
        InitializeComponent();
        FlowDirection = Loc.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Loc.IsArabic ? "ar-EG" : "en-US");
        // Keep 0-9 digits: versions, sizes, dates and paths stay readable and match Windows.
        NumberSubstitution.SetSubstitution(this, NumberSubstitutionMethod.European);
        Application.Current.Resources["DataTextAlignment"] = Loc.IsArabic ? TextAlignment.Right : TextAlignment.Left;
        UiText.Translate(this);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = Loc.F("Version {0}", version?.ToString(3));
        if (AppPaths.IsAdministrator())
        {
            PrivilegeText.Text = Loc.T("Running as administrator");
            PrivilegeGlyph.Text = "";
        }
        else
        {
            PrivilegeText.Text = Loc.T("Standard user · asks when needed");
        }

        if (_screenshotPath != null)
        {
            // Check mode: open without taking focus and behind other windows; keep drawing.
            ShowActivated = false;
            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                SetWindowPos(hwnd, new IntPtr(1) /* HWND_BOTTOM */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE|NOMOVE|NOACTIVATE */);
            };
            Loaded += (_, _) =>
            {
                _shotStarted = DateTime.UtcNow;
                CompositionTarget.Rendering += OnRenderingForShot;
            };
        }

        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += async (_, _) => await RecoverInterruptedAsync();
        Nav.SelectedIndex = 0;
    }

    /// <summary>
    /// Reports cleanups that stopped before finishing (the app closed, crashed or Windows restarted) as History entries.
    /// Recovery never repeats or continues a removal.
    /// </summary>
    public async Task RecoverInterruptedAsync()
    {
        List<Core.Plans.InterruptedSession> sessions;
        try { sessions = await Task.Run(() => Core.Plans.JournalRecovery.Recover()); }
        catch { return; }
        if (sessions.Count == 0) return;
        var lines = new List<string>();
        foreach (var s in sessions)
        {
            var entry = HistoryEntry.From("Cleanup", Loc.F("Interrupted cleanup: {0}", s.Header.Title), s.Report);
            entry.Time = s.Header.StartedUtc.ToLocalTime();
            HistoryStore.Add(entry);
            lines.Add(Loc.F("The cleanup started {0} was interrupted: {1:N0} items finished, {2:N0} were in progress and were checked again now, {3:N0} were not started.",
                entry.Time.ToString("g"), s.Confirmed, s.Unfinished, s.NeverStarted));
        }
        HistoryChanged();
        SetStatus(lines[0]);
        if (_screenshotPath == null)
            Dialog.Info(this, string.Join("\n\n", lines) + "\n\n" + Loc.T("Nothing was repeated. Each item's real state is in History; scan again to clean what was not processed."),
                Loc.T("A cleanup was interrupted"), MessageBoxImage.Warning);
    }

    public void Navigate(string page)
    {
        foreach (ListBoxItem item in Nav.Items)
            if ((string)item.Tag == page) { Nav.SelectedItem = item; break; }
    }

    public void NavigateAndScan()
    {
        Navigate("cleanup");
        _cleanup.StartScanFromDashboard();
    }

    /// <summary>From a Storage finding: open Disk Cleanup with that category selected for review.</summary>
    public void ReviewCleanupCategory(string categoryId)
    {
        Navigate("cleanup");
        _cleanup.FocusCategory(categoryId);
    }

    public void ShowAppsTab(string tab)
    {
        Navigate("apps");
        _apps.ShowTab(tab switch { "store" => 1, "updates" => 2, _ => 0 });
        if (tab == "updates") _ = _apps.Updates.CheckAsync();
    }

    public void ShowStorageComparison(string olderId, string newerId)
    {
        Navigate("storage");
        _storage.CompareIds(olderId, newerId);
    }

    public void CompareStorageSnapshots()
    {
        Navigate("storage");
        _storage.CompareLatest();
    }

    public void ScanStorage(string path)
    {
        Navigate("storage");
        _storage.StartScan(path);
    }

    public void SetStatus(string text)
    {
        StatusText.Text = text;
        var peer = UIElementAutomationPeer.FromElement(StatusText) ?? UIElementAutomationPeer.CreatePeerForElement(StatusText);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    public void HistoryChanged()
    {
        _history.Reload();
        _dashboard.Refresh();
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is not ListBoxItem item) return;
        UserControl view = (string)item.Tag switch
        {
            "storage" => _storage,
            "cleanup" => _cleanup,
            "apps" => _apps,
            "history" => _history,
            "settings" => _settings,
            "help" => _help,
            _ => _dashboard,
        };
        Host.Content = view;
        if (view == _apps) _apps.EnsureLoaded();
        if (view == _history) _history.Reload();
        if (view == _dashboard) _dashboard.Refresh();
        if (view == _cleanup) _cleanup.Opened();
        if (view == _settings) _settings.Load();
        if (view == _storage) _storage.Opened();
    }

    /// <summary>True while a scan, cleanup, uninstall or leftover removal is running.</summary>
    public bool IsBusy => _cleanup.IsBusy || _apps.IsBusy || _storage.IsBusy;

    /// <summary>Settings that apply without reopening the window.</summary>
    public void SettingsChanged() => _cleanup.ApplySettings();

    public void OpenHelp(string? topic = null)
    {
        Navigate("help");
        if (topic != null) _help.Show(topic);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            Navigate("help");
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        int index = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 0, Key.D2 or Key.NumPad2 => 1, Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3, Key.D5 or Key.NumPad5 => 4, Key.D6 or Key.NumPad6 => 5,
            Key.D7 or Key.NumPad7 => 6, _ => -1,
        };
        if (index < 0) return;
        Nav.SelectedIndex = index;
        (Nav.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem)?.Focus();
        e.Handled = true;
    }

    private void OnRenderingForShot(object? sender, EventArgs e)
    {
        _frames++;
        bool pageReady = Host.Content == _dashboard ? _dashboard.IsReady
            : Host.Content == _cleanup ? !_cleanup.IsBusy
            : Host.Content == _apps ? _apps.IsReady
            : Host.Content == _storage ? _storage.IsReady
            : true;
        bool ready = pageReady || DateTime.UtcNow - _shotStarted > TimeSpan.FromSeconds(60);
        if (_frames < 120 || !ready) return;
        CompositionTarget.Rendering -= OnRenderingForShot;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(Root);
            int w = (int)Math.Ceiling(Root.ActualWidth * dpi.DpiScaleX);
            int h = (int)Math.Ceiling(Root.ActualHeight * dpi.DpiScaleY);
            var bmp = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bmp.Render(Root);
            var enc = new PngBitmapEncoder();
            // A right-to-left window is mirrored by Windows itself; mirror the picture the same way.
            BitmapSource picture = FlowDirection == FlowDirection.RightToLeft
                ? new TransformedBitmap(bmp, new ScaleTransform(-1, 1))
                : bmp;
            enc.Frames.Add(BitmapFrame.Create(picture));
            var dir = Path.GetDirectoryName(_screenshotPath!);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using var fs = File.Create(_screenshotPath!);
            enc.Save(fs);
        }
        finally
        {
            Application.Current.Shutdown(0);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}
