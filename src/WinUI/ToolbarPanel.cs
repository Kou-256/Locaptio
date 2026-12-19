using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Locaptio.WinUI;
public sealed class ToolbarPanel : Panel
{
    /// <summary>Items the user hid; kept apart from Visibility, which the app also sets by state.</summary>
    public HashSet<UIElement> Hidden { get; } = new();
    private bool Shown(UIElement child) => child.Visibility == Visibility.Visible && !Hidden.Contains(child);
    // Opt in for equally sized groups. Labels never change the number of columns.
    internal int Columns { get; init; }
    internal double CellMinimum { get; init; } = 132;
    private Size Uniform(double width, bool arrange)
    {
        var columns = width >= Columns * (CellMinimum + 8) - 8 ? Columns :
            width >= CellMinimum * 2 + 8 ? 2 : 1;
        double cell = Math.Max(0, (width - 8 * (columns - 1)) / columns);
        int i = 0;
        foreach (var child in Children.Where(Shown))
        {
            if (arrange) child.Arrange(new Rect((i % columns) * (cell + 8), (i / columns) * 42, cell, 36));
            else child.Measure(new Size(cell, 36));
            i++;
        }
        return new Size(width, Math.Max(0, ((i + columns - 1) / columns) * 42 - 6));
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Columns > 0 && double.IsFinite(availableSize.Width)) return Uniform(availableSize.Width, false);
        double x = 0, y = 0, row = 0, width = 0;
        foreach (var child in Children.Where(Shown))
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > availableSize.Width) { width = Math.Max(width, x - 8); y += row + 6; x = row = 0; }
            x += size.Width + 8; row = Math.Max(row, size.Height);
        }
        return new Size(Math.Max(width, Math.Max(0, x - 8)), y + row);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0, y = 0, row = 0;
        foreach (var child in Children.Where(c => !Shown(c))) child.Arrange(new Rect(0, 0, 0, 0));
        if (Columns > 0) { Uniform(finalSize.Width, true); return finalSize; }
        foreach (var child in Children.Where(Shown))
        {
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > finalSize.Width) { y += row + 6; x = row = 0; }
            child.Arrange(new Rect(x, y, size.Width, size.Height)); x += size.Width + 8; row = Math.Max(row, size.Height);
        }
        return finalSize;
    }
}
