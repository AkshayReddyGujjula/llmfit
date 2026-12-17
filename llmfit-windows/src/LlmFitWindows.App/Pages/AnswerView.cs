using LlmFitWindows.Core.ViewState;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages;

/// <summary>Brings what a pressed run button led to into view (Benchmark, Compare, Plan).</summary>
internal sealed class AnswerView(ScrollViewer scroller)
{
    /// <summary>Where the page stood after the first scroll of this press: elsewhere, the user has scrolled on since.</summary>
    private double? _left;

    /// <summary>A run button was pressed: the next <see cref="Show"/> may scroll from anywhere.</summary>
    public void Press() => _left = null;

    /// <summary>Scrolls after layout, without animation and only when <paramref name="target"/> is out of view
    /// (<see cref="AnswerScroll"/>), and not any more once the user has scrolled. The keyboard focus stays where it is.</summary>
    public void Show(FrameworkElement target) =>
        scroller.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!scroller.IsLoaded || !target.IsLoaded || target.Visibility != Visibility.Visible) return;
            scroller.UpdateLayout();
            if (AnswerScroll.UserScrolled(_left, scroller.VerticalOffset, scroller.ScrollableHeight)) return;
            _left = scroller.VerticalOffset;
            var top = target.TransformToVisual(scroller).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            if (AnswerScroll.Offset(scroller.VerticalOffset, scroller.ViewportHeight, top, target.ActualHeight) is not { } to) return;
            _left = Math.Min(to, scroller.ScrollableHeight);
            scroller.ChangeView(null, to, null, disableAnimation: true);
        });
}
