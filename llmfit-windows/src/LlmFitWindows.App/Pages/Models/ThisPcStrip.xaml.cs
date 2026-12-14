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
        SetPc(null, looking: true);
        SetFit(new FitBarView(null, "", Checking: true));
    }

    /// <summary>Shows what llmfit found in this PC. Nothing yet: grey shapes while llmfit is <paramref name="looking"/>,
    /// "-" when it is not (stopped, or it failed).</summary>
    internal void SetPc(ThisPcLine? pc, bool looking)
    {
        Show(CpuText, CpuSkeleton, pc?.Processor, looking);
        Show(RamText, RamSkeleton, pc?.Memory, looking);
        Show(GpuText, GpuSkeleton, pc?.Graphics, looking);
        AutomationProperties.SetName(PcButton, pc is null ? "This PC"
            : $"This PC: {pc.Processor}, {pc.Memory} memory, graphics {pc.Graphics}");
    }

    private static void Show(TextBlock text, Border skeleton, string? value, bool looking)
    {
        text.Text = value ?? (looking ? Blank : ModelRowView.Missing);
        skeleton.Visibility = value is null && looking ? Visibility.Visible : Visibility.Collapsed;
    }

    private FitBarView? _fit;

    /// <summary>Shows the fit counts with their sentence. No counts, or none above 0: an empty bar. The page calls this on
    /// every redraw, so the same view again changes nothing.</summary>
    internal void SetFit(FitBarView view)
    {
        if (view == _fit) return;
        _fit = view;
        var (s, caption, checking) = view;
        var known = s is { Total: > 0 };
        var none = s is not null ? "0" : checking ? Blank : ModelRowView.Missing;
        BarSkeleton.Visibility = known ? Visibility.Collapsed : Visibility.Visible;
        Part(PerfectPart, PerfectFill, PerfectCount, known, s?.Perfect ?? 0, none);
        Part(GoodPart, GoodFill, GoodCount, known, s?.Good ?? 0, none);
        Part(MarginalPart, MarginalFill, MarginalCount, known, s?.Marginal ?? 0, none);
        Part(TightPart, TightFill, TightCount, known, s?.TooTight ?? 0, none);
        // With nothing counted the track needs a column to sit in.
        if (!known) PerfectPart.Width = new GridLength(1, GridUnitType.Star);
        CaptionText.Text = caption.Length == 0 ? Blank : caption;
        AutomationProperties.SetName(Bar, known
            ? $"Perfect {s!.Perfect}, Good {s.Good}, Marginal {s.Marginal}, Too Tight {s.TooTight}. {caption}"
            : caption);
    }

    private static void Part(ColumnDefinition column, Border fill, TextBlock count, bool known, int n, string none)
    {
        var shown = known && n > 0;
        column.Width = shown ? new GridLength(n, GridUnitType.Star) : new GridLength(0);
        // A part with very few models still shows as a thin line.
        column.MinWidth = shown ? 4 : 0;
        fill.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        count.Text = known ? FitSummary.Show(n) : none;
    }

    private void PcButton_Click(object sender, RoutedEventArgs e) => App.MainWindow?.Navigate(AppPage.ThisPc);
}
