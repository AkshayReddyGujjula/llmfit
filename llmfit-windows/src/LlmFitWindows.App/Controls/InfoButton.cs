using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace LlmFitWindows.App.Controls;

/// <summary>The explain button: a small (i) (Segoe Fluent Info, 16 px, secondary) in a
/// 28 x 28 button. Hover or keyboard focus shows <see cref="Text"/> in the built-in ToolTip; click, tap, Enter or Space
/// opens the same text in a Flyout (optional <see cref="Title"/> as its 15 px semibold heading; max 320 wide; Esc
/// closes and returns focus). A Button, so a page's AutomationId, focus ring and keyboard land on it. Its screen-reader
/// name is the Title, or "More information".</summary>
public sealed partial class InfoButton : Button
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(InfoButton), new PropertyMetadata("", (d, _) => ((InfoButton)d).Update()));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(InfoButton), new PropertyMetadata("", (d, _) => ((InfoButton)d).Update()));

    /// <summary>The explanation (from Core wording).</summary>
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Optional heading for the flyout; also the screen-reader name.</summary>
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    private readonly TextBlock _flyoutTitle;
    private readonly TextBlock _flyoutText;

    public InfoButton()
    {
        Style = (Style)Application.Current.Resources["InfoButtonStyle"];
        Content = new FontIcon { Glyph = "", FontSize = 16 };
        _flyoutTitle = new TextBlock
        {
            Style = (Style)Application.Current.Resources["AppBodyTextStyle"],
            FontWeight = FontWeights.SemiBold,
        };
        _flyoutText = new TextBlock { Style = (Style)Application.Current.Resources["AppBodySmallSecondaryTextStyle"] };
        Flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Bottom,
            Content = new StackPanel { Spacing = 8, MaxWidth = 288, Children = { _flyoutTitle, _flyoutText } },
        };
        Update();
    }

    private void Update()
    {
        var text = Text ?? "";
        var title = Title ?? "";
        _flyoutTitle.Text = title;
        _flyoutTitle.Visibility = string.IsNullOrWhiteSpace(title) ? Visibility.Collapsed : Visibility.Visible;
        _flyoutText.Text = text;
        ToolTipService.SetToolTip(this, string.IsNullOrWhiteSpace(text) ? null : text);
        AutomationProperties.SetName(this, string.IsNullOrWhiteSpace(title) ? "More information" : title);
        AutomationProperties.SetHelpText(this, text);
        Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible; // never a dead button
    }
}

/// <summary>Gives any element a built-in ToolTip from Core wording (one sentence; longer goes in an
/// <see cref="InfoButton"/>). Also sets the screen-reader help text, so the explanation is not hover-only.</summary>
public static class Explain
{
    /// <summary>Sets (or, with null/empty, clears) the element's tooltip and help text. Returns the element.</summary>
    public static T Tip<T>(T element, string? text) where T : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(element);
        var t = string.IsNullOrWhiteSpace(text) ? null : text;
        ToolTipService.SetToolTip(element, t);
        AutomationProperties.SetHelpText(element, t ?? "");
        return element;
    }
}
