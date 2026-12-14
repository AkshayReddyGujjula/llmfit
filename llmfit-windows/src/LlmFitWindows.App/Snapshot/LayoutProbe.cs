using System.Text.Json;
using LlmFitWindows.App.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Snapshots;

/// <summary>Proves the walk's checks work: a UI state whose data has <c>"layoutProbe": "&lt;kind&gt;"</c> gets one
/// known-broken thing, and that snapshot must fail with the matching error. The snapshot adds the probe after the page
/// is ready (so a page that rebuilds its content on Loaded cannot drop it), and fails when a probe was asked for but
/// could not be added or is gone by the time the checks run. Only in snapshot and walk runs. Probe states are never
/// committed to tests\ui-states (they fail on purpose); see UI-GUIDE.md, "Prove the checks".
/// <para>Kinds: <see cref="Kinds"/>.</para></summary>
internal static class LayoutProbe
{
    /// <summary>Every probe and the check it must trip.</summary>
    public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>
    {
        ["overflow"] = "overflow",
        ["clip"] = "clipped text (trimmed)",
        ["clip-button"] = "clipped text (a button caption cut with no trimming)",
        ["clip-runs"] = "clipped text (a TextBlock set through Runs)",
        ["clip-vertical"] = "cut off (text below a fixed-height parent)",
        ["clip-menu"] = "clipped text (a long menu label, menu open)",
        ["clip-wrap"] = "clipped text (wrapping text that needs two lines in a box one line tall)",
        ["clip-wrap-button"] = "clipped text (a wrapping button caption that needs two lines in a button one line tall)",
        ["clip-caption-vertical"] = "clipped text (a naturally sized button caption cut vertically by an ancestor clip)",
        ["clip-natural"] = "clipped text (Height-capped wrapping text that fits its slot but needs more height at natural size)",
        ["overlap"] = "overlap (text over text)",
        ["overlap-visual"] = "overlap (a filled border drawn over text)",
        ["offcentre"] = "off-centre",
        ["theme"] = "theme (the window drawn in the other theme)",
        ["dropped"] = "probe (the page removed the probe)",
    };

