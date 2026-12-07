using LlmFitWindows.Core.ViewState.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>Presentation only: puts llmfit's values into the page's words and layout. Every value is text llmfit
/// printed (or "-"); nothing here computes a number.</summary>
internal static class ModelsText
{
    private const string Missing = ModelRowView.Missing;
    private const string Dot = " · ";

    /// <summary>The line under the name: provider, size, use case, release date, and llmfit's installed mark. The
    /// wide table has no Runtime or Disk column, so there the line also carries them (the CLI's Runtime column and the
    /// terminal UI's Disk column).</summary>
    public static string SubLine(ModelRowView r, bool wide = false)
    {
        var parts = new List<string>();
        if (r.Installed) parts.Add("Installed " + ModelRowView.MeasuredMark);
        foreach (var p in new[] { r.Provider, r.Params, r.UseCase, r.Date })
            if (p != Missing) parts.Add(p);
        if (wide && r.HasFit)
        {
            if (r.Runtime != Missing) parts.Add("Runtime " + r.Runtime);
            if (r.DiskGb != Missing) parts.Add($"Disk {r.DiskGb} GB");
        }
        return parts.Count == 0 ? Missing : string.Join(Dot, parts);
    }

    /// <summary>llmfit's <c>estimate_basis</c> for the row's speed (method, bandwidths, efficiency, assumed
    /// context), each value as printed. Empty when llmfit gave none.</summary>
    public static string EstimateBasis(ModelRowView r)
    {
        if (r.Source?.EstimateBasis is not { } b) return "";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(b.Method)) parts.Add("method " + b.Method);
        if (b.GpuBandwidthGbps is { } g) parts.Add($"GPU bandwidth {g.Text} GB/s");
        if (b.DdrBandwidthGbps is { } d) parts.Add($"RAM bandwidth {d.Text} GB/s");
        if (b.Efficiency is { } e) parts.Add("efficiency " + e.Text);
        if (b.AssumedContext is { } c) parts.Add($"assumed context {c.Text} tokens");
        if (b.LocalCalibration is { } l) parts.Add("local calibration " + l.Text);
        return parts.Count == 0 ? "" : "llmfit's estimate basis: " + string.Join(Dot, parts);
    }

    /// <summary>The speed cell: llmfit's value, with its tick when measured (display.rs:753).</summary>
    public static string Tps(ModelRowView r) => r.TpsMeasured ? $"{r.Tps} {ModelRowView.MeasuredMark}" : r.Tps;

    /// <summary>The wide table's speed cell: the value, and under it llmfit's estimate confidence label (the CLI's Conf
    /// column, display.rs:49-51), when llmfit gave one.</summary>
    public static string TpsWithConfidence(ModelRowView r) =>
        r.Confidence == Missing ? Tps(r) : Tps(r) + Environment.NewLine + r.Confidence;

    /// <summary>llmfit's Mem % cell: the value and a % sign (display.rs:169).</summary>
    public static string Percent(string value) => value == Missing ? Missing : value + "%";

    /// <summary>Memory as llmfit's detail view words it: "required / available GB" (display.rs:307).</summary>
    public static string Memory(ModelRowView r)
    {
        if (r.MemoryGb == Missing) return Missing;
        return r.AvailableGb == Missing ? $"{r.MemoryGb} GB" : $"{r.MemoryGb} / {r.AvailableGb} GB";
    }

    /// <summary>The stacked layout's labelled values, in the table's order.</summary>
    public static IReadOnlyList<(string Label, string Value)> Facts(ModelRowView r) =>
    [
        ("Score", r.Score),
        ("tok/s", Tps(r)),
        ("Estimate", r.Confidence),
        ("Mode", r.Mode),
        ("Mem %", Percent(r.MemPct)),
        ("Memory", Memory(r)),
        ("Quant", r.Quant),
        ("Context", r.Context),
        ("Runtime", r.Runtime),
        ("Disk", r.DiskGb == Missing ? Missing : r.DiskGb + " GB"),
    ];

    /// <summary>Fills a wrap panel with the stacked layout's labelled values.</summary>
    public static void FillFacts(Panel panel, ModelRowView r)
    {
        var facts = Facts(r);
        while (panel.Children.Count < facts.Count) panel.Children.Add(FactBlock());
        for (var i = 0; i < facts.Count; i++)
        {
            var p = (StackPanel)panel.Children[i];
            var (label, value) = facts[i];
            ((TextBlock)p.Children[0]).Text = label;
            ((TextBlock)p.Children[1]).Text = value;
        }
    }

    /// <summary>A label (secondary text) and its value. The styles carry the theme brushes, so light and dark follow.</summary>
    private static StackPanel FactBlock()
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        p.Children.Add(new TextBlock { Style = (Style)Application.Current.Resources["AppBodySmallSecondaryTextStyle"] });
        p.Children.Add(new TextBlock { Style = (Style)Application.Current.Resources["AppBodySmallTextStyle"] });
        return p;
    }

    /// <summary>The screen reader's name for a row: every value with its label.</summary>
    public static string AccessibleName(ModelRowView r)
    {
        var parts = new List<string> { r.Name };
        if (r.HasFit) parts.Add(r.FitText);
        parts.Add(SubLine(r));
        parts.AddRange(Facts(r).Select(f => $"{f.Label} {f.Value}"));
        return string.Join(", ", parts);
    }
}
