using LlmFitWindows.Core.ViewState.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>The wide table's column headings, lined up with <see cref="ModelRow"/> (ModelColumns). The columns
/// llmfit can sort by are buttons: pressing one sorts by that llmfit key, pressing it again shows the order the
/// other way round (docs/tui.md: click a header to sort, click again to reverse).</summary>
public sealed partial class ModelTableHeader : Grid
{
    private readonly Dictionary<string, (Button Button, FontIcon Arrow)> _sortable = new(StringComparer.Ordinal);

    /// <summary>A sortable heading was pressed; the argument is llmfit's sort key.</summary>
    public event EventHandler<string>? SortRequested;

    public ModelTableHeader()
    {
        ColumnSpacing = ModelColumns.Spacing;
        Padding = new Thickness(ModelColumns.RowPadding, 0, ModelColumns.RowPadding, 0);
        ModelColumns.Apply(this);
        Add(Label("Fit"), 0);
        Add(Label("Model"), 1);
        Add(SortButton("score", "Score"), 2);
        Add(SortButton("tps", "tok/s"), 3);
        Add(Label("Mode"), 4);
        Add(SortButton("mem", "Mem %"), 5);
        Add(Label("Memory"), 6);
        Add(Label("Quant"), 7);
        Add(SortButton("ctx", "Context"), 8);
    }

    /// <summary>True when the heading for <paramref name="key"/> can sort now: in the catalogue only the keys
    /// <c>list --sort</c> honours (display.rs:53-84).</summary>
    public static bool CanSort(string key, bool catalogue) =>
        !catalogue || SortKey.CatalogueKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Marks the current sort key and direction. In the catalogue the headings for keys <c>list</c> cannot
    /// sort by are turned off.</summary>
    public void ShowSort(string key, bool reversed, bool catalogue = false)
    {
        foreach (var (k, (button, arrow)) in _sortable)
        {
            button.IsEnabled = CanSort(k, catalogue);
            ToolTipService.SetToolTip(button, button.IsEnabled
                ? $"Sort by {SortKey.Find(k).Label} (llmfit {(catalogue ? "list" : "fit")} --sort {k}). Press again to reverse."
                : $"llmfit list cannot sort by {SortKey.Find(k).Label}.");
            var on = button.IsEnabled && string.Equals(k, key, StringComparison.OrdinalIgnoreCase);
            arrow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            arrow.Glyph = reversed ? "" : "";
            var label = SortKey.Find(k).Label;
            AutomationProperties.SetName(button, on
                ? $"Sorted by {label}{(reversed ? ", ascending" : "")}. Press to {(reversed ? "show llmfit's order" : "reverse")}"
                : $"Sort by {label}");
        }
    }

    private void Add(FrameworkElement e, int col)
    {
        SetColumn(e, col);
        Children.Add(e);
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["AppCaptionTextStyle"],
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
    };

    private Button SortButton(string key, string text)
    {
        var arrow = new FontIcon { FontSize = 10, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(arrow, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        content.Children.Add(new TextBlock { Text = text, Style = (Style)Application.Current.Resources["AppCaptionTextStyle"], VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(arrow);
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(-4, 0, 0, 0),
            MinHeight = 0,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetAutomationId(b, "Models_SortBy_" + key);
        ToolTipService.SetToolTip(b, $"Sort by {SortKey.Find(key).Label} (llmfit fit --sort {key}). Press again to reverse.");
        b.Click += (_, _) => SortRequested?.Invoke(this, key);
        _sortable[key] = (b, arrow);
        return b;
    }
}
