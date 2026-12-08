using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Storage;

namespace PcMaintenanceStudio.Ui;

public sealed record TreemapItem(string Label, long Size, object? Tag, bool IsPlaceholder = false);

/// <summary>
/// Draws a squarified treemap of one folder's contents. Click a block to open it. The list next to it offers
/// the same items for keyboard and screen-reader users. Always laid out left-to-right (text is drawn upright).
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x14, 0x8F, 0x86), Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0x7C, 0x3A, 0xED),
        Color.FromRgb(0xC2, 0x41, 0x0C), Color.FromRgb(0x0E, 0x74, 0x90), Color.FromRgb(0xB4, 0x53, 0x09),
        Color.FromRgb(0x4D, 0x7C, 0x0F), Color.FromRgb(0xBE, 0x18, 0x5D),
    };

    private IReadOnlyList<TreemapItem> _items = Array.Empty<TreemapItem>();
    private List<(TreemapItem Item, TreemapRect Rect)> _layout = new();
    private TreemapItem? _hover;
    private TreemapItem? _highlight;
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    public TreemapControl()
    {
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 250);
        Cursor = Cursors.Hand;
    }

    public event EventHandler<TreemapItem>? ItemActivated;

    public void SetItems(IReadOnlyList<TreemapItem> items)
    {
        _items = items;
        _hover = null;
        Relayout();
    }

    public void Highlight(object? tag)
    {
        _highlight = _items.FirstOrDefault(i => ReferenceEquals(i.Tag, tag));
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Relayout();
    }

    private void Relayout()
    {
        _layout = TreemapLayout.Layout(_items.Select(i => (i, i.Size)), new TreemapRect(0, 0, ActualWidth, ActualHeight));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), 1);
        var focus = new Pen(Brushes.White, 2.5);
        int index = 0;
        foreach (var (item, r) in _layout)
        {
            var rect = new Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));
            var color = item.IsPlaceholder ? Color.FromRgb(0x6B, 0x72, 0x80) : Palette[index++ % Palette.Length];
            if (ReferenceEquals(item, _hover)) color = Lighten(color, 0.18);
            dc.DrawRectangle(new SolidColorBrush(color), outline, rect);
            if (ReferenceEquals(item, _highlight) && rect.Width > 6 && rect.Height > 6)
                dc.DrawRectangle(null, focus, new Rect(rect.X + 1.5, rect.Y + 1.5, rect.Width - 3, rect.Height - 3));
            if (rect.Width < 46 || rect.Height < 22) continue;
            var name = Text(item.Label, 12.5, FontWeights.SemiBold, dpi, rect.Width - 10);
            dc.DrawText(name, new Point(rect.X + 6, rect.Y + 4));
            if (rect.Height >= 40)
                dc.DrawText(Text(Format.Bytes(item.Size), 11.5, FontWeights.Normal, dpi, rect.Width - 10), new Point(rect.X + 6, rect.Y + 22));
        }
    }

    private static FormattedText Text(string s, double size, FontWeight weight, double dpi, double maxWidth)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, dpi)
        {
            MaxTextWidth = Math.Max(1, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
        return ft;
    }

    private static Color Lighten(Color c, double f) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * f), (byte)(c.G + (255 - c.G) * f), (byte)(c.B + (255 - c.B) * f));

    private TreemapItem? HitTest(Point p) => _layout.FirstOrDefault(l => l.Rect.Contains(p.X, p.Y)).Item;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitTest(e.GetPosition(this));
        if (ReferenceEquals(hit, _hover)) return;
        _hover = hit;
        InvalidateVisual();
        if (hit == null) { _tip.IsOpen = false; return; }
        long total = Math.Max(1, _items.Sum(i => i.Size));
        _tip.Content = $"{hit.Label}\n{Format.Bytes(hit.Size)} · {hit.Size * 100.0 / total:0.#}%";
        _tip.IsOpen = false;
        _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = HitTest(e.GetPosition(this));
        if (hit != null) ItemActivated?.Invoke(this, hit);
    }
}
