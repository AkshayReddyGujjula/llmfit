using LlmFitWindows.App.Themes;
using LlmFitWindows.App.Pages.GetModels;
using LlmFitWindows.App.Controls;
using LlmFitWindows.Core;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static LlmFitWindows.App.Pages.GetModels.PageLayout;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// The Benchmark page: <c>llmfit bench --json</c> (speed, quality by role with the routing matrix, or the tool-call
/// probe) against servers that already run (the app's own one from Get models included), with Cancel. llmfit prints its document only at the end, so the running
/// state shows indeterminate progress. The work lives in <see cref="BenchmarkSession.Shared"/>.
/// In UI walk runs the page draws <see cref="AppPageBase.StateData"/> and never runs llmfit.
/// </summary>
public sealed partial class BenchmarkPage : AppPageBase
{
    private BenchmarkSession? _session;
    private BenchmarkViewState _last = new();
    private bool _loaded;
    private bool _prefilled;
    private int _renderQueued;
    private int _tileColumns;
    /// <summary>Start was pressed here, until the end is there: the running card and then the end are brought into view, once each.</summary>
    private (bool Pressed, bool RunningShown) _start;
    private AnswerView? _answer;
    /// <summary>The app's server whose address the form was given, so it is filled in once and taken out when it ends.</summary>
    private BenchServer? _filled;

