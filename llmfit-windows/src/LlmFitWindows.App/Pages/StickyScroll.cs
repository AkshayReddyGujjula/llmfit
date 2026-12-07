using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Pages;

/// <summary>Keeps an element in a page's ScrollViewer visible once it would scroll off the top ("sticky"), without
/// moving it out of the page's order (for example a table's column headings). The element is shifted down by a TranslateTransform so it sits at the top of the visible area, but
/// never below the bottom of <c>bounds</c> (the card or page it belongs to). Pure layout: no numbers are shown.</summary>
internal static class StickyScroll
{
    /// <summary>Places <paramref name="element"/>; call after every scroll (ViewChanged) and size change.</summary>
    public static void Update(ScrollViewer scroller, FrameworkElement? element, FrameworkElement? bounds, double gap = 0)
    {
        if (element is null || !element.IsLoaded || !scroller.IsLoaded) return;
        var shift = element.RenderTransform as TranslateTransform;
        if (shift is null)
        {
            shift = new TranslateTransform();
            element.RenderTransform = shift;
        }
        try
        {
            // Where the element would be without the shift, relative to the top of the visible area.
            var natural = element.TransformToVisual(scroller).TransformPoint(default).Y - shift.Y;
            var wanted = Math.Max(0, gap - natural);
            if (bounds is not null && bounds.IsLoaded)
            {
                var boundsBottom = bounds.TransformToVisual(scroller).TransformPoint(default).Y + bounds.ActualHeight;
                var room = boundsBottom - (natural + element.ActualHeight);
                wanted = Math.Min(wanted, Math.Max(0, room));
            }
            if (Math.Abs(shift.Y - wanted) > 0.1) shift.Y = wanted;
        }
        catch (ArgumentException)
        {
            // Not in the same tree any more (the table was just replaced); the next update places the new one.
        }
    }
}
