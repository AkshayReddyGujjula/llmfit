using System.Globalization;
using System.Text.Json;
using LlmFitWindows.App.Themes;
using LlmFitWindows.Core.ViewState.Compare;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static LlmFitWindows.App.Pages.Compare.PlanCompareUi;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// The Compare tables. The metric names stay in a first column. When the model columns do not all fit
/// beside them, the table shows as many as fit, with buttons above the headers to page to earlier or later models.
/// Presentation only: every model keeps its key (M1, M2, ...) and llmfit's text.
/// </summary>
public sealed partial class ComparePage
{
    /// <summary>Tool runs only: a state whose <c>data</c> holds <c>"comparePage": "last"</c> opens the tables on
    /// their last models, so the walk shows the label column beside the last model.</summary>
    private bool _showLastModels;

    private static bool ReadShowLastModels(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("comparePage", out var p) &&
        p.ValueKind == JsonValueKind.String && p.GetString() == "last";

    /// <summary>A table of llmfit's diff rows: the metric names, then the model columns that fit, with a pager
    /// above the headers when some do not fit.</summary>
    private FrameworkElement PagedTable(CompareViewState s, IReadOnlyList<CompareRow> rows, bool includeLinks, string name, string idPrefix)
    {
        var n = s.Columns.Count;
        var grid = new Grid { ColumnSpacing = CompareTableLayout.TableSpacing };
        AutomationProperties.SetName(grid, includeLinks ? "llmfit diff" : "More fields from llmfit diff");

        var caption = Text("", "AppCaptionTextStyle", wrap: false);
        caption.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(caption, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(caption, idPrefix + "PageText");
        var previous = PagerButton("", "Show earlier models", idPrefix + "PagePrevious");
        var next = PagerButton("", "Show later models", idPrefix + "PageNext");
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        pager.Children.Add(previous);
        pager.Children.Add(next);
        pager.Children.Add(caption);

        var host = Stack(8, pager, grid);
        AutomationProperties.SetName(host, name);

        var start = 0;
        var perPage = 1; // Grows on the first size change, so the first frame never sticks out of the card.
        var sized = false;
        var labelWidth = CompareTableLayout.LabelColumnWidth;
        var modelMinWidth = CompareTableLayout.ModelColumnWidth;

        void Render()
        {
            perPage = Math.Clamp(perPage, 1, Math.Max(1, n));
            start = Math.Clamp(start, 0, Math.Max(0, n - perPage));
            FillTable(grid, s, rows, includeLinks, start, Math.Min(perPage, n - start), labelWidth, modelMinWidth);
            var paged = perPage < n;
            pager.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
            caption.Text = string.Create(CultureInfo.InvariantCulture, $"Models M{start + 1} to M{start + perPage} of {n}");
            previous.IsEnabled = start > 0;
            next.IsEnabled = start + perPage < n;
        }

        host.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0) return;
            var k = CompareTableLayout.ModelsThatFit(e.NewSize.Width, n);
            // On a very narrow window the label column shrinks too, so the widths must be reapplied even when
            // the number of models shown does not change.
            var (newLabelWidth, newModelMinWidth) = CompareTableLayout.Columns(e.NewSize.Width);
            if (sized && k == perPage && newLabelWidth == labelWidth && newModelMinWidth == modelMinWidth) return;
            sized = true;
            perPage = k;
            labelWidth = newLabelWidth;
            modelMinWidth = newModelMinWidth;
            if (_showLastModels) start = n - k;
            Render();
        };
        previous.Click += (_, _) => { start -= perPage; Render(); };
        next.Click += (_, _) => { start += perPage; Render(); };
        Render();
        return host;
    }

    private static Button PagerButton(string glyph, string label, string id)
    {
        var b = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 } };
        AutomationProperties.SetName(b, label);
        AutomationProperties.SetAutomationId(b, id);
        ToolTipService.SetToolTip(b, label);
        return b;
    }

    /// <summary>Fills <paramref name="g"/> with the label column and models <paramref name="start"/> to
    /// <paramref name="start"/> + <paramref name="count"/> - 1. Only shown columns get a column definition, since
    /// the grid's spacing would still apply to an empty one.</summary>
    private void FillTable(Grid g, CompareViewState s, IReadOnlyList<CompareRow> rows, bool includeLinks, int start, int count, double labelWidth, double modelMinWidth)
    {
        g.Children.Clear();
        g.ColumnDefinitions.Clear();
        g.RowDefinitions.Clear();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        for (var j = 0; j < count; j++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = modelMinWidth });

        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var j = 0; j < count; j++)
        {
            var i = start + j;
            var c = s.Columns[i];
            var head = Stack(4, Text(c.Key, "AppCaptionTextStyle", semibold: true));
            var name = Text(c.Name, "AppBodyTextStyle", semibold: true);
            AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
            head.Children.Add(name);
            head.Children.Add(Text(c.Provider, "AppCaptionTextStyle"));
            if (includeLinks)
            {
                var open = new HyperlinkButton { Content = "Model details", Padding = new Thickness(0), Tag = c.Name };
                AutomationProperties.SetAutomationId(open, $"Compare_Open_{c.Key}");
                AutomationProperties.SetName(open, $"Model details for {c.Name}");
                open.Click += (o, _) => { if (!IsToolRun && (o as FrameworkElement)?.Tag is string n) OpenModel(n); };
                head.Children.Add(open);
            }
            head.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetColumn(head, j + 1);
            g.Children.Add(head);
        }

        var r = 1;
        foreach (var row in rows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var divider = new Border { BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false }.Stroke("DividerBrush");
            Grid.SetRow(divider, r);
            Grid.SetColumnSpan(divider, count + 1);
            g.Children.Add(divider);
            var label = Text(row.Label, "AppBodySmallSecondaryTextStyle", semibold: true);
            label.Margin = new Thickness(0, 10, 0, 10);
            AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level3);
            if (row.Help is { } help) ToolTipService.SetToolTip(label, help);
            Grid.SetRow(label, r);
            g.Children.Add(label);
            for (var j = 0; j < count; j++)
            {
                var i = start + j;
                var cell = row.Cells[i];
                FrameworkElement el = row.Label == "Fit" ? FitBadge(s.Columns[i].Fit, cell.Text) : CellText(cell);
                el.Margin = new Thickness(0, 10, 0, 10);
                el.VerticalAlignment = VerticalAlignment.Top;
                AutomationProperties.SetName(el, $"{row.Label}, {s.Columns[i].Key}: {cell.CliText}");
                Grid.SetRow(el, r);
                Grid.SetColumn(el, j + 1);
                g.Children.Add(el);
            }
            r++;
        }
    }
}
