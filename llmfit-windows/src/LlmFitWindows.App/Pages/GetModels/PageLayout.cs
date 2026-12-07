using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Pages.GetModels;

/// <summary>Small layout and text helpers shared by the Get models and Benchmark pages.</summary>
internal static class PageLayout
{
    /// <summary>Places <paramref name="cells"/> in <paramref name="grid"/> left to right, <paramref name="columns"/>
    /// per row, adding or removing star columns and auto rows to match.</summary>
    public static void Flow(Grid grid, IReadOnlyList<FrameworkElement> cells, int columns)
    {
        columns = Math.Max(1, columns);
        if (grid.ColumnDefinitions.Count != columns)
        {
            grid.ColumnDefinitions.Clear();
            for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        var rows = (cells.Count + columns - 1) / columns;
        if (grid.RowDefinitions.Count != rows)
        {
            grid.RowDefinitions.Clear();
            for (var i = 0; i < rows; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (var i = 0; i < cells.Count; i++)
        {
            Grid.SetColumn(cells[i], i % columns);
            Grid.SetRow(cells[i], i / columns);
        }
    }

    /// <summary>A wrapped text block in one of the app's text styles.</summary>
    public static TextBlock Text(string text, string style = "AppBodySmallTextStyle", bool semiBold = false, bool select = false)
    {
        var t = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources[style],
            IsTextSelectionEnabled = select,
        };
        if (semiBold) t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        return t;
    }

    /// <summary>A table row: one star column per cell (the first <paramref name="firstWeight"/> times wider), all
    /// wrapped so nothing is cut.</summary>
    public static Grid Row(IReadOnlyList<string> cells, bool header = false, double firstWeight = 2, string style = "AppBodySmallTextStyle")
    {
        var g = new Grid { ColumnSpacing = 12 };
        for (var i = 0; i < cells.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? firstWeight : 1, GridUnitType.Star) });
            var t = Text(cells[i], header ? "AppCaptionTextStyle" : style, semiBold: header, select: !header);
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        return g;
    }

    /// <summary>A thin divider line between table rows.</summary>
    public static Border Divider() => new()
    {
        Height = 1,
        Background = (Brush)Application.Current.Resources["DividerBrush"],
    };

    public static Visibility Vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A NumberBox value as an int, or null when it is empty.</summary>
    public static int? IntOf(NumberBox box) => double.IsNaN(box.Value) ? null : (int)Math.Round(box.Value);

    public static double? DoubleOf(NumberBox box) => double.IsNaN(box.Value) ? null : box.Value;

    /// <summary>Asks Windows for a folder. Null when the user cancels.</summary>
    public static async Task<string?> PickFolderAsync()
    {
        if (App.MainWindow is not { } w) return null;
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, w.Hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    /// <summary>Asks Windows for a file of one of <paramref name="types"/> (".yaml"). Null when the user cancels.</summary>
    public static async Task<string?> PickFileAsync(params string[] types)
    {
        if (App.MainWindow is not { } w) return null;
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        foreach (var t in types) picker.FileTypeFilter.Add(t);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, w.Hwnd);
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }
}
