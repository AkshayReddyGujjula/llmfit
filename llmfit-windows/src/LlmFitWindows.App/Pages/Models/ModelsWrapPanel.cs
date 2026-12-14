using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>A simple wrapping panel for the Models pages (WinUI has none built in). With <see cref="MinItemWidth"/>
/// above 0 it lays items out in equal columns (as many as fit, each at least MinItemWidth wide) and every row is
/// as tall as its tallest item, so cards of different heights never clip or overlap. Otherwise items keep their
/// own width and wrap (chips).</summary>
public sealed partial class ModelsWrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 8;
    public double VerticalSpacing { get; set; } = 8;
    public double MinItemWidth { get; set; }
    /// <summary>Most columns in grid mode (0 = no limit).</summary>
    public int MaxColumns { get; set; }
    /// <summary>Grid mode: no more columns than items, so a lone card fills the row instead of leaving an empty column
    /// beside it.</summary>
    public bool FillWhenFew { get; set; }

    /// <summary>Grid mode: the width each of the current items gets in a panel <paramref name="panelWidth"/> wide.</summary>
    public double ItemWidthFor(double panelWidth) => Grid(panelWidth).Width;

    private double _wrapWidth = -1;

    private (int Cols, double Width) Grid(double available)
    {
        if (double.IsInfinity(available) || available <= 0) available = MinItemWidth * 3 + HorizontalSpacing * 2;
        var cols = Math.Max(1, (int)Math.Floor((available + HorizontalSpacing) / (MinItemWidth + HorizontalSpacing)));
        if (MaxColumns > 0) cols = Math.Min(cols, MaxColumns);
        if (FillWhenFew) cols = Math.Min(cols, Math.Max(1, Children.Count(c => c.Visibility == Visibility.Visible)));
        var width = Math.Max(0, (available - HorizontalSpacing * (cols - 1)) / cols);
        return (cols, width);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (MinItemWidth > 0)
        {
            var (cols, w) = Grid(availableSize.Width);
            double total = 0, row = 0;
            var i = 0;
            foreach (var c in Children)
            {
                c.Measure(new Size(w, double.PositiveInfinity));
                row = Math.Max(row, c.DesiredSize.Height);
                if (++i % cols == 0) { total += row + VerticalSpacing; row = 0; }
            }
            if (i % cols != 0) total += row; else if (i > 0) total -= VerticalSpacing;
            var width = double.IsInfinity(availableSize.Width) ? cols * w + (cols - 1) * HorizontalSpacing : availableSize.Width;
            return new Size(width, Math.Max(0, total));
        }

        _wrapWidth = availableSize.Width;
        double x = 0, y = 0, lineH = 0, maxW = 0;
        foreach (var c in Children)
        {
            c.Measure(availableSize);
            var d = c.DesiredSize;
            if (x > 0 && x + d.Width > availableSize.Width) { y += lineH + VerticalSpacing; x = 0; lineH = 0; }
            x += d.Width + HorizontalSpacing;
            lineH = Math.Max(lineH, d.Height);
            maxW = Math.Max(maxW, x - HorizontalSpacing);
        }
        return new Size(double.IsInfinity(availableSize.Width) ? maxW : Math.Min(maxW, availableSize.Width), y + lineH);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (MinItemWidth > 0)
        {
            var (cols, w) = Grid(finalSize.Width);
            var list = Children.ToList();
            double y = 0;
            for (var start = 0; start < list.Count; start += cols)
            {
                var rowItems = list.Skip(start).Take(cols).ToList();
                var h = rowItems.Max(c => c.DesiredSize.Height);
                for (var k = 0; k < rowItems.Count; k++)
                    rowItems[k].Arrange(new Rect(k * (w + HorizontalSpacing), y, w, h));
                y += h + VerticalSpacing;
            }
            return finalSize;
        }

        // Break lines exactly where the measure pass did (a final width a few pixels wider must not pull a chip up
        // a line, leaving the measured second line empty).
        var limit = Math.Min(finalSize.Width, _wrapWidth > 0 ? _wrapWidth : finalSize.Width);
        // Split into lines first, then place each item: an item that asks for VerticalAlignment Center sits in the
        // middle of its line; others stay at the
        // line's top, as before.
        var lines = new List<(List<UIElement> Items, double Height)>();
        double x = 0;
        var current = new List<UIElement>();
        double lineH = 0;
        foreach (var c in Children)
        {
            var d = c.DesiredSize;
            // 1 px of slack: a panel arranged at its own desired width can get a hair less after layout rounding, which
            // must not push its last item onto a line the measure pass never counted.
            if (x > 0 && x + d.Width > limit + 1) { lines.Add((current, lineH)); current = []; x = 0; lineH = 0; }
            current.Add(c);
            x += d.Width + HorizontalSpacing;
            lineH = Math.Max(lineH, d.Height);
        }
        if (current.Count > 0) lines.Add((current, lineH));
        double yy = 0;
        foreach (var (items, h) in lines)
        {
            double xx = 0;
            foreach (var c in items)
            {
                var d = c.DesiredSize;
                var top = c is FrameworkElement { VerticalAlignment: VerticalAlignment.Center } ? (h - d.Height) / 2 : 0;
                c.Arrange(new Rect(xx, yy + top, d.Width, d.Height));
                xx += d.Width + HorizontalSpacing;
            }
            yy += h + VerticalSpacing;
        }
        return finalSize;
    }
}
