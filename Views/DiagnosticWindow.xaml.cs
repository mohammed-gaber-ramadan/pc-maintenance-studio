using System.Windows;
using Microsoft.Win32;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Automation;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

/// <summary>Shows the redacted diagnostic report and saves it only where the person chooses.</summary>
public partial class DiagnosticWindow : Window
{
    public DiagnosticWindow()
    {
        InitializeComponent();
        FlowDirection = Loc.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        UiText.Translate(this);
        Title = Loc.T("Diagnostic report");
        Preview.Text = DiagnosticReport.Text(DiagnosticReport.Build());
    }

    public string ReportText => Preview.Text;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Save the diagnostic report"), Filter = Loc.T("Text file") + " (*.txt)|*.txt",
            FileName = $"pc-maintenance-studio-diagnostics-{DateTime.Now:yyyy-MM-dd}.txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Preview.Text, new System.Text.UTF8Encoding(true));
            SavedText.Text = Loc.F("Saved: {0}", dialog.FileName);
        }
        catch (Exception ex) { SavedText.Text = Loc.F("Could not save: {0}", ex.Message); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
