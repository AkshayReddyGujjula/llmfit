using System.Text.Json;
using LlmFitWindows.App.Navigation;
using LlmFitWindows.App.Snapshots;
using LlmFitWindows.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LlmFitWindows.App.Pages;

/// <summary>The keyboard shortcuts the shell catches and offers to the current page.</summary>
public enum AppShortcut
{
    /// <summary>Ctrl+E or Ctrl+F: move to the page's search box.</summary>
    Search,
    /// <summary>F5: run llmfit again for this page.</summary>
    Refresh,
    /// <summary>Esc: cancel the running llmfit command.</summary>
    Cancel,
}

/// <summary>Base class for every page (see UI-GUIDE.md).
/// <list type="bullet">
/// <item>Set <see cref="IsReady"/> = true once the page shows what it should, including a loading, empty or error
/// state. The snapshot tool waits for it (up to 20 s), then 0.5 s more.</item>
/// <item><see cref="Route"/> holds the route and its parameter (the model name on ModelDetail).</item>
/// <item><see cref="State"/> is the UI walk state for this page in a snapshot or --state run, else null.</item>
/// <item>Override <see cref="HandleShortcut"/> to take a keyboard shortcut; return true only if the page used it.</item>
/// </list></summary>
public abstract partial class AppPageBase : Page
{
    private bool _isReady;

    /// <summary>The route this page was opened with.</summary>
    public RouteArgs? Route { get; private set; }

