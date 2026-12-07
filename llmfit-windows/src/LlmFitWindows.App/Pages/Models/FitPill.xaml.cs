using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>llmfit's fit level for one row: the word llmfit printed with its icon and colours. "Non-runnable"
/// (unsupported runtime) and unknown words use the neutral pill. Catalogue rows have no pill.</summary>
public sealed partial class FitPill : UserControl
{
    public FitPill()
    {
        InitializeComponent();
    }

    /// <summary>Shows the pill for <paramref name="row"/>, or nothing for a catalogue row.</summary>
    internal void Set(ModelRowView row)
    {
        Border? show = null;
        TextBlock? text = null;
        if (row.HasFit)
        {
            (show, text) = row.NonRunnable ? (OtherPill, OtherText) : row.Fit switch
            {
                FitLevel.Perfect => (PerfectPill, PerfectText),
                FitLevel.Good => (GoodPill, GoodText),
                FitLevel.Marginal => (MarginalPill, MarginalText),
                FitLevel.TooTight => (TightPill, TightText),
                _ => (OtherPill, OtherText),
            };
        }
        foreach (var b in new[] { PerfectPill, GoodPill, MarginalPill, TightPill, OtherPill })
            b.Visibility = ReferenceEquals(b, show) ? Visibility.Visible : Visibility.Collapsed;
        if (text is not null) text.Text = row.FitText;
        Visibility = show is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
