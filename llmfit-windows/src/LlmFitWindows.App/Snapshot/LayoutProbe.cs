using System.Text.Json;
using LlmFitWindows.App.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Snapshots;

/// <summary>Proves the walk's layout checks work: a UI state whose data has <c>"layoutProbe": "overflow"</c>,
/// <c>"clip"</c>, <c>"overlap"</c> or <c>"offcentre"</c> adds one known-broken element to the page, and that snapshot
/// must fail. Only in snapshot, walk and --state runs; a normal run never looks at it. Probe states are never committed
/// to tests\ui-states (they fail on purpose); see UI-GUIDE.md, "Prove the checks".</summary>
internal static class LayoutProbe
{
    public static void InjectIfAsked(AppPageBase page)
    {
        if (!AppPageBase.IsToolRun || AppPageBase.StateData is not { ValueKind: JsonValueKind.Object } data) return;
        if (!data.TryGetProperty("layoutProbe", out var p) || p.ValueKind != JsonValueKind.String) return;
        if (page.LayoutColumn is not Panel column || column.Tag as string == "probed") return;
        column.Tag = "probed";
        switch (p.GetString())
        {
            case "overflow":
                column.Children.Add(new Border { Width = 4000, Height = 8, HorizontalAlignment = HorizontalAlignment.Left,
                    Background = (Brush)Application.Current.Resources["TextSecondaryBrush"] });
                break;
            case "clip":
                column.Children.Add(new TextBlock { Text = "This sentence is far too long to fit in the narrow box it was given.",
                    MaxWidth = 120, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Left });
                break;
            case "overlap":
                column.Children.Add(new Grid { Children = { new TextBlock { Text = "First line of text" }, new TextBlock { Text = "Second line of text" } } });
                break;
            case "offcentre":
                column.RenderTransform = new TranslateTransform { X = 60 };
                break;
        }
    }
}
