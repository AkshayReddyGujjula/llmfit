using LlmFitWindows.App.Controls;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.Wire;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Pages.Compare;

/// <summary>Small builders shared by the Compare and Plan pages. Every text they show is llmfit's.</summary>
internal static class PlanCompareUi
{
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static TextBlock Text(string text, string style = "AppBodyTextStyle", bool semibold = false, bool wrap = true)
    {
        var t = new TextBlock { Text = text, Style = Style(style), TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (semibold) t.FontWeight = FontWeights.SemiBold;
        if (!wrap) t.TextTrimming = TextTrimming.None;
        return t;
    }

    public static TextBlock Heading(string text, int level = 2)
    {
        var t = Text(text, level <= 2 ? "AppSubtitleTextStyle" : "AppBodyTextStyle", semibold: level > 2);
        AutomationProperties.SetHeadingLevel(t, level switch { 2 => AutomationHeadingLevel.Level2, 3 => AutomationHeadingLevel.Level3, _ => AutomationHeadingLevel.Level4 });
        return t;
    }

    public static Border Card(UIElement child, string? name = null)
    {
        var b = new Border { Style = Style("CardBorderStyle"), Child = child };
        if (name is not null) AutomationProperties.SetName(b, name);
        return b;
    }

    public static StackPanel Stack(double spacing = 8, params UIElement[] children)
    {
        var s = new StackPanel { Spacing = spacing };
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    /// <summary>llmfit's fit level as a pill: icon and llmfit's word, never colour alone.</summary>
    public static Border FitBadge(FitLevel? fit, string text)
    {
        var (fill, fore, glyph) = fit switch
        {
            FitLevel.Perfect => ("PositiveSolidBrush", "OnPositiveSolidBrush", ""),
            FitLevel.Good => ("PositiveFillBrush", "PositiveTextBrush", ""),
            FitLevel.Marginal => ("CautionFillBrush", "CautionTextBrush", ""),
            FitLevel.TooTight => ("CriticalFillBrush", "CriticalTextBrush", ""),
            _ => ("SurfaceAltBrush", "TextSecondaryBrush", ""),
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var icon = new FontIcon { Glyph = glyph, FontSize = 12, Foreground = Brush(fore) };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush(fore), VerticalAlignment = VerticalAlignment.Center });
        var pill = new Border { Style = Style("PillBorderStyle"), Background = Brush(fill), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(pill, "Fit: " + text);
        return pill;
    }

    /// <summary>A two-column grid of label and value lines (labels secondary, values primary).</summary>
    public static Grid KeyValues(IEnumerable<(string Label, string Value)> rows, double labelWidth = 200)
    {
        var g = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var r = 0;
        foreach (var (label, value) in rows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Text(label, "AppBodySmallSecondaryTextStyle");
            var v = Text(value, "AppBodySmallTextStyle");
            v.IsTextSelectionEnabled = true;
            AutomationProperties.SetName(v, $"{label}: {value}");
            Grid.SetRow(l, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            g.Children.Add(l);
            g.Children.Add(v);
            r++;
        }
        return g;
    }

    /// <summary>A table: a header row and data rows, each cell a wrapping text. Columns share the width.</summary>
    public static Grid Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, IReadOnlyList<double>? weights = null, string? name = null)
    {
        var g = new Grid { ColumnSpacing = 12 };
        for (var c = 0; c < headers.Count; c++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weights is null ? 1 : weights[c], GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < headers.Count; c++)
        {
            var h = Text(headers[c], "AppCaptionTextStyle", semibold: true);
            h.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetColumn(h, c);
            g.Children.Add(h);
        }
        var r = 1;
        foreach (var row in rows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var divider = new Border { BorderBrush = Brush("DividerBrush"), BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false };
            Grid.SetRow(divider, r);
            Grid.SetColumnSpan(divider, headers.Count);
            g.Children.Add(divider);
            for (var c = 0; c < headers.Count && c < row.Count; c++)
            {
                var t = Text(row[c], "AppBodySmallTextStyle");
                t.Margin = new Thickness(0, 8, 0, 8);
                t.IsTextSelectionEnabled = true;
                AutomationProperties.SetName(t, $"{headers[c]}: {row[c]}");
                Grid.SetRow(t, r);
                Grid.SetColumn(t, c);
                g.Children.Add(t);
            }
            r++;
        }
        if (name is not null) AutomationProperties.SetName(g, name);
        return g;
    }

    /// <summary>Horizontal bars of llmfit's own values (presentation only). Each bar is scaled to the largest value
    /// shown, or to <paramref name="maximum"/> when given.</summary>
    public static StackPanel Bars(string title, IReadOnlyList<(string Label, double Value, string ValueText)> items, double? maximum = null)
    {
        var s = new StackPanel { Spacing = 8 };
        s.Children.Add(Text(title, "AppBodySmallTextStyle", semibold: true));
        var max = maximum ?? items.Select(i => i.Value).DefaultIfEmpty(0).Max();
        if (max <= 0) max = 1;
        foreach (var (label, value, valueText) in items) s.Children.Add(BarRow(label, Math.Max(0, Math.Min(value, max)) / max, valueText));
        AutomationProperties.SetName(s, title);
        return s;
    }

    /// <summary>One bar: the label on its own line (long model names wrap), then the track and llmfit's value.</summary>
    private static StackPanel BarRow(string label, double fraction, string valueText)
    {
        var row = new StackPanel { Spacing = 4 };
        row.Children.Add(Text(label, "AppCaptionTextStyle"));
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var track = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center };
        track.Children.Add(new Border
        {
            Background = Brush("MeterTrackBrush"),
            BorderBrush = Brush("MeterTrackStrokeBrush"),
            BorderThickness = new Thickness(1),
            BackgroundSizing = BackgroundSizing.OuterBorderEdge,
            CornerRadius = new CornerRadius(4),
        });
        var fill = new Border { Background = Brush("MemoryBrush"), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track.Children.Add(fill);
        track.SizeChanged += (_, e) => fill.Width = Math.Max(0, e.NewSize.Width * fraction);
        var value = Text(valueText, "AppCaptionTextStyle", wrap: false);
        Grid.SetColumn(value, 1);
        line.Children.Add(track);
        line.Children.Add(value);
        row.Children.Add(line);
        AutomationProperties.SetName(row, $"{label}: {valueText}");
        return row;
    }

    /// <summary>Fills an EmptyState from a problem: llmfit's own text goes in the body.</summary>
    public static void ShowProblem(EmptyState view, LlmFitProblem p, string retryId)
    {
        view.Glyph = p.Glyph;
        view.Title = p.Title;
        view.Body = p.EngineText is { Length: > 0 } t && !p.Body.Contains(t, StringComparison.Ordinal) ? $"{p.Body}\n\nllmfit said: {t}" : p.Body;
        view.ActionText = p.Kind == ProblemKind.EngineMissing ? "" : "Try again";
        view.ActionAutomationId = retryId;
    }

    public static string SafeId(string s) => new(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>The window is narrow (column under this width): stack side-by-side cards.</summary>
    public const double NarrowColumn = 760;
}
