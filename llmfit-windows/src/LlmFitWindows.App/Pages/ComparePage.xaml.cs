using LlmFitWindows.App.Pages.Compare;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using static LlmFitWindows.App.Pages.Compare.PlanCompareUi;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// The Compare page: llmfit <c>diff</c>. Two named models (pickers search llmfit's catalogue with
/// <c>llmfit search</c>), or llmfit's auto-compare of the top N with its own <c>--fit</c>, <c>--sort</c> and
/// <c>-n</c>. The table is llmfit's diff text, cell for cell; the other diff --json fields sit under it.
/// <para>Route parameter: <c>compare:A|B</c> opens with both models and runs llmfit; <c>compare:A</c> fills the first
/// picker (<see cref="CompareRequest.RouteSeparator"/>).</para>
/// </summary>
public sealed partial class ComparePage : AppPageBase
{
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _searchCts;
    private CompareViewState _state = CompareViewState.Idle();
    private bool _loaded;
    private bool _filling;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _searchTimer;
    private AutoSuggestBox? _searchTarget;
    private Action<double>? _arrangeCharts;

    public ComparePage()
    {
        InitializeComponent();
        foreach (var f in CompareRequest.FitChoices) FitBox.Items.Add(f);
        foreach (var s in CompareRequest.SortChoices) SortBox.Items.Add(s);
        FitBox.SelectedIndex = 0;
        SortBox.SelectedIndex = 0;
        LimitBox.TextChanged += (_, _) => UpdateCommandText();
        FitBox.SelectionChanged += (_, _) => UpdateCommandText();
        SortBox.SelectionChanged += (_, _) => UpdateCommandText();
        PageColumn.SizeChanged += (_, e) => _arrangeCharts?.Invoke(e.NewSize.Width);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        var routed = CompareRequest.FromRouteParameter(Route?.Parameter);
        if (IsToolRun)
        {
            var state = CompareLoader.FromStateData(StateData);
            var req = state.Request.Auto || state.Request.ModelA is not null || state.Request.ModelB is not null ? state.Request : routed;
            FillInputs(req);
            Apply(state with { Request = req });
            IsReady = true;
            return;
        }
        FillInputs(routed);
        if (routed.IsComplete) _ = RunAsync(routed);
        else
        {
            Apply(CompareViewState.Idle(routed));
            IsReady = true;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        CancelRun();
        _searchCts?.Cancel();
        _searchTimer?.Stop();
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        switch (shortcut)
        {
            case AppShortcut.Search:
                (ModeChoice.SelectedIndex == 0 ? (Control)ModelABox : LimitBox).Focus(FocusState.Keyboard);
                return true;
            case AppShortcut.Refresh:
                if (IsToolRun) return false;
                StartFromInputs();
                return true;
            case AppShortcut.Cancel:
                if (_cts is null) return false;
                CancelRun();
                return true;
            default:
                return false;
        }
    }

    private void CancelRun()
    {
        _cts?.Cancel();
        _cts = null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Inputs

    private void FillInputs(CompareRequest r)
    {
        _filling = true;
        ModeChoice.SelectedIndex = r.Auto ? 1 : 0;
        ModelABox.Text = r.ModelA ?? "";
        ModelBBox.Text = r.ModelB ?? "";
        LimitBox.Text = r.Limit?.Text ?? "2";
        if (r.Fit is { } f && CompareRequest.FitChoices.Contains(f)) FitBox.SelectedItem = f;
        if (r.Sort is { } s && CompareRequest.SortChoices.Contains(s)) SortBox.SelectedItem = s;
        _filling = false;
        UpdateModePanels();
        UpdateCommandText();
    }

    private CompareRequest? RequestFromInputs()
    {
        if (ModeChoice.SelectedIndex == 1)
        {
            if (!CliInteger.TryRead(LimitBox.Text, 2, 20, out var limit)) return null;
            var fit = FitBox.SelectedItem as string;
            var sort = SortBox.SelectedItem as string;
            // An empty limit uses llmfit's default. Keep an entered limit as typed.
            return new CompareRequest
            {
                Auto = true,
                Limit = limit,
                Fit = fit == CompareRequest.FitChoices[0] ? null : fit,
                Sort = sort == CompareRequest.SortChoices[0] ? null : sort,
            };
        }
        return new CompareRequest { ModelA = Blank(ModelABox.Text), ModelB = Blank(ModelBBox.Text) };
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void UpdateModePanels()
    {
        if (NamedPanel is null || AutoPanel is null) return;
        var auto = ModeChoice.SelectedIndex == 1;
        NamedPanel.Visibility = auto ? Visibility.Collapsed : Visibility.Visible;
        AutoPanel.Visibility = auto ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows the llmfit command the Compare button runs.</summary>
    private void UpdateCommandText()
    {
        if (CommandText is null || ModelABox is null) return;
        var request = RequestFromInputs();
        if (request is null)
        {
            CommandText.Text = "";
            return;
        }
        var args = request.ToInvocation().ToArgumentList().Where(a => a is not "--no-dashboard" and not "--json" and not "--");
        CommandText.Text = "Runs: llmfit " + string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
    }

    private void ModeChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateModePanels();
        UpdateCommandText();
    }

    private void SwapButton_Click(object sender, RoutedEventArgs e)
    {
        (ModelABox.Text, ModelBBox.Text) = (ModelBBox.Text, ModelABox.Text);
        UpdateCommandText();
    }

    /// <summary>The terminal's <c>x</c>: clears the models chosen for comparison.</summary>
    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        CancelRun();
        ModelABox.Text = ModelBBox.Text = "";
        ModelABox.ItemsSource = ModelBBox.ItemsSource = null;
        InputHint.Visibility = Visibility.Collapsed;
        Apply(CompareViewState.Idle());
        ModelABox.Focus(FocusState.Keyboard);
    }

    private void CompareButton_Click(object sender, RoutedEventArgs e) => StartFromInputs();

    private void StatusView_ActionClicked(object? sender, EventArgs e) => StartFromInputs();

    private void StartFromInputs()
    {
        if (IsToolRun) return;
        var r = RequestFromInputs();
        if (r is null || !r.IsComplete)
        {
            InputHint.Text = r is null
                ? "Enter a whole number from 2 to 20 for how many models to compare."
                : "Choose two models to compare, or switch to llmfit's top models.";
            InputHint.Visibility = Visibility.Visible;
            // A rejected input replaces the request still running: its result must not appear under this hint.
            if (_cts is not null)
            {
                CancelRun();
                Apply(CompareViewState.Idle(r));
            }
            return;
        }
        InputHint.Visibility = Visibility.Collapsed;
        _ = RunAsync(r);
    }

    private async Task RunAsync(CompareRequest request)
    {
        CancelRun();
        var cts = new CancellationTokenSource();
        _cts = cts;
        Apply(CompareViewState.Loading(request));
        IsReady = true;
        try
        {
            var state = await CompareLoader.LoadAsync(EngineHost.Shared.Client, request, ct: cts.Token);
            if (!_loaded || cts.IsCancellationRequested) return;
            Apply(state);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "Compare: diff");
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            // Only a user's cancel (no newer run started) replaces the loading state.
            if (_loaded && _cts is null && cts.IsCancellationRequested && _state.Kind == CompareStateKind.Loading)
                Apply(new CompareViewState
                {
                    Kind = CompareStateKind.Problem,
                    Request = request,
                    Problem = new LlmFitProblem { Kind = ProblemKind.Cancelled, Title = "Cancelled", Body = "Stopped before llmfit finished." },
                });
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Model pickers: llmfit search

    private void ModelBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_filling) return;
        UpdateCommandText();
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || IsToolRun) return;
        _searchTarget = sender;
        _searchTimer ??= CreateSearchTimer();
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateSearchTimer()
    {
        var t = DispatcherQueue.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(300);
        t.IsRepeating = false;
        t.Tick += async (_, _) =>
        {
            if (_searchTarget is not { } box) return;
            _searchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _searchCts = cts;
            var query = box.Text;
            try
            {
                var v = await ModelPicker.SearchAsync(EngineHost.Shared.Client, query, ct: cts.Token);
                if (!_loaded || cts.IsCancellationRequested || box.Text != query) return;
                box.ItemsSource = v.Problem is null ? v.Items : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ErrorReporter.Report(ex, "Compare: model search");
            }
        };
        return t;
    }

    private void ModelBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is ModelSuggestion s) sender.Text = s.Name;
    }

    private void ModelBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is ModelSuggestion s) sender.Text = s.Name;
        if (ReferenceEquals(sender, ModelABox) && string.IsNullOrWhiteSpace(ModelBBox.Text)) ModelBBox.Focus(FocusState.Keyboard);
        else StartFromInputs();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing

    private void Apply(CompareViewState state)
    {
        _state = state;
        LoadingView.Visibility = state.Kind == CompareStateKind.Loading ? Visibility.Visible : Visibility.Collapsed;
        StatusView.Visibility = state.Kind is CompareStateKind.Idle or CompareStateKind.Problem ? Visibility.Visible : Visibility.Collapsed;
        ResultPanel.Visibility = state.Kind == CompareStateKind.Ready ? Visibility.Visible : Visibility.Collapsed;
        ResultPanel.Children.Clear();
        switch (state.Kind)
        {
            case CompareStateKind.Idle:
                StatusView.Glyph = "";
                StatusView.Title = "Choose two models";
                StatusView.Body = "Search llmfit's catalogue for two models, or switch to llmfit's top models, then choose Compare.";
                StatusView.ActionText = "";
                break;
            case CompareStateKind.Problem:
                ShowProblem(StatusView, state.Problem!, "Compare_Retry");
                break;
            case CompareStateKind.Ready:
                DrawResult(state);
                break;
        }
    }

    private void DrawResult(CompareViewState s)
    {
        var summary = Text(s.Summary, "AppBodyTextStyle", semibold: true);
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(summary, "Compare_Summary");
        ResultPanel.Children.Add(summary);
        if (!string.IsNullOrWhiteSpace(s.Stderr))
        {
            // llmfit succeeded but warned on stderr (for example a fallback it used): shown once, as Plan does.
            var warning = Text(s.Stderr.TrimEnd(), "AppBodySmallTextStyle");
            warning.Foreground = Brush("CautionTextBrush");
            AutomationProperties.SetLiveSetting(warning, AutomationLiveSetting.Polite);
            AutomationProperties.SetAutomationId(warning, "Compare_Warning");
            ResultPanel.Children.Add(warning);
        }
        if (s.OrderChanged)
            ResultPanel.Children.Add(Text("llmfit put the model that can run first: a model that cannot run is never the baseline.", "AppCaptionTextStyle"));

        // The table: llmfit's diff rows, then a legend.
        var table = Stack(12, ScrollTable(BuildTable(s, s.Rows, includeLinks: true), "Comparison table"), Text(CompareViewStateBuilder.DeltaLegend, "AppCaptionTextStyle"));
        ResultPanel.Children.Add(Card(table, "Comparison"));

        // Charts of llmfit's own values.
        var charts = new Grid { ColumnSpacing = 24, RowSpacing = 16 };
        var score = Bars("Score", s.Columns.Select((c, i) => Bar(c, s, "Score", i)).ToList(), 100);
        var tps = Bars("Baseline tok/s", s.Columns.Select((c, i) => Bar(c, s, "Baseline tok/s", i)).ToList());
        var mem = Bars("Memory %", s.Columns.Select((c, i) => Bar(c, s, "Memory %", i)).ToList(),
            Math.Max(100, s.Columns.Select((_, i) => Value(s, "Memory %", i)).DefaultIfEmpty(0).Max()));
        Place(charts, [score, tps, mem]);
        ResultPanel.Children.Add(Card(charts, "Charts of llmfit's values"));

        // Notes, then every other field of diff --json.
        if (s.Columns.Any(c => c.Notes.Count > 0))
        {
            var notes = Stack(8, Heading("llmfit's notes", 3));
            foreach (var c in s.Columns.Where(c => c.Notes.Count > 0))
            {
                notes.Children.Add(Text($"{c.Key}: {c.Name}", "AppBodySmallTextStyle", semibold: true));
                foreach (var n in c.Notes) notes.Children.Add(Text(n, "AppBodySmallSecondaryTextStyle"));
            }
            ResultPanel.Children.Add(Card(notes, "llmfit's notes"));
        }

        var more = new Expander
        {
            Header = "More fields from llmfit diff",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = ScrollTable(BuildTable(s, s.DetailRows, includeLinks: false), "More fields from llmfit diff"),
            IsExpanded = IsToolRun,
        };
        AutomationProperties.SetAutomationId(more, "Compare_MoreFields");
        ResultPanel.Children.Add(more);

        if (s.System.Count > 0)
            ResultPanel.Children.Add(Card(Stack(8, Heading("Scored against", 3), KeyValues(s.System, 160)), "Scored against"));
    }

    private static double Value(CompareViewState s, string label, int i)
    {
        var t = s.Rows.Single(r => r.Label == label).Cells[i].Text.TrimEnd('%');
        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static (string, double, string) Bar(CompareColumn c, CompareViewState s, string label, int i) =>
        ($"{c.Key}: {c.Name}", Value(s, label, i), s.Rows.Single(r => r.Label == label).Cells[i].Text);

    /// <summary>Lays charts out three across, or one per row when the column is narrow.</summary>
    private void Place(Grid g, IReadOnlyList<FrameworkElement> items)
    {
        void Arrange(double width)
        {
            var cols = width >= NarrowColumn ? items.Count : 1;
            g.ColumnDefinitions.Clear();
            g.RowDefinitions.Clear();
            for (var c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var r = 0; r < (items.Count + cols - 1) / cols; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < items.Count; i++)
            {
                Grid.SetColumn(items[i], i % cols);
                Grid.SetRow(items[i], i / cols);
            }
        }
        foreach (var i in items) g.Children.Add(i);
        Arrange(PageColumn.ActualWidth);
        _arrangeCharts = Arrange;
    }

    private static ScrollViewer ScrollTable(Grid table, string name)
    {
        // Room under the last row for the overlay scroll bar.
        table.Margin = new Thickness(0, 0, 0, 16);
        var scroller = new ScrollViewer
        {
            Content = table,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        AutomationProperties.SetName(scroller, name);
        // A scroller gives its content unlimited width, so the table would grow to its longest name. Fill the
        // visible width instead, never narrower than the readable minimum, so names wrap and scrolling starts only
        // when the minimum columns do not fit.
        scroller.SizeChanged += (_, e) => table.Width = Math.Max(table.MinWidth, e.NewSize.Width);
        return scroller;
    }

    /// <summary>One label column, then one column per model in the same scroller as its header.</summary>
    private Grid BuildTable(CompareViewState s, IReadOnlyList<CompareRow> rows, bool includeLinks)
    {
        var g = new Grid { ColumnSpacing = 16 };
        const double labelWidth = 150;
        const double modelWidth = 180;
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        foreach (var _ in s.Columns)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = modelWidth });
        g.MinWidth = labelWidth + (modelWidth + g.ColumnSpacing) * s.Columns.Count;
        AutomationProperties.SetName(g, includeLinks ? "llmfit diff" : "More fields from llmfit diff");
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < s.Columns.Count; i++)
        {
            var c = s.Columns[i];
            var head = Stack(4, Text(c.Key, "AppCaptionTextStyle", semibold: true));
            var name = Text(c.Name, "AppBodyTextStyle", semibold: true);
            AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
            head.Children.Add(name);
            head.Children.Add(Text(c.Provider, "AppCaptionTextStyle"));
            if (includeLinks)
            {
                var open = new HyperlinkButton { Content = "Model details", Padding = new Thickness(0), Tag = c.Name };
                AutomationProperties.SetAutomationId(open, $"Compare_Open_{c.Key}");
                AutomationProperties.SetName(open, $"Model details for {c.Name}");
                open.Click += (o, _) => { if (!IsToolRun && (o as FrameworkElement)?.Tag is string n) OpenModel(n); };
                head.Children.Add(open);
            }
            head.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetColumn(head, i + 1);
            g.Children.Add(head);
        }
        var r = 1;
        foreach (var row in rows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var divider = new Border { BorderBrush = Brush("DividerBrush"), BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false };
            Grid.SetRow(divider, r);
            Grid.SetColumnSpan(divider, s.Columns.Count + 1);
            g.Children.Add(divider);
            var label = Text(row.Label, "AppBodySmallSecondaryTextStyle", semibold: true);
            label.Margin = new Thickness(0, 10, 0, 10);
            AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level3);
            if (row.Help is { } help) ToolTipService.SetToolTip(label, help);
            Grid.SetRow(label, r);
            g.Children.Add(label);
            for (var i = 0; i < row.Cells.Count; i++)
            {
                var cell = row.Cells[i];
                FrameworkElement el = row.Label == "Fit" ? FitBadge(s.Columns[i].Fit, cell.Text) : CellText(cell);
                el.Margin = new Thickness(0, 10, 0, 10);
                el.VerticalAlignment = VerticalAlignment.Top;
                AutomationProperties.SetName(el, $"{row.Label}, {s.Columns[i].Key}: {cell.CliText}");
                Grid.SetRow(el, r);
                Grid.SetColumn(el, i + 1);
                g.Children.Add(el);
            }
            r++;
        }
        return g;
    }

    private static TextBlock CellText(CompareCell cell)
    {
        var t = new TextBlock { Style = Style("AppBodySmallTextStyle"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        t.Inlines.Add(new Run { Text = cell.Text });
        if (cell.Delta is not null || cell.Hint is DeltaHint.Up or DeltaHint.Down)
        {
            var tone = cell.Tone switch
            {
                DeltaTone.Good => Brush("PositiveTextBrush"),
                DeltaTone.Warning => Brush("CautionTextBrush"),
                _ => Brush("TextSecondaryBrush"),
            };
            var arrow = cell.Hint switch { DeltaHint.Up => " ↑", DeltaHint.Down => " ↓", _ => "" };
            var text = (cell.Delta is null ? "" : " " + cell.Delta) + arrow;
            t.Inlines.Add(new Run { Text = text, Foreground = tone, FontWeight = FontWeights.SemiBold });
        }
        return t;
    }
}
