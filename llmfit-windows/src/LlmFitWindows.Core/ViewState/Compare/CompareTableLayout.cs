namespace LlmFitWindows.Core.ViewState.Compare;

/// <summary>
/// Column widths of a Compare table inside its card, from the width the card gives the table. At normal widths
/// the label column is 150 and each model column is at least 180, as before. When even one model column does
/// not fit beside the label column, the label column shrinks (to a floor of 72) and the model column has no
/// minimum, so the table fits the card and its text wraps instead of running past the edge.
/// </summary>
public static class CompareTableLayout
{
    public const double LabelColumnWidth = 150;
    public const double ModelColumnWidth = 180;
    public const double TableSpacing = 16;

    private const double MinimumLabelColumnWidth = 72;

    /// <summary>How many model columns fit in <paramref name="availableWidth"/>: at least one, at most
    /// <paramref name="modelCount"/>.</summary>
    public static int ModelsThatFit(double availableWidth, int modelCount)
    {
        if (!double.IsFinite(availableWidth) || availableWidth <= 0) return 1;
        var fits = (int)Math.Floor((availableWidth - LabelColumnWidth) / (ModelColumnWidth + TableSpacing));
        return Math.Clamp(fits, 1, Math.Max(1, modelCount));
    }

    /// <summary>The label column width and the model columns' minimum width for <paramref name="availableWidth"/>.
    /// An unknown width (before the first layout) keeps the normal widths.</summary>
    public static (double LabelWidth, double ModelMinWidth) Columns(double availableWidth)
    {
        if (!double.IsFinite(availableWidth) || availableWidth <= 0 ||
            availableWidth >= LabelColumnWidth + TableSpacing + ModelColumnWidth)
            return (LabelColumnWidth, ModelColumnWidth);
        var label = Math.Min(LabelColumnWidth,
            Math.Max(MinimumLabelColumnWidth, availableWidth - TableSpacing - ModelColumnWidth));
        return (label, 0);
    }
}
