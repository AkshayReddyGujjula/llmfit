using LlmFitWindows.Core.ViewState.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages.Models;

/// <summary>The table's columns: the one place the row and the header take their widths from.</summary>
public static class ModelColumns
{
    public const double Pill = 112;
    public const double NameMin = 280;
    public const double Score = 56;
    public const double Tps = 80;
    public const double Mode = 64;
    public const double MemPct = 64;
    public const double Memory = 112;
    public const double Quant = 64;
    public const double Context = 84;
    public const double Spacing = 12;
    public const double RowPadding = 12;

    /// <summary>The fixed widths after the name, in order.</summary>
    public static readonly double[] Cells = [Score, Tps, Mode, MemPct, Memory, Quant, Context];

    /// <summary>The narrowest width the wide table needs; below it rows stack.</summary>
    public static double WideMinWidth => Pill + NameMin + Cells.Sum() + Spacing * (Cells.Length + 1) + RowPadding * 2;

    /// <summary>The column definitions for a row or the header.</summary>
    public static void Apply(Grid g)
    {
        g.ColumnDefinitions.Clear();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Pill) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = NameMin });
        foreach (var w in Cells) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }
}

/// <summary>One model row (see ModelRow.xaml). Call <see cref="Set"/> with the row and the layout.</summary>
public sealed partial class ModelRow : UserControl
{
    private ModelRowView? _row;
    private bool? _wide;

    public ModelRow()
    {
        InitializeComponent();
    }

    /// <summary>Raised when the row is pressed; the page opens Model detail. Null = open it directly.</summary>
    internal event EventHandler<ModelRowView>? Opened;

    /// <summary>The row shown.</summary>
    internal ModelRowView? Row => _row;

    /// <summary>Shows <paramref name="row"/> in the wide table layout or the stacked layout.</summary>
    internal void Set(ModelRowView row, bool wide, string automationId)
    {
        _row = row;
        if (_wide != wide) Layout_(wide);
        _wide = wide;

        NameText.Text = row.Name;
        SubText.Text = ModelsText.SubLine(row, wide);
        Pill.Set(row);
        ScoreCell.Text = row.Score;
        TpsCell.Text = ModelsText.TpsWithConfidence(row);
        ModeCell.Text = row.Mode;
        MemPctCell.Text = ModelsText.Percent(row.MemPct);
        MemoryCell.Text = ModelsText.Memory(row);
        QuantCell.Text = row.Quant;
        ContextCell.Text = row.Context;

        if (!wide) ModelsText.FillFacts(Facts, row);

        AutomationProperties.SetAutomationId(RowButton, automationId);
        AutomationProperties.SetName(RowButton, ModelsText.AccessibleName(row));
        var basis = ModelsText.EstimateBasis(row);
        ToolTipService.SetToolTip(RowButton, basis.Length == 0 ? "Open " + row.Name : "Open " + row.Name + Environment.NewLine + basis);
    }

    private void Layout_(bool wide)
    {
        var cells = new FrameworkElement[] { ScoreCell, TpsCell, ModeCell, MemPctCell, MemoryCell, QuantCell, ContextCell };
        Layout.RowDefinitions.Clear();
        if (wide)
        {
            ModelColumns.Apply(Layout);
            Place(Pill, 0, 0);
            Pill.HorizontalAlignment = HorizontalAlignment.Left;
            Pill.VerticalAlignment = VerticalAlignment.Center;
            Place(NameBlock, 0, 1);
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i].Visibility = Visibility.Visible;
                Place(cells[i], 0, 2 + i);
            }
            Facts.Visibility = Visibility.Collapsed;
        }
        else
        {
            Layout.ColumnDefinitions.Clear();
            Layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Place(NameBlock, 0, 0);
            Place(Pill, 0, 1);
            Pill.HorizontalAlignment = HorizontalAlignment.Right;
            Pill.VerticalAlignment = VerticalAlignment.Top;
            foreach (var c in cells) c.Visibility = Visibility.Collapsed;
            Facts.Visibility = Visibility.Visible;
            Place(Facts, 1, 0);
            Grid.SetColumnSpan(Facts, 2);
        }
    }

    private static void Place(FrameworkElement e, int row, int col)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        Grid.SetColumnSpan(e, 1);
    }

    private void RowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_row is null || _row.Name == ModelRowView.Missing) return;
        if (Opened is not null) Opened.Invoke(this, _row);
        else AppPageBase.OpenModel(_row.Name);
    }

    // Snap the row's width to a 4 dip multiple (an exact physical-pixel count at 100%, 125%, 150%, 175% and 200% DPI),
    // so Measure and Arrange always give the star Name column the exact same width and wrapping text never flips line
    // count between passes.
    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Width) && availableSize.Width >= 4)
            availableSize = new Windows.Foundation.Size(Snap4(availableSize.Width), availableSize.Height);
        return base.MeasureOverride(availableSize);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size finalSize)
    {
        var w = finalSize.Width >= 4 ? Snap4(finalSize.Width) : finalSize.Width;
        if (w < finalSize.Width)
        {
            base.ArrangeOverride(new Windows.Foundation.Size(w, finalSize.Height));
            return finalSize;
        }
        return base.ArrangeOverride(finalSize);
    }

    private static double Snap4(double width) => Math.Floor(width / 4.0) * 4.0;
}
