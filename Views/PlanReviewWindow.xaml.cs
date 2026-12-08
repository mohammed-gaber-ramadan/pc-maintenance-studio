using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Core.Plans;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public sealed class PlanRow(PlanItem item, MaintenancePlan plan) : INotifyPropertyChanged
{
    public PlanItem Item { get; } = item;
    public string Category => Loc.T(plan.CategoryOf(Item).Name);
    public string Path => Item.IsRecycleBinEmptying ? Loc.T(Item.Path) : Item.Path;
    public long Size => Item.Size;
    public string SizeText => Format.Bytes(Item.Size);
    public bool Eligible => Item.Eligible;
    public string MethodText => Item.Eligible ? Loc.T(plan.MethodTextFor(Item)) : "—";
    public string RecoveryText => Item.Eligible ? Loc.T(plan.RecoveryFor(Item)) : "—";
    public string StatusText => !Item.Eligible
        ? Loc.T("Left alone: ") + Loc.T(Item.Why)
        : !Item.Included ? Loc.T("Kept (unticked)")
        : Loc.T("Will be cleaned") + (Item.Note.Length > 0 ? " · " + Loc.T(Item.Note) : "");

    public bool Included
    {
        get => Item.Included;
        set
        {
            if (!Item.Eligible || Item.Included == value) return;
            Item.Included = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Included)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        }
    }

    public override string ToString() => $"{Path}, {SizeText}, {StatusText}";
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Shows a cleanup plan item by item and asks for confirmation. Nothing is removed by this window.</summary>
public partial class PlanReviewWindow : Window
{
    private readonly MaintenancePlan _plan;
    private readonly List<PlanRow> _rows;
    private readonly ListCollectionView _view;

    public PlanReviewWindow(MaintenancePlan plan)
    {
        InitializeComponent();
        _plan = plan;
        FlowDirection = Loc.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Loc.IsArabic ? "ar-EG" : "en-US");
        NumberSubstitution.SetSubstitution(this, NumberSubstitutionMethod.European);
        UiText.Translate(this);
        Title = Loc.T("Review the cleanup plan");
        GridLook.Apply(ItemsGrid);
        _rows = plan.Items.Select(i => new PlanRow(i, plan)).ToList();
        _view = new ListCollectionView(_rows);
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PlanRow.Category)));
        ItemsGrid.ItemsSource = _view;
        ShowFilter.ItemsSource = new[]
        {
            new Choice<int>(0, Loc.T("All items in the plan")),
            new Choice<int>(1, Loc.T("Items that will be cleaned")),
            new Choice<int>(2, Loc.T("Items that will be left alone")),
        };
        ShowFilter.SelectedIndex = 0;
        bool isAdmin = AppPaths.IsAdministrator();
        AdminLine.Visibility = plan.Categories.Any(c => c.Category.RequiresAdmin) && !isAdmin ? Visibility.Visible : Visibility.Collapsed;
        PermanentAck.Content = Loc.T("I understand that items deleted permanently cannot be restored");
        UpdateSummary();
    }

    public bool Confirmed { get; private set; }

    private void UpdateSummary()
    {
        var run = _plan.ToExecute.ToList();
        int categories = run.Select(i => i.CategoryId).Distinct().Count();
        SummaryLine.Text = Loc.F("{0} in {1}, {2} in total.", Format.Count(run.Count, "item"), Format.Count(categories, "category", "categories"),
            Format.Bytes(run.Sum(i => i.Size)));
        EstimateLine.Text = Loc.F("Estimated space freed now: {0}. Moved to the Recycle Bin: {1} (freed only when the Recycle Bin is emptied).",
            Format.Bytes(_plan.EstimatedFreedNow), Format.Bytes(_plan.EstimatedRecycled));
        bool permanent = _plan.AnyPermanent;
        bool recycled = _plan.EstimatedRecycled > 0;
        RecoveryLine.Text = Loc.T(permanent && recycled
            ? "Recovery: items moved to the Recycle Bin can be restored from History or the Recycle Bin. Items deleted permanently cannot be restored."
            : permanent ? "Recovery: none. Items in this plan are deleted permanently and cannot be restored."
            : "Recovery: every item goes to the Recycle Bin and can be restored from History or the Recycle Bin.");
        RecoveryLine.Foreground = permanent ? (Brush)FindResource("SystemFillColorCautionBrush") : (Brush)FindResource("TextFillColorSecondaryBrush");
        NotEligibleLine.Text = _plan.NotEligibleCount > 0
            ? Loc.F("{0} found but not eligible now; they are listed with the reason and will not be touched.", Format.Count(_plan.NotEligibleCount, "item"))
            : Loc.T("Every item found is eligible.");
        PermanentAck.Visibility = permanent ? Visibility.Visible : Visibility.Collapsed;
        if (!permanent) PermanentAck.IsChecked = false;
        ConfirmButton.Content = permanent
            ? Loc.F("Delete {0} permanently…", Format.Bytes(run.Sum(i => i.Size)))
            : Loc.F("Clean {0}", Format.Bytes(run.Sum(i => i.Size)));
        ConfirmButton.IsEnabled = run.Count > 0 && (!permanent || PermanentAck.IsChecked == true);
        RowsNote.Text = Loc.F("{0} listed", Format.Count(_view.Count, "item"));
    }

    private void IncludeCheck_Click(object sender, RoutedEventArgs e) => UpdateSummary();
    private void PermanentAck_Changed(object sender, RoutedEventArgs e) => UpdateSummary();

    private void ShowFilter_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        int mode = (ShowFilter.SelectedItem as Choice<int>)?.Value ?? 0;
        _view.Filter = mode switch
        {
            1 => o => ((PlanRow)o).Item.Eligible && ((PlanRow)o).Item.Included,
            2 => o => !((PlanRow)o).Item.Eligible || !((PlanRow)o).Item.Included,
            _ => null,
        };
        if (RowsNote != null) UpdateSummary();
    }

    private void IncludeAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.Included = true;
        _view.Refresh();
        UpdateSummary();
    }

    private void IncludeNoneButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.Included = false;
        _view.Refresh();
        UpdateSummary();
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_plan.ToExecute.Any() || (_plan.AnyPermanent && PermanentAck.IsChecked != true)) return;
        Confirmed = true;
        DialogResult = true;
    }

    private void CancelPlanButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
