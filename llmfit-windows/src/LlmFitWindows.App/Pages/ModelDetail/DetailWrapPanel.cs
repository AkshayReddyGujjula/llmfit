using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace LlmFitWindows.App.Pages.ModelDetail;

/// <summary>Simple horizontal wrap panel for chips and action buttons so nothing clips or overflows at 960 px.</summary>
public sealed partial class DetailWrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 8;
    public double VerticalSpacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxW = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
        double lineW = 0, lineH = 0, totalW = 0, totalH = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new Size(maxW, double.PositiveInfinity));
            var sz = child.DesiredSize;
            var need = lineW > 0 ? HorizontalSpacing + sz.Width : sz.Width;

            if (lineW > 0 && lineW + need > maxW)
            {
                totalW = Math.Max(totalW, lineW);
                totalH += lineH + VerticalSpacing;
                lineW = sz.Width;
                lineH = sz.Height;
            }
            else
            {
                lineW += need;
                lineH = Math.Max(lineH, sz.Height);
            }
        }

        totalW = Math.Max(totalW, lineW);
        totalH += lineH;
        return new Size(Math.Min(totalW, maxW), totalH);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var maxW = finalSize.Width;
        double x = 0, y = 0, lineH = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var sz = child.DesiredSize;
            var w = Math.Min(sz.Width, maxW);

            if (x > 0 && x + HorizontalSpacing + w > maxW)
            {
                x = 0;
                y += lineH + VerticalSpacing;
                lineH = 0;
            }

            if (x > 0) x += HorizontalSpacing;
            // "Bottom" puts a button level with the text boxes before it on the line, under their headings.
            var drop = child is FrameworkElement { VerticalAlignment: VerticalAlignment.Bottom } ? Math.Max(0, lineH - sz.Height) : 0;
            child.Arrange(new Rect(x, y + drop, w, sz.Height));
            x += w;
            lineH = Math.Max(lineH, sz.Height);
        }

        return new Size(finalSize.Width, y + lineH);
    }
}
