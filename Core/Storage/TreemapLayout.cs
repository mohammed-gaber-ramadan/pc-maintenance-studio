namespace PcMaintenanceStudio.Core.Storage;

public readonly record struct TreemapRect(double X, double Y, double Width, double Height)
{
    public double Area => Width * Height;
    public bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

/// <summary>Squarified treemap layout (Bruls, Huizing, van Wijk): areas proportional to size, rectangles kept close to square.</summary>
public static class TreemapLayout
{
    public static List<(T Item, TreemapRect Rect)> Layout<T>(IEnumerable<(T Item, long Size)> items, TreemapRect bounds)
    {
        var result = new List<(T, TreemapRect)>();
        var list = items.Where(i => i.Size > 0).OrderByDescending(i => i.Size).ToList();
        double total = list.Sum(i => (double)i.Size);
        if (list.Count == 0 || total <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return result;
        double scale = bounds.Area / total;
        var areas = list.Select(i => (i.Item, Area: i.Size * scale)).ToList();
        Squarify(areas, 0, bounds, result);
        return result;
    }

    private static void Squarify<T>(List<(T Item, double Area)> items, int start, TreemapRect r, List<(T, TreemapRect)> output)
    {
        while (start < items.Count)
        {
            double side = Math.Min(r.Width, r.Height);
            if (side <= 0) return;
            int end = start + 1;
            double rowArea = items[start].Area;
            double best = Worst(items, start, end, rowArea, side);
            while (end < items.Count)
            {
                double nextArea = rowArea + items[end].Area;
                double w = Worst(items, start, end + 1, nextArea, side);
                if (w > best) break;
                best = w; rowArea = nextArea; end++;
            }
            r = PlaceRow(items, start, end, rowArea, r, output);
            start = end;
        }
    }

    private static double Worst<T>(List<(T Item, double Area)> items, int start, int end, double rowArea, double side)
    {
        double max = 0, min = double.MaxValue;
        for (int i = start; i < end; i++) { max = Math.Max(max, items[i].Area); min = Math.Min(min, items[i].Area); }
        double s2 = side * side, r2 = rowArea * rowArea;
        return Math.Max(s2 * max / r2, r2 / (s2 * min));
    }

    private static TreemapRect PlaceRow<T>(List<(T Item, double Area)> items, int start, int end, double rowArea, TreemapRect r, List<(T, TreemapRect)> output)
    {
        if (r.Width >= r.Height)
        {
            // Lay the row as a column on the left.
            double w = rowArea / r.Height, y = r.Y;
            for (int i = start; i < end; i++)
            {
                double h = items[i].Area / w;
                output.Add((items[i].Item, new TreemapRect(r.X, y, w, h)));
                y += h;
            }
            return new TreemapRect(r.X + w, r.Y, Math.Max(0, r.Width - w), r.Height);
        }
        else
        {
            double h = rowArea / r.Width, x = r.X;
            for (int i = start; i < end; i++)
            {
                double w = items[i].Area / h;
                output.Add((items[i].Item, new TreemapRect(x, r.Y, w, h)));
                x += w;
            }
            return new TreemapRect(r.X, r.Y + h, r.Width, Math.Max(0, r.Height - h));
        }
    }
}
