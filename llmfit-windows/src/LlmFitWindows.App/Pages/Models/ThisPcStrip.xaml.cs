using LlmFitWindows.Core;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.ViewState.ThisPc;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>This PC and the fit bar on top of Models (see ThisPcStrip.xaml).</summary>
public sealed partial class ThisPcStrip : UserControl
{
    private const string Blank = " ";

    public ThisPcStrip()
    {
        InitializeComponent();
        FitInfo.Title = PlainWords.Fit.Term;
        FitInfo.Text = PlainWords.Fit.Text;
        SetPc(null);
        SetFit(null, null);
    }

    /// <summary>Shows what llmfit found in this PC; null while it is still looking.</summary>
    internal void SetPc(ThisPcLine? pc)
    {
        Show(CpuText, CpuSkeleton, pc?.Processor);
        Show(RamText, RamSkeleton, pc?.Memory);
        Show(GpuText, GpuSkeleton, pc?.Graphics);
        AutomationProperties.SetName(PcButton, pc is null ? "This PC"
            : $"This PC: {pc.Processor}, {pc.Memory} memory, graphics {pc.Graphics}");
    }

    private static void Show(TextBlock text, Border skeleton, string? value)
    {
        text.Text = value ?? Blank;
        skeleton.Visibility = value is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows the fit counts with <paramref name="caption"/>. Null counts: an empty bar, with the caption saying
    /// why (llmfit is still running, or it was stopped).</summary>
    internal void SetFit(FitSummary? s, string? caption)
    {
        var known = s is { Total: > 0 };
        BarSkeleton.Visibility = known ? Visibility.Collapsed : Visibility.Visible;
        Part(PerfectPart, PerfectFill, PerfectCount, known, s?.Perfect ?? 0);
        Part(GoodPart, GoodFill, GoodCount, known, s?.Good ?? 0);
        Part(MarginalPart, MarginalFill, MarginalCount, known, s?.Marginal ?? 0);
        Part(TightPart, TightFill, TightCount, known, s?.TooTight ?? 0);
        // With nothing counted the track needs a column to sit in.
        if (!known) PerfectPart.Width = new GridLength(1, GridUnitType.Star);
        CaptionText.Text = string.IsNullOrEmpty(caption) ? Blank : caption;
        AutomationProperties.SetName(Bar, known
            ? $"Perfect {s!.Perfect}, Good {s.Good}, Marginal {s.Marginal}, Too Tight {s.TooTight}. {caption}"
            : caption ?? "");
    }

    private static void Part(ColumnDefinition column, Border fill, TextBlock count, bool known, int n)
    {
        var shown = known && n > 0;
        column.Width = shown ? new GridLength(n, GridUnitType.Star) : new GridLength(0);
        // A part with very few models still shows as a thin line.
        column.MinWidth = shown ? 4 : 0;
        fill.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        count.Text = known ? FitSummary.Show(n) : Blank;
    }

    private void PcButton_Click(object sender, RoutedEventArgs e) => App.MainWindow?.Navigate(AppPage.ThisPc);
}