    /// <summary>True when the page's content for the current state is on screen.</summary>
    public bool IsReady
    {
        get => _isReady;
        protected set
        {
            if (_isReady == value) return;
            _isReady = value;
            ReadyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ReadyChanged;

    /// <summary>The UI walk state for this page (snapshot and --state runs), or null. When it is set, draw the page from
    /// <see cref="StateData"/> and never run llmfit.</summary>
    public static UiState? State => App.State;

    /// <summary>The state's "data" object, or null.</summary>
    public static JsonElement? StateData => App.State?.Data;

    /// <summary>True in snapshot, walk and --state runs: no browser, no real llmfit work.</summary>
    public static bool IsToolRun => App.Options.IsToolRun;

    /// <summary>Opens the model detail page for one model (the name exactly as llmfit prints it).</summary>
    public static void OpenModel(string modelName) => App.MainWindow?.Navigate(AppPage.ModelDetail, modelName);

    protected AppPageBase()
    {
        // Page margin: 32 px, 24 px when the window is under 1000 px wide.
        SizeChanged += (_, _) => ApplyPageMargin();
        Loaded += (_, _) => ApplyPageMargin();
    }

    /// <summary>True when the window is under 1000 logical px wide (narrow layout: 24 px margins).</summary>
    public bool IsNarrowWindow => (XamlRoot?.Size.Width ?? ActualWidth) < NarrowWindowWidth;

    private const double NarrowWindowWidth = 1000;

    /// <summary>The page margin for the current window width: <c>PageMargin</c> (32), or <c>PageMarginNarrow</c> (24).</summary>
    public Thickness PageMargin =>
        (Thickness)Application.Current.Resources[IsNarrowWindow ? "PageMarginNarrow" : "PageMargin"];

    /// <summary>The page's main column, centred in <paramref name="width"/> (the area right of the menu): at most
    /// <paramref name="maxWidth"/> wide and at least <paramref name="sideMargin"/> from each side. Returns the column
    /// width and the equal space left and right of it. Pages with their own layout use it to line up with the rest.</summary>
    public static (double Column, double Side) CentreColumn(double width, double maxWidth, double sideMargin)
    {
        if (width <= 0 || double.IsNaN(width)) return (double.NaN, sideMargin);
        var column = Math.Max(0, width - 2 * sideMargin);
        if (!double.IsNaN(maxWidth) && !double.IsInfinity(maxWidth) && maxWidth > 0) column = Math.Min(column, maxWidth);
        column = Math.Floor(column);
        return (column, (width - column) / 2);
    }

    /// <summary>The page's main column, which the snapshot tool checks (centred, nothing past its edges). By default the
    /// content of the page's <c>PageScrollViewerStyle</c> scroll area; pages with their own layout override it.</summary>
    public virtual FrameworkElement? LayoutColumn
    {
        get
        {
            var content = PageScrollViewers().Select(s => s.Content).OfType<FrameworkElement>().FirstOrDefault();
            // A plain wrapper (a Grid around one MaxWidth column): measure the column.
            if (content is Panel { Children.Count: 1 } wrap && double.IsInfinity(content.MaxWidth) &&
                wrap.Children[0] is FrameworkElement inner && !double.IsInfinity(inner.MaxWidth))
                return inner;
            return content;
        }
    }

    private IEnumerable<ScrollViewer> PageScrollViewers()
    {
        if (Application.Current.Resources["PageScrollViewerStyle"] is not Style style) yield break;
        if (Content is ScrollViewer sv && sv.Style == style) yield return sv;
        else if (Content is Panel p)
            foreach (var child in p.Children)
                if (child is ScrollViewer c && c.Style == style) yield return c;
    }

    private readonly HashSet<ScrollViewer> _watched = [];

    private void ApplyPageMargin()
    {
        foreach (var sv in PageScrollViewers().ToList()) ApplyColumn(sv);
    }

    /// <summary>The shared page column. The scroll content (the page's column, with its own <c>MaxWidth</c>) gets an exact
    /// <c>Width</c> and its side margins take the rest in two equal halves (at least the page margin), so the column is
    /// centred right of the menu, with the menu open or closed.
    /// <para>Why an exact Width: a ScrollViewer centres content narrower than its viewport by the content's desired
    /// width, but a Stretch panel with a MaxWidth is drawn at its MaxWidth, so it would hang off to the right.</para>
    /// Top and bottom margins go on the content (a ScrollViewer's own top and bottom padding is not part of the scroll
    /// extent, so the page's end could never scroll into view). Page code must not set that content's Margin or Width.</summary>
    private void ApplyColumn(ScrollViewer s)
    {
        if (_watched.Add(s)) s.SizeChanged += (_, _) => ApplyColumn(s);
        var margin = PageMargin;
        var width = s.ActualWidth > 0 ? s.ActualWidth : ActualWidth;
        if (s.Content is not FrameworkElement content)
        {
            s.Padding = new Thickness(margin.Left, 0, margin.Right, 0);
            return;
        }
        var (column, side) = CentreColumn(width, content.MaxWidth, margin.Left);
        s.Padding = new Thickness(0);
        content.Width = column;
        content.Margin = new Thickness(side, margin.Top, side, margin.Bottom);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        Route = e.Parameter as RouteArgs;
        base.OnNavigatedTo(e);
    }

    /// <summary>Adds a close check (see <see cref="App.AddCloseCheck"/>) while this page is shown: from Loaded to
    /// Unloaded, so a page visited again and again leaves exactly one. Call it once, in the constructor.</summary>
    protected void AddCloseCheckWhileShown(Func<string?> whatIsStillRunning) => WhileShown(() => App.AddCloseCheck(whatIsStillRunning));

    /// <summary>Adds a shutdown step (see <see cref="App.AddShutdownStep"/>) while this page is shown. Call it once, in
    /// the constructor.</summary>
    protected void AddShutdownStepWhileShown(Func<Task> step) => WhileShown(() => App.AddShutdownStep(step));

    private void WhileShown(Func<IDisposable> register)
    {
        IDisposable? registration = IsLoaded ? register() : null;
        Loaded += (_, _) => registration ??= register();
        Unloaded += (_, _) => { registration?.Dispose(); registration = null; };
    }

    /// <summary>A keyboard shortcut was pressed while this page is shown. Return true if the page handled it.</summary>
    public virtual bool HandleShortcut(AppShortcut shortcut) => false;
}
