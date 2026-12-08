using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

/// <summary>Read-only list of the current user's Store/MSIX packages.</summary>
public partial class StoreAppsPanel : UserControl
{
    private List<StoreApp> _apps = new();
    private ICollectionView? _view;
    private bool _loading;

    public StoreAppsPanel()
    {
        InitializeComponent();
        UiText.Translate(this);
        GridLook.Apply(StoreGrid);
    }

    public bool IsListLoaded { get; private set; }
    public int Count => _apps.Count;

    public async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        StoreRefreshButton.IsEnabled = false;
        StoreCountText.Text = Loc.T("Reading Store apps…");
        bool all = ShowFrameworks.IsChecked == true;
        try
        {
            _apps = await Task.Run(() => StorePackagesProvider.GetPackages(all));
            _view = CollectionViewSource.GetDefaultView(_apps);
            _view.Filter = o =>
            {
                var q = StoreSearchBox.Text.Trim();
                var a = (StoreApp)o;
                return q.Length == 0 || a.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase) || a.Publisher.Contains(q, StringComparison.CurrentCultureIgnoreCase);
            };
            StoreGrid.ItemsSource = _view;
            IsListLoaded = true;
            UpdateCount();
            MainWindow.Shell?.SetStatus(Loc.F("Found {0} for you.", Format.Count(_apps.Count, "Store app")));
        }
        catch (Exception ex)
        {
            StoreCountText.Text = Loc.T("Could not read the Store app list.");
            MainWindow.Shell?.SetStatus(Loc.F("Could not read the Store app list: {0}", ex.Message));
        }
        finally
        {
            _loading = false;
            StoreRefreshButton.IsEnabled = true;
        }
    }

    private void UpdateCount()
    {
        if (_view == null) return;
        int shown = _view.Cast<object>().Count();
        StoreCountText.Text = shown == _apps.Count ? Format.Count(_apps.Count, "app") : Loc.F("{0:N0} of {1:N0} apps", shown, _apps.Count);
    }

    private void StoreSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        StoreSearchHint.Visibility = StoreSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _view?.Refresh();
        UpdateCount();
    }

    private void ShowFrameworks_Changed(object sender, RoutedEventArgs e) { if (IsListLoaded) _ = LoadAsync(); }

    private void StoreRefreshButton_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void StoreGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StoreGrid.SelectedItem is not StoreApp a)
        {
            StoreNoSelection.Visibility = Visibility.Visible;
            StoreSelection.Visibility = Visibility.Collapsed;
            return;
        }
        StoreNoSelection.Visibility = Visibility.Collapsed;
        StoreSelection.Visibility = Visibility.Visible;
        StoreSelName.Text = $"{a.DisplayName}  ·  {a.Version}";
        StoreSelPackage.Text = a.FullName;
        StoreSelDetail.Text = Loc.F("Publisher: {0}   ·   Source: {1}   ·   Installed for: {2}   ·   {3}", a.Publisher.Length > 0 ? a.Publisher : "—", a.SourceText, a.ScopeText, a.KindText);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
}
