using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PcMaintenanceStudio.Core;

namespace PcMaintenanceStudio.Ui;

/// <summary>Translates the fixed text written in XAML (English) into the current language.</summary>
public static class UiText
{
    public static void Translate(DependencyObject root)
    {
        if (!Loc.IsArabic) return;
        Visit(root);
    }

    private static void Visit(object node)
    {
        if (node is not DependencyObject d) return;
        TranslateProperty(d, AutomationProperties.NameProperty);
        TranslateProperty(d, FrameworkElement.ToolTipProperty);
        switch (d)
        {
            case TextBlock tb: TranslateProperty(tb, TextBlock.TextProperty); break;
            case AccessText at: TranslateProperty(at, AccessText.TextProperty); break;
            case TextBox: break;
            case HeaderedContentControl hc:
                TranslateProperty(hc, HeaderedContentControl.HeaderProperty);
                TranslateProperty(hc, ContentControl.ContentProperty);
                break;
            case ContentControl cc: TranslateProperty(cc, ContentControl.ContentProperty); break;
        }
        if (d is DataGrid grid)
            foreach (var column in grid.Columns)
                if (column.Header is string h) column.Header = Loc.T(h);
        foreach (var child in LogicalTreeHelper.GetChildren(d)) Visit(child);
    }

    private static void TranslateProperty(DependencyObject d, DependencyProperty p)
    {
        if (BindingOperations.IsDataBound(d, p)) return;
        if (d.ReadLocalValue(p) is string s && s.Length > 0) d.SetValue(p, Loc.T(s));
    }
}

/// <summary>Message boxes that read right-to-left in Arabic.</summary>
public static class Dialog
{
    /// <summary>For automated UI checks only: answers confirmations and records messages instead of showing them.</summary>
    public static Func<string, bool>? AutoAnswer { get; set; }
    public static List<string> Shown { get; } = new();

    private static MessageBoxOptions Options => Loc.IsArabic ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : MessageBoxOptions.None;

    public static bool Confirm(DependencyObject owner, string text, string caption, bool warning = false) =>
        AutoAnswer != null ? AutoAnswer(text) : MessageBox.Show(Window.GetWindow(owner)!, text, caption, MessageBoxButton.YesNo,
            warning ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No, Options) == MessageBoxResult.Yes;

    public static void Info(DependencyObject owner, string text, string caption, MessageBoxImage icon = MessageBoxImage.Information)
    {
        if (AutoAnswer != null) { Shown.Add(text); return; }
        MessageBox.Show(Window.GetWindow(owner)!, text, caption, MessageBoxButton.OK, icon, MessageBoxResult.OK, Options);
    }
}

/// <summary>Shared behaviour for data grids: smooth pixel scrolling instead of jumping a whole row (or group) at a time.</summary>
public static class GridLook
{
    public static void Apply(params DataGrid[] grids)
    {
        foreach (var dg in grids)
        {
            VirtualizingPanel.SetScrollUnit(dg, ScrollUnit.Pixel);
            ScrollViewer.SetCanContentScroll(dg, true);
        }
    }
}