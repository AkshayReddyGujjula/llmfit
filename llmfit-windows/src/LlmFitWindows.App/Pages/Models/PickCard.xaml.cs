using LlmFitWindows.App.Controls;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>One top pick (see PickCard.xaml).</summary>
public sealed partial class PickCard : UserControl
{
    private PickCardView? _view;
    private string? _command;
    private int _index;

    public PickCard()
    {
        InitializeComponent();
        SpeedInfo.Title = PlainWords.Speed.Term;
        SpeedInfo.Text = PlainWords.Speed.Text;
        if (HasVeryLargeText())
        {
            // The speed and the pill do not fit beside each other then: the pill goes below.
            Grid.SetRow(Pill, 1);
            Grid.SetColumn(Pill, 0);
            Grid.SetColumnSpan(Pill, 2);
            Pill.HorizontalAlignment = HorizontalAlignment.Left;
        }
    }

    /// <summary>Whether the text size in Windows (Settings, Accessibility) is above 150%.</summary>
    private static bool HasVeryLargeText()
    {
        try { return new Windows.UI.ViewManagement.UISettings().TextScaleFactor > 1.5; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    /// <summary>Shows <paramref name="row"/>, with the llama.cpp command llmfit printed for it, if any.</summary>
    internal void Set(ModelRowView row, string? llamaCppCommand, int index)
    {
        var v = PickCardView.From(row);
        _view = v;
        _command = string.IsNullOrWhiteSpace(llamaCppCommand) ? null : llamaCppCommand;
        _index = index;
        TitleText.Text = v.Title;
        SubText.Text = v.SubLine;
        Pill.Set(row);
        SpeedText.Text = v.Speed;
        BasisText.Text = v.SpeedBasis.Length == 0 ? "\u00A0" : v.SpeedBasis;
        MemoryText.Text = v.MemoryText;
        Bar.Visibility = v.HasBar ? Visibility.Visible : Visibility.Collapsed;
        if (v is { MemoryNeeded: { } need, MemoryAvailable: { } have })
        {
            BarFilled.Width = new GridLength(Math.Min(need, have), GridUnitType.Star);
            BarRest.Width = new GridLength(Math.Max(0, have - need), GridUnitType.Star);
        }

        AutomationProperties.SetAutomationId(OpenButton, "Models_Pick_" + index);
        AutomationProperties.SetName(OpenButton, v.AccessibleName);
        ToolTipService.SetToolTip(OpenButton, "Open " + row.Name);
        AutomationProperties.SetAutomationId(SpeedInfo, $"Models_Pick_{index}_SpeedInfo");
        AutomationProperties.SetAutomationId(DetailsToggle, $"Models_Pick_{index}_Details");
        AutomationProperties.SetName(DetailsToggle, "Details of " + v.Title);
        // The command was asked for (Pick options), so it shows at once.
        if (_command is not null) ShowDetails(true);
    }

    /// <summary>Opens or closes Details. The labelled values are built the first time they are opened.</summary>
    internal void ShowDetails(bool open)
    {
        if (open && DetailsPanel.Children.Count == 0 && _view is { } v) FillDetails(v);
        DetailsToggle.IsChecked = open;
        DetailsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        DetailsArrow.Glyph = open ? "" : "";
    }

    private void FillDetails(PickCardView v)
    {
        if (_command is not null)
        {
            DetailsPanel.Children.Add(new TextBlock { Text = "llama.cpp command", Style = Res("AppCaptionTextStyle") });
            DetailsPanel.Children.Add(new TextBlock
            {
                Text = _command,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Margin = new Thickness(0, 0, 0, 8),
            });
        }
        foreach (var f in v.Facts)
        {
            var row = new Grid { ColumnSpacing = 8, MinHeight = 28 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock { Text = f.Label, Style = Res("AppBodySmallSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center });
            if (f.Help is { } help)
            {
                var info = new InfoButton { Title = help.Term, Text = help.Text };
                AutomationProperties.SetAutomationId(info, $"Models_Pick_{_index}_Info_{f.Label.Replace(' ', '_')}");
                label.Children.Add(info);
            }
            var value = new TextBlock
            {
                Text = f.Value,
                Style = Res("AppBodySmallTextStyle"),
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(value, 1);
            row.Children.Add(label);
            row.Children.Add(value);
            DetailsPanel.Children.Add(row);
        }
    }

    private static Style Res(string key) => (Style)Application.Current.Resources[key];

    /// <summary>An empty card with grey shapes, about as tall as a card with a two line name.</summary>
    internal static Border Placeholder()
    {
        static Border Shape(double width, double height, double top)
        {
            var b = new Border { Style = Res("SkeletonShapeStyle"), Height = height, Margin = new Thickness(0, top, 0, 0) };
            if (width > 0)
            {
                b.Width = width;
                b.HorizontalAlignment = HorizontalAlignment.Left;
            }
            return b;
        }
        var card = new Border { Style = Res("CardBorderStyle"), MinHeight = PlaceholderHeight };
        card.Child = new StackPanel { Children = { Shape(220, 16, 4), Shape(120, 12, 12), Shape(100, 16, 52), Shape(0, 8, 46) } };
        AutomationProperties.SetAccessibilityView(card, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return card;
    }

    private const double PlaceholderHeight = 235;

    // ----- titles of the same size -----

    /// <summary>The type ramp's sizes a title may use, largest first, with their line heights.</summary>
    private static readonly (double Size, double Line)[] TitleSizes = [(20, 28), (15, 22), (14, 20), (12, 16)];

    /// <summary>Gives every card the largest title size at which no name needs more than two lines, and the same title
    /// height, so a row of cards lines up.</summary>
    internal static void LevelTitles(IReadOnlyList<PickCard> cards, double cardWidth)
    {
        // The card's border (1) and padding (4), and the button's padding (12), on both sides; 2 px for layout rounding.
        var width = cardWidth - 2 * (1 + 4 + 12) - 2;
        if (cards.Count == 0 || width <= 0) return;
        var probe = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        // Every height is measured, never taken from the line heights above: Windows' text size setting makes them larger.
        double Height(TextBlock t, string text)
        {
            t.Text = text;
            t.Measure(new Size(width, double.PositiveInfinity));
            return t.DesiredSize.Height;
        }
        var owner = new TextBlock { Style = Res("AppBodySmallSecondaryTextStyle") };
        var owners = cards.Select(c => Height(owner, c.SubText.Text)).ToList();
        foreach (var (size, line) in TitleSizes)
        {
            probe.FontSize = size;
            probe.LineHeight = line;
            var oneLine = Height(probe, "A");
            var titles = cards.Select(c => Height(probe, c.TitleText.Text)).ToList();
            if (titles.Max() > 2 * oneLine + 1 && size > TitleSizes[^1].Size) continue;
            var tallest = titles.Zip(owners, (title, below) => title + below).Max();
            foreach (var c in cards)
            {
                c.TitleText.FontSize = size;
                c.TitleText.LineHeight = line;
                c.TitleBox.MinHeight = tallest + c.TitleBox.Spacing;
            }
            return;
        }
    }

    // ----- input -----

    private void Open()
    {
        if (_view is { Row.Name: var name } && name != ModelRowView.Missing) AppPageBase.OpenModel(name);
    }

    private void OpenButton_Click(object sender, RoutedEventArgs e) => Open();

    private void DetailsToggle_Click(object sender, RoutedEventArgs e) => ShowDetails(DetailsToggle.IsChecked == true);

    /// <summary>A press on the card's face (not on one of its buttons, and not in the open Details, where text is read
    /// and selected) opens the model too.</summary>
    private void Card_Tapped(object sender, TappedRoutedEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null && !ReferenceEquals(d, Card); d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase || ReferenceEquals(d, DetailsPanel)) return;
        Open();
    }
}