    /// <summary>The probe asked for by the state, or null.</summary>
    public static string? Requested()
    {
        if (!AppPageBase.IsToolRun || AppPageBase.StateData is not { ValueKind: JsonValueKind.Object } data) return null;
        return data.TryGetProperty("layoutProbe", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    }

    /// <summary>Adds the probe the state asks for. Returns the element that must still be in the page when the checks
    /// run (null when the probe changes a property instead). Problems go to <paramref name="errors"/>.</summary>
    public static FrameworkElement? Inject(MainWindow window, AppPageBase page, string kind, List<string> errors, Action<string> log)
    {
        if (!Kinds.ContainsKey(kind))
        {
            errors.Add($"probe: unknown layoutProbe '{kind}' (known: {string.Join(", ", Kinds.Keys)})");
            return null;
        }
        var column = page.LayoutColumn;
        if (column is null)
        {
            errors.Add($"probe: '{kind}' was asked for but the page has no layout column to put it in");
            return null;
        }
        switch (kind)
        {
            case "offcentre":
                column.RenderTransform = new TranslateTransform { X = 60 };
                log("probe: offcentre (the column moved 60 px right)");
                return null;
            case "theme":
                var root = window.Root;
                root.RequestedTheme = root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
                log($"probe: theme (the window switched to {root.RequestedTheme})");
                return null;
            case "clip-menu":
                if (window.Menu.MenuItems.OfType<NavigationViewItem>().FirstOrDefault() is not { } first)
                {
                    errors.Add("probe: 'clip-menu' found no menu item");
                    return null;
                }
                first.Content = "A menu label far too long to fit in the side menu at any window size";
                log("probe: clip-menu (the first menu item has a long label)");
                return first;
        }
        if (FirstPanel(column) is not { } panel)
        {
            errors.Add($"probe: '{kind}' was asked for but the page column ({column.GetType().Name}) holds no panel to add it to");
            return null;
        }
        FrameworkElement element = kind switch
        {
            "overflow" => new Border { Width = 4000, Height = 8, HorizontalAlignment = HorizontalAlignment.Left, Background = Brush("TextSecondaryBrush") },
            "clip" => new TextBlock
            {
                Text = "This sentence is far too long to fit in the narrow box it was given.",
                MaxWidth = 120, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Left,
            },
            "clip-button" => new Button
            {
                Width = 120, HorizontalAlignment = HorizontalAlignment.Left,
                Content = "A button caption that is far too long for a button this narrow",
            },
            "clip-runs" => RunsBlock(),
            "clip-vertical" => new Grid
            {
                Height = 40, HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = "Line one of four" }, new TextBlock { Text = "Line two of four" },
                            new TextBlock { Text = "Line three of four" }, new TextBlock { Text = "Line four of four" },
                        },
                    },
                },
            },
            "clip-wrap" => new Grid
            {
                Width = 160, Height = 22, HorizontalAlignment = HorizontalAlignment.Left,
                Children = { new TextBlock { Text = "Wrapping text that needs at least two lines here", TextWrapping = TextWrapping.Wrap } },
            },
            "clip-wrap-button" => new Button
            {
                Width = 160, Height = 32, HorizontalAlignment = HorizontalAlignment.Left,
                Content = new TextBlock { Text = "A wrapping caption that needs at least two lines", TextWrapping = TextWrapping.Wrap },
            },
            "clip-caption-vertical" => new Button
            {
                Width = 260, Height = 56, HorizontalAlignment = HorizontalAlignment.Left,
                Content = new Grid
                {
                    Height = 14,
                    Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, 240, 10) },
                    Children =
                    {
                        new StackPanel
                        {
                            Children = { new TextBlock { Text = "Clipped caption" } },
                        },
                    },
                },
            },
            "clip-natural" => new TextBlock
            {
                Text = "Wrapping text capped by Height so its slot fits one line while natural measure needs two",
                Width = 160, Height = 20, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
                HorizontalAlignment = HorizontalAlignment.Left,
            },
            "overlap" => new Grid { Children = { new TextBlock { Text = "First line of text" }, new TextBlock { Text = "Second line of text" } } },
            "overlap-visual" => new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    new TextBlock { Text = "Text with a box drawn over it" },
                    new Border { Width = 60, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, Background = Brush("TextSecondaryBrush") },
                },
            },
            _ => new Border { Height = 8, Background = Brush("TextSecondaryBrush") }, // "dropped"
        };
        panel.Children.Add(element);
        log($"probe: {kind} added to {panel.GetType().Name}{(string.IsNullOrEmpty(panel.Name) ? "" : " " + panel.Name)}");
        if (kind == "dropped") panel.Children.Remove(element); // what a page that rebuilds its column does
        return element;
    }

    /// <summary>True when <paramref name="element"/> is still in the window's tree.</summary>
    public static bool IsInTree(FrameworkElement element, DependencyObject root)
    {
        for (DependencyObject? p = element; p is not null; p = VisualTreeHelper.GetParent(p))
            if (ReferenceEquals(p, root)) return true;
        return false;
    }

    private static TextBlock RunsBlock()
    {
        var t = new TextBlock { Width = 120, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left };
        t.Inlines.Add(new Run { Text = "Score " });
        t.Inlines.Add(new Run { Text = "a long value set through Runs that cannot fit", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        return t;
    }

    /// <summary>The column itself when it is a panel, else the first visible panel inside it.</summary>
    private static Panel? FirstPanel(DependencyObject d)
    {
        if (d is Panel p && p is not Canvas) return p;
        var n = VisualTreeHelper.GetChildrenCount(d);
        for (var i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is UIElement { Visibility: not Visibility.Visible }) continue;
            if (FirstPanel(c) is { } found) return found;
        }
        return null;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