    public BenchmarkPage()
    {
        InitializeComponent();
        PageColumn.SizeChanged += (_, e) => Relayout(e.NewSize.Width);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        try
        {
            if (IsToolRun)
            {
                var state = BenchmarkStateData.FromJson(StateData);
                Prefill(state.Request with { Model = state.Request.Model ?? Route?.Parameter }, state.Server);
                Render(state);
                IsReady = true;
                return;
            }
            _session = BenchmarkSession.Shared;
            _session.Changed += OnSessionChanged;
            var live = _session.State;
            Prefill(_session.FormFor(Route?.Parameter), live.Server);
            Render(live);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "Benchmark: load");
        }
        IsReady = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        if (_session is not null)
        {
            _session.Changed -= OnSessionChanged;
            if (_session.State.Phase != BenchPhase.Running && TryBuildRequest(out var form, out _)) _session.KeepForm(form!);
        }
        _session = null;
    }

    private void OnSessionChanged()
    {
        if (Interlocked.Exchange(ref _renderQueued, 1) != 0) return;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            Volatile.Write(ref _renderQueued, 0);
            if (_loaded && _session is { } s) Render(s.State);
        }))
        {
            Volatile.Write(ref _renderQueued, 0);
        }
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        if (shortcut != AppShortcut.Cancel || _session is not { } s || s.State.Phase != BenchPhase.Running) return false;
        s.Cancel();
        return true;
    }

    // ---------------- form ----------------

    private void Prefill(BenchmarkRequest r, BenchServer? server)
    {
        if (_prefilled) return;
        _prefilled = true;
        if (server?.IsUsedBy(r) == true) _filled = server;
        ModeButtons.SelectedIndex = (int)r.Mode;
        AllBox.IsChecked = r.All;
        ModelBox.Text = r.Model ?? "";
        SelectProvider(r.Provider);
        UrlBox.Text = r.Url ?? "";
        RunsBox.Text = r.RunsU32?.ToString(System.Globalization.CultureInfo.InvariantCulture)
            ?? r.Runs?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        RolesBox.Text = string.Join(",", r.Roles);
        ConfigBox.Text = r.QualityConfig ?? "";
        SkipBox.Text = string.Join(",", r.Skip);
        StoreBox.Text = r.ResultsDir ?? "";
        RoutingBox.IsChecked = r.Routing;
        UpdateFormFor();
    }

    private void SelectProvider(string? provider)
    {
        var idx = provider is null ? 0
            : ProviderBox.Items.OfType<string>().ToList().FindIndex(p => p.Equals(provider, StringComparison.OrdinalIgnoreCase));
        ProviderBox.SelectedIndex = idx < 0 ? 0 : idx;
    }

    /// <summary>True when the form points at the app's own server.</summary>
    private bool FormUses(BenchServer server) => server.IsUsedBy(new BenchmarkRequest
    {
        Mode = Mode, All = AllBox.IsChecked == true, Provider = ProviderBox.SelectedItem as string, Url = UrlBox.Text,
    });

    private void FillServer(BenchServer server)
    {
        _filled = server;
        AllBox.IsChecked = false;
        SelectProvider(BenchServer.Provider);
        UrlBox.Text = server.Url ?? "";
        ModelBox.Text = "";
    }

    /// <summary>When the app's server becomes ready while this page is open, its address goes in (unless the user
    /// chose another server); when it ends, the address comes out again if it is still there.</summary>
    private void FollowServer(BenchmarkViewState s)
    {
        if (IsToolRun || s.Phase == BenchPhase.Running) return;
        if (s.Server is { Ready: true } server)
        {
            if (_filled == server) return;
            // "Every model on every server" does not count for tool calls: that box is hidden there.
            var all = AllBox.IsChecked == true && Mode != BenchMode.ToolCalls;
            if (ProviderBox.SelectedIndex <= 0 && !all) FillServer(server);
            else _filled = server;
        }
        else if (_filled is { } old)
        {
            _filled = null;
            if (!FormUses(old)) return;
            SelectProvider(null);
            UrlBox.Text = "";
        }
    }

    private void RenderServerCard(BenchServer? server)
    {
        var ready = server is { Ready: true };
        var uses = ready && FormUses(server!);
        ServerHeading.Text = server is null ? "A model server must be running"
            : !ready ? "The model server from Get models is starting"
            : server.Port is null ? "The model server from Get models is running"
            : $"The model server from Get models is running on port {server.Port}";
        ServerText.Text = server is null ? "Start one on the Get models page, or open Ollama or LM Studio."
            : !ready ? "You can start the benchmark when the server runs."
            : uses ? "The server and its address are filled in below. You can leave the model empty: llmfit asks the server which model it runs."
            : "The options below do not point at it. Choose Use this server to measure it.";
        UseServerButton.Visibility = Vis(ready && !uses);
        UseServerButton.IsEnabled = _last.Phase != BenchPhase.Running; // the form of a running benchmark stays as it was started
        GetModelsButton.Content = server is null ? "Start one on Get models" : "Show it on Get models";
    }

    private void UseServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun && _last.Server is { Ready: true } server) FillServer(server);
    }

    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e) { if (_prefilled) RenderServerCard(_last.Server); }

    private BenchMode Mode => ModeButtons.SelectedIndex switch { 1 => BenchMode.Quality, 2 => BenchMode.ToolCalls, _ => BenchMode.Throughput };

    /// <summary>Shows only the options llmfit uses for the chosen kind.</summary>
    private void UpdateFormFor()
    {
        var mode = Mode;
        var all = AllBox.IsChecked == true && mode != BenchMode.ToolCalls;
        var provider = ProviderBox.SelectedItem as string;
        var explicitProvider = !all && !string.IsNullOrWhiteSpace(provider)
            && !provider.Equals("auto", StringComparison.OrdinalIgnoreCase);
        AllBox.Visibility = Vis(mode != BenchMode.ToolCalls);
        ModelPanel.Visibility = Vis(!all);
        ProviderPanel.Visibility = Vis(!all);
        UrlPanel.Visibility = Vis(!all);
        UrlBox.IsEnabled = explicitProvider;
        UrlHint.Visibility = Vis(!all && !explicitProvider);
        RunsPanel.Visibility = Vis(mode != BenchMode.Quality);
        RolesPanel.Visibility = Vis(mode == BenchMode.Quality);
        ConfigPanel.Visibility = Vis(mode == BenchMode.Quality);
        RoutingBox.Visibility = Vis(mode == BenchMode.Quality);
        SkipPanel.Visibility = Vis(all && mode == BenchMode.Quality);
        StorePanel.Visibility = Vis(mode == BenchMode.Throughput);
        RenderServerCard(_last.Server);
        Relayout(PageColumn.ActualWidth);
    }

    private void ModeButtons_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) UpdateFormFor(); }

    private void AllBox_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) UpdateFormFor(); }

    private void ProviderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        // The address the app filled in is its own server's: no other kind of server answers there.
        if (_filled is { Url: { } own } && UrlBox.Text == own && ProviderBox.SelectedItem as string != BenchServer.Provider) UrlBox.Text = "";
        UpdateFormFor();
    }

    private static IReadOnlyList<string> CommaList(string text) =>
        text.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    private bool TryBuildRequest(out BenchmarkRequest? request, out string? error)
    {
        request = null;
        error = null;
        var mode = Mode;
        var all = AllBox.IsChecked == true && mode != BenchMode.ToolCalls;
        var provider = all ? null : ProviderBox.SelectedItem as string;
        var explicitProvider = !all && !string.IsNullOrWhiteSpace(provider)
            && !provider.Equals("auto", StringComparison.OrdinalIgnoreCase);
        if (explicitProvider)
        {
            try { _ = BenchmarkAddress.Clean(UrlBox.Text); }
            catch (FormatException ex) { error = ex.Message; return false; }
        }
        ulong? runs = null;
        if (mode != BenchMode.Quality && !CliNumber.TryParseUnsigned(RunsBox.Text, 1, uint.MaxValue, out runs, out error, "Number of runs"))
            return false;
        request = new BenchmarkRequest
        {
            Mode = mode,
            All = all,
            Model = all ? null : ModelBox.Text,
            Provider = provider,
            Url = explicitProvider ? UrlBox.Text : null,
            RunsU32 = runs is { } r ? (uint)r : null,
            Routing = mode == BenchMode.Quality && RoutingBox.IsChecked == true,
            Roles = mode == BenchMode.Quality ? CommaList(RolesBox.Text) : [],
            QualityConfig = mode == BenchMode.Quality ? ConfigBox.Text : null,
            Skip = all && mode == BenchMode.Quality ? CommaList(SkipBox.Text) : [],
            ResultsDir = mode == BenchMode.Throughput ? StoreBox.Text : null,
        };
        return true;
    }

    private void Relayout(double width)
    {
        if (width <= 0 || double.IsNaN(width)) return;
        var cells = new FrameworkElement[] { ModelPanel, ProviderPanel, UrlPanel, RunsPanel, RolesPanel, ConfigPanel, SkipPanel, StorePanel }
            .Where(c => c.Visibility == Visibility.Visible).ToList();
        foreach (var c in new FrameworkElement[] { ModelPanel, ProviderPanel, UrlPanel, RunsPanel, RolesPanel, ConfigPanel, SkipPanel, StorePanel })
            if (c.Visibility != Visibility.Visible) { Grid.SetRow(c, 0); Grid.SetColumn(c, 0); }
        Flow(SetupGrid, cells, width < 640 ? 1 : 2);
        var cols = width >= 900 ? 5 : width >= 560 ? 3 : width >= 360 ? 2 : 1;
        if (cols != _tileColumns)
        {
            _tileColumns = cols;
            if (_last is { Phase: BenchPhase.Done, Problem: BenchProblem.None }) RenderResult(_last);
        }
    }

    // ---------------- render ----------------

    private void Render(BenchmarkViewState s)
    {
        _last = s;
        var running = s.Phase == BenchPhase.Running;
        FollowServer(s);
        ServerCard.Visibility = Vis(s.ShowServerNote);
        RenderServerCard(s.Server);
        // Only this page starts bench, so a running bench is this page's; any other busy reason is another page's task.
        // The card above says it when the server is still starting.
        if (s.Busy is not null && !running && s.Server is not { Ready: false }) BusyBar.Show(NoticeKind.Info, "One task at a time", s.Busy);
        else BusyBar.Hide();
        StartButton.IsEnabled = s.Busy is null;
        ToolTipService.SetToolTip(StartButton, s.Busy);
        CancelButton.Visibility = Vis(running);
        if (!string.IsNullOrEmpty(s.StartNotice)) StartBar.Show(NoticeKind.Warning, "The benchmark did not start", s.StartNotice);
        else StartBar.Hide();

        RunningCard.Visibility = Vis(running);

        CommandText.Text = s.CommandText is null ? "" : "llmfit command: " + s.CommandText;
        CommandText.Visibility = Vis(s.CommandText is not null);

        EndBar.Hide();
        ProblemView.Visibility = Visibility.Collapsed;
        ProblemSurface.Visibility = Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Collapsed;
        switch (s.Phase)
        {
            case BenchPhase.Cancelled:
                EndBar.Show(NoticeKind.Info, "Benchmark cancelled", s.Message);
                break;
            case BenchPhase.Failed:
                ShowProblem(s);
                break;
            case BenchPhase.Done when s.Problem == BenchProblem.NoResults:
                ShowProblem(s);
                break;
            case BenchPhase.Done:
                RenderResult(s);
                break;
        }
        BringIntoView(s);
    }

    private void BringIntoView(BenchmarkViewState s)
    {
        if (!_start.Pressed) return;
        var refused = !string.IsNullOrEmpty(s.StartNotice);
        if (s.Phase == BenchPhase.Running && !refused)
        {
            if (!_start.RunningShown) _answer?.Show(RunningCard);
            _start.RunningShown = true;
            return;
        }
        _start = default;
        _answer?.Show(refused ? StartBar
            : s.Phase == BenchPhase.Cancelled ? EndBar
            : ProblemView.Visibility == Visibility.Visible ? ProblemView : ResultPanel);
    }

    private void ShowProblem(BenchmarkViewState s)
    {
        (ProblemView.Glyph, ProblemView.Title) = s.Problem switch
        {
            BenchProblem.ProviderNotRunning => ("\uE774", "Model server unavailable"),
            BenchProblem.ModelNotFound => ("\uE721", "The server does not have that model"),
            BenchProblem.BadOptions => ("\uE783", "llmfit did not accept these options"),
            BenchProblem.NoResults => ("\uE9D9", "llmfit returned no results"),
            BenchProblem.ServerStopped => ("\uE774", "The model server stopped"),
            _ => ("\uE783", "The benchmark did not finish"),
        };
        var ours = s.Problem is BenchProblem.NoResults or BenchProblem.ServerStopped; // the app's own sentence
        ProblemView.Body = ours ? s.Message ?? "" : s.Advice is { } advice ? $"{advice}\n\nllmfit said:" : "llmfit said:";
        ProblemView.Visibility = Visibility.Visible;
        var lines = s.ErrorLines.Count > 0 ? string.Join("\n", s.ErrorLines) : ours ? "" : s.Message ?? "";
        ProblemText.Text = lines;
        ProblemSurface.Visibility = Vis(lines.Length > 0);
    }

    private void RenderResult(BenchmarkViewState s)
    {
        ResultPanel.Children.Clear();
        ResultPanel.Visibility = Visibility.Visible;
        var d = s.Document;
        if (d is null) return;
        var heading = Text("Result", "AppSubtitleTextStyle");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        ResultPanel.Children.Add(heading);
        if (!string.IsNullOrEmpty(s.Message)) ResultPanel.Children.Add(Text(s.Message, "AppBodySmallTextStyle", select: true));

        if (d.Result is { } one) ResultPanel.Children.Add(ThroughputCard(one));
        foreach (var r in d.Results ?? []) ResultPanel.Children.Add(ThroughputCard(r));
        foreach (var q in d.QualityResults ?? []) ResultPanel.Children.Add(QualityCard(q));
        if (d.Routing is { Count: > 0 } routing) ResultPanel.Children.Add(RoutingCard(routing, d.RunnerUps ?? []));
        if (d.Verdict is not null) ResultPanel.Children.Add(ToolProbeCard(d));
        if (s.SavedNote is { } note) ResultPanel.Children.Add(Text(note, "AppBodySmallSecondaryTextStyle", select: true));
    }

    /// <summary>A count, as llmfit gave it. Measured values go through <see cref="One"/> and <see cref="Whole"/>.</summary>
    private static string N(LlmNumber? n) => LlmNumber.Show(n);

    private static string One(LlmNumber? n) => BenchText.OneDecimal(n);

    private static string Whole(LlmNumber? n) => BenchText.Whole(n);

    private static Border Card(UIElement content) => new()
    {
        Style = (Style)Application.Current.Resources["CardBorderLargeStyle"],
        Child = content,
    };

    private static TextBlock CardHeading(string text)
    {
        var t = Text(text, "AppBodyTextStyle", semiBold: true, select: true);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level3);
        return t;
    }

    private Grid Tiles(params MetricTile[] tiles)
    {
        var g = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        foreach (var t in tiles) g.Children.Add(t);
        Flow(g, tiles, Math.Max(1, Math.Min(_tileColumns == 0 ? 3 : _tileColumns, tiles.Length)));
        return g;
    }

    private static MetricTile Tile(string label, string value, string unit = "", string note = "") =>
        new() { Label = label, Value = value, Unit = unit, Note = note };

    private Border ThroughputCard(BenchResult r)
    {
        var p = new StackPanel { Spacing = 12 };
        p.Children.Add(CardHeading($"{ModelLabel.Short(r.Model) ?? "-"} via {r.Provider ?? "-"}"));
        var sum = r.Summary;
        p.Children.Add(Tiles(
            Tile("Speed", One(sum?.AvgTps), "tok/s avg", $"{One(sum?.MinTps)} min / {One(sum?.MaxTps)} max"),
            Tile("First token", Whole(sum?.AvgTtftMs), sum?.AvgTtftMs is null ? "" : "ms avg", sum?.AvgTtftMs is null ? "n/a (streaming required)" : ""),
            Tile("Latency", Whole(sum?.AvgTotalMs), "ms avg"),
            Tile("Output", Whole(sum?.AvgOutputTokens), "tokens avg"),
            Tile("Runs", N(sum?.NumRuns))));

        var runs = r.Runs ?? [];
        if (runs.Count > 0)
        {
            var table = new StackPanel { Spacing = 6 };
            table.Children.Add(Row(["Run", "Speed (tok/s)", "", "First token (ms)", "Latency (ms)", "Prompt tokens", "Output tokens"], header: true, firstWeight: 0.6));
            var max = runs.Select(x => x.Tps?.Value ?? 0).DefaultIfEmpty(0).Max();
            for (var i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                table.Children.Add(Divider());
                var row = Row([(i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), One(run.Tps), "", Whole(run.TtftMs), Whole(run.TotalMs), N(run.PromptTokens), N(run.OutputTokens)], firstWeight: 0.6);
                var bar = Bar(run.Tps?.Value ?? 0, max);
                Grid.SetColumn(bar, 2);
                row.Children.Add(bar);
                table.Children.Add(row);
            }
            var exp = new Expander
            {
                Header = $"Each counted run ({runs.Count})",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = table,
                IsExpanded = true,
            };
            p.Children.Add(exp);
        }
        return Card(p);
    }

    /// <summary>A bar for one run's speed next to the fastest run, drawn with two star columns (no number is made).</summary>
    private static Grid Bar(double value, double max)
    {
        var g = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(4) };
        g.Fill("MeterTrackBrush");
        var v = Math.Max(0, value);
        var rest = Math.Max(0, max - v);
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(v <= 0 ? 0.0001 : v, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rest <= 0 ? 0.0001 : rest, GridUnitType.Star) });
        g.Children.Add(new Border { CornerRadius = new CornerRadius(4) }.Fill("AccentBrush"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(g, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return g;
    }

    private Border QualityCard(QualityResult q)
    {
        var p = new StackPanel { Spacing = 12 };
        p.Children.Add(CardHeading($"{ModelLabel.Short(q.Model) ?? "-"} via {q.Provider ?? "-"}"));
        p.Children.Add(Tiles(
            Tile("Quality", One(q.OverallQuality), "of 10"),
            Tile("Speed", One(q.OverallSpeed), "t/s"),
            Tile("Composite", One(q.OverallComposite))));
        var roles = q.Roles ?? [];
        if (roles.Count > 0)
        {
            var table = new StackPanel { Spacing = 6 };
            table.Children.Add(Row(["Role", "Quality", "Speed (t/s)", "Composite", "Tests"], header: true));
            foreach (var r in roles)
            {
                table.Children.Add(Divider());
                table.Children.Add(Row([r.Role ?? "-", One(r.Quality), One(r.Speed), One(r.Composite), N(r.TestCount)]));
            }
            p.Children.Add(table);
        }
        var tests = q.TestResults ?? [];
        if (tests.Count > 0)
        {
            var list = new StackPanel { Spacing = 10 };
            foreach (var t in tests)
            {
                var item = new StackPanel { Spacing = 2 };
                item.Children.Add(Text($"{t.TestName ?? "-"} ({t.Role ?? "-"})", "AppBodySmallTextStyle", semiBold: true, select: true));
                item.Children.Add(Text(
                    $"Quality {One(t.Quality)} · {One(t.TokPerSec)} tok/s · Composite {One(t.Composite)} · First token {Whole(t.TtftMs)} ms · {One(t.WallTimeSec)} s · {N(t.EvalTokens)} tokens",
                    "AppCaptionTextStyle", select: true));
                if (!string.IsNullOrEmpty(t.Error)) item.Children.Add(Text("Error: " + t.Error, "AppBodySmallTextStyle", select: true));
                if (!string.IsNullOrEmpty(t.ResponsePreview))
                    item.Children.Add(new Border
                    {
                        Style = (Style)Resources["CodeSurfaceStyle"],
                        Child = new TextBlock { Style = (Style)Resources["CodeTextStyle"], Text = t.ResponsePreview },
                    });
                list.Children.Add(item);
            }
            p.Children.Add(new Expander
            {
                Header = $"Each test ({tests.Count})",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = list,
            });
        }
        return Card(p);
    }

    private static Border RoutingCard(IReadOnlyList<RoutingPick> routing, IReadOnlyList<RoutingPick> runnerUps)
    {
        var p = new StackPanel { Spacing = 8 };
        p.Children.Add(CardHeading("Routing matrix"));
        p.Children.Add(Row(["Role", "Best model", "Quality", "Speed (t/s)", "Composite"], header: true));
        foreach (var r in routing)
        {
            p.Children.Add(Divider());
            p.Children.Add(Row([r.Role ?? "-", ModelLabel.Short(r.Model) ?? "-", One(r.Quality), One(r.Speed), One(r.Composite)]));
        }
        if (runnerUps.Count > 0)
        {
            p.Children.Add(Text("Runner-ups", "AppBodySmallTextStyle", semiBold: true));
            p.Children.Add(Row(["Role", "Model", "Quality", "Speed (t/s)", "Composite", "Note"], header: true));
            foreach (var r in runnerUps)
            {
                p.Children.Add(Divider());
                p.Children.Add(Row([r.Role ?? "-", ModelLabel.Short(r.Model) ?? "-", One(r.Quality), One(r.Speed), One(r.Composite), r.Note ?? "-"]));
            }
        }
        return Card(p);
    }

    private static Border ToolProbeCard(BenchDocument d)
    {
        var attempts = d.Attempts ?? [];
        var p = new StackPanel { Spacing = 8 };
        p.Children.Add(CardHeading($"{ModelLabel.Short(d.Model) ?? "-"} ({d.Provider ?? "-"}): tool calls {d.Verdict}"));
        p.Children.Add(Text($"{N(d.Passed)}/{attempts.Count} attempts returned a usable call", "AppBodyTextStyle", select: true));
        for (var i = 0; i < attempts.Count; i++)
            p.Children.Add(Text($"Attempt {i + 1}: {attempts[i]}", "AppBodySmallSecondaryTextStyle", select: true));
        return Card(p);
    }

    // ---------------- actions ----------------

    private void GetModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        GetModelsPage.OpenAtRunCard = true;
        App.MainWindow?.Navigate(AppPage.GetModels);
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun || _session is not { } s) return;
        _start = (true, false);
        (_answer ??= new(Scroller)).Press();
        if (!TryBuildRequest(out var request, out var error))
        {
            s.SetStartNotice(error);
            return;
        }
        try { await s.StartAsync(request!); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "Benchmark: start"); }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _session?.Cancel();
    }

    private async void ConfigBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        try { if (await PickFileAsync(".yaml", ".yml") is { } p) ConfigBox.Text = p; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "Benchmark: choose file"); }
    }

    private async void StoreBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        try { if (await PickFolderAsync() is { } p) StoreBox.Text = p; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "Benchmark: choose folder"); }
    }
}
