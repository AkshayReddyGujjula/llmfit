using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Pages;

/// <summary>Exactly one level-1 heading in every visible state. A page with an answer line keeps
/// its title at level 2 and the answer at level 1; whenever the answer is hidden (loading, empty, error), the title becomes the level-1 heading instead. Pages with no answer line set their title to level 1 in XAML.</summary>
internal static class PageHeadings
{
    /// <summary>Sets the title's level from whether the answer is on screen now: level 2 beside a shown answer, else 1.</summary>
    public static void Sync(UIElement title, UIElement? answer) =>
        SetAnswerShown(title, answer is not null && IsShown(answer));

    /// <summary>The same rule when the page already knows whether its answer is shown (an answer built in code).</summary>
    public static void SetAnswerShown(UIElement title, bool answerShown) =>
        AutomationProperties.SetHeadingLevel(title,
            answerShown ? AutomationHeadingLevel.Level2 : AutomationHeadingLevel.Level1);

    /// <summary>True when the element and every parent up to the page are visible (logical parent first, so it works
    /// before the page is loaded), and a text answer is not empty.</summary>
    public static bool IsShown(UIElement element)
    {
        if (element is TextBlock { Text.Length: 0 }) return false;
        for (DependencyObject? d = element; d is not null and not Page;
             d = (d as FrameworkElement)?.Parent ?? VisualTreeHelper.GetParent(d))
        {
            if (d is UIElement { Visibility: not Visibility.Visible }) return false;
        }
        return true;
    }
}
