using LlmFitWindows.Core.ViewState;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages;

/// <summary>Brings what a pressed run button led to into view (Benchmark, Compare, Plan).</summary>
internal static class AnswerView
{
    /// <summary>Scrolls after layout, without animation and only when <paramref name="target"/> is out of view
    /// (<see cref="AnswerScroll"/>). The keyboard focus stays where it is.</summary>
    public static void Show(ScrollViewer scroller, FrameworkElement target) =>
        scroller.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!scroller.IsLoaded || !target.IsLoaded || target.Visibility != Visibility.Visible) return;
            scroller.UpdateLayout();
            var top = target.TransformToVisual(scroller).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            if (AnswerScroll.Offset(scroller.VerticalOffset, scroller.ViewportHeight, top, target.ActualHeight) is { } to)
                scroller.ChangeView(null, to, null, disableAnimation: true);
        });
}
