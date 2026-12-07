using LlmFitWindows.App.Controls;
using LlmFitWindows.App.Pages.Models;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// The Models page (home). Three llmfit calls feed it, each off the UI thread, each cancellable, and each ignored if a
/// newer call replaced it:
/// <list type="bullet">
/// <item>the table: <c>fit</c> with llmfit's flags (<c>--perfect</c>, <c>--tool-use</c>, <c>--providers</c>,
/// <c>--show-incompatible</c>, <c>--limit</c>, <c>--sort</c>), or <c>list</c> for the catalogue;</item>
/// <item>the search: <c>search &lt;words&gt;</c>, whose names pick the rows shown;</item>
/// <item>the top picks: <c>recommend</c> with its flags.</item>
/// </list>
/// The terminal UI's filters with no llmfit flag, the order (reverse, installed first) and the search are applied to
/// the rows llmfit returned by <see cref="ModelsView"/> in Core. The last results are kept for the session, so coming
/// back from Model detail does not run llmfit again (F5 does).
/// </summary>
public sealed partial class ModelsPage : AppPageBase
{
    /// <summary>What the page keeps between visits.</summary>
    private static class Session
    {
        public static ModelsQuery Query = ModelsQuery.Default;
        public static PicksQuery Picks = PicksQuery.Default;
        public static ModelsQuery? TableFor;
        public static ModelsLoad? Table;
        public static string? HitsFor;
        public static ModelsLoad? Hits;
        public static PicksQuery? PicksFor;
        public static PicksLoad? PicksLoad;
        public static IReadOnlyList<string> ProviderOptions = [];
        public static IReadOnlyList<string> QuantOptions = [];
        public static CancellationTokenSource? TableCts, SearchCts, PicksCts;

        public static void CancelAll()
        {
            foreach (var c in new[] { TableCts, SearchCts, PicksCts }) try { c?.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private ModelsQuery _query = ModelsQuery.Default;
    private PicksQuery _picksQuery = PicksQuery.Default;
    private ModelsLoad _table = ModelsLoad.Loading;
    private ModelsLoad? _hits;
    private PicksLoad _picks = PicksLoad.Loading;
    private int _tableGen, _searchGen, _picksGen;
    private bool _tableRunning, _searchRunning, _picksRunning;
    private bool _syncing;
    private bool _wide;
    private ModelsView? _view;
    private IReadOnlyList<ModelRowView> _shown = [];
    private readonly HashSet<string> _pendingProviders = new(StringComparer.Ordinal);
    private DispatcherQueueTimer? _searchTimer;

    public ModelsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        PageContent.SizeChanged += (_, _) => UpdateWide();
    }

    // The app's one engine entry point: the user's settings reach every call through it, and the shell stops it on
    // close. The page adds no hardware overrides of its own, so it passes none.
    private static LlmFitClient Client => EngineHost.Shared.Client;

    private static GlobalOptions? Globals => null;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        FillChoiceBoxes();
        if (IsToolRun)
        {
            ShowState();
            IsReady = true;
            return;
        }

        _query = Session.Query;
        _picksQuery = Session.Picks;
        SyncControls();
        if (Session.Table is { } t && Session.TableFor is { } tf && tf.SameCall(_query) && t.Outcome is not ModelsOutcome.Cancelled)
            _table = t;
        else StartTable();
        if (_query.HasSearch)
        {
            if (Session.Hits is { } h && Session.HitsFor == _query.Search.Trim()) _hits = h;
            else StartSearch();
        }
        if (Session.PicksLoad is { } p && _picksQuery.SameCall(Session.PicksFor) && p.Load.Outcome is not ModelsOutcome.Cancelled) _picks = p;
        else StartPicks();
        Render();
        IsReady = true;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _searchTimer?.Stop();
        // Calls still running are not needed once the page is gone; finished results stay in the session.
        Session.CancelAll();
    }

    /// <summary>A UI walk state: the page drawn from the state file's llmfit JSON, without running llmfit.</summary>
    private void ShowState()
    {
        ModelsStateData data;
        try { data = ModelsStateData.Parse(StateData); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or LlmFitFormatException)
        {
            data = new ModelsStateData { Outcome = ModelsOutcome.BadOutput, Message = LlmFitMessages.BadOutput(ex.Message) };
        }
        _query = data.Query;
        _picksQuery = data.PicksQuery;
        _table = data.Load;
        _hits = data.SearchHits is { } hits ? new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = hits } : null;
        _picks = data.Picks;
        _tableRunning = data.Outcome == ModelsOutcome.Loading;
        _picksRunning = data.Picks.Load.Outcome == ModelsOutcome.Loading;
        Session.ProviderOptions = data.View.ProviderOptions;
        Session.QuantOptions = data.View.QuantOptions;
        SyncControls();
        FiltersToggle.IsChecked = data.ShowFilters;
        FiltersPanel.Visibility = data.ShowFilters && _query.Source == ModelsSource.Fit ? Visibility.Visible : Visibility.Collapsed;
        PickOptionsToggle.IsChecked = data.ShowPickOptions;
        PickOptionsPanel.Visibility = data.ShowPickOptions ? Visibility.Visible : Visibility.Collapsed;
        Render();
    }

    // ----- llmfit calls -----

    private async void StartTable()
    {
        if (IsToolRun) return;
        Swap(ref Session.TableCts, out var ct);
        var gen = ++_tableGen;
        var query = _query;
        _tableRunning = true;
        Render();
        var load = query.Source == ModelsSource.Catalogue
            ? await ModelsLoader.CatalogueAsync(Client, query, Globals, ct)
            : await ModelsLoader.FitAsync(Client, query, Globals, ct);
        if (gen != _tableGen) return;
        _tableRunning = false;
        _table = load;
        Session.Table = load;
        Session.TableFor = query;
        if (load.IsReady)
        {
            var view = ModelsView.Build(query with { Filters = ModelsFilters.None, Search = "" }, load.Rows, null);
            // The provider picker lists the providers in llmfit's rows before --providers narrowed them.
            if (query.Source == ModelsSource.Fit && query.Providers.Count == 0) Session.ProviderOptions = view.ProviderOptions;
            if (query.Source == ModelsSource.Fit) Session.QuantOptions = view.QuantOptions;
            FillQuantBoxes();
        }
        Render();
    }

    private async void StartSearch()
    {
        if (IsToolRun) return;
        _searchTimer?.Stop();
        var text = _query.Search.Trim();
        if (text.Length == 0)
        {
            Swap(ref Session.SearchCts, out _);
            _searchGen++;
            _searchRunning = false;
            _hits = null;
            Render();
            return;
        }
        Swap(ref Session.SearchCts, out var ct);
        var gen = ++_searchGen;
        _searchRunning = true;
        Render();
        var load = await ModelsLoader.SearchAsync(Client, text, Globals, ct);
        if (gen != _searchGen) return;
        _searchRunning = false;
        _hits = load;
        Session.Hits = load;
        Session.HitsFor = text;
        Render();
    }

    private async void StartPicks()
    {
        if (IsToolRun) return;
        Swap(ref Session.PicksCts, out var ct);
        var gen = ++_picksGen;
        var q = _picksQuery;
        _picksRunning = true;
        Render();
        var load = await ModelsLoader.PicksAsync(Client, q, Globals, ct);
        if (gen != _picksGen) return;
        _picksRunning = false;
        _picks = load;
        Session.PicksLoad = load;
        Session.PicksFor = q;
        Render();
    }

    private static void Swap(ref CancellationTokenSource? field, out CancellationToken token)
    {
        try { field?.Cancel(); } catch (ObjectDisposedException) { }
        field = new CancellationTokenSource();
        token = field.Token;
    }

    private void RefreshAll()
    {
        if (IsToolRun) return;
        StartTable();
        if (_query.HasSearch) StartSearch();
        StartPicks();
    }

    private void StopAll()
    {
        Session.CancelAll();
    }

    /// <summary>Takes a new query: runs llmfit again only when a flag changed, else redraws from the rows llmfit
    /// already returned.</summary>
    private void SetQuery(ModelsQuery next, bool searchNow = false)
    {
        var callChanged = !next.SameCall(_query);
        var searchChanged = !string.Equals(next.Search.Trim(), _query.Search.Trim(), StringComparison.Ordinal);
        _query = next;
        Session.Query = next;
        if (callChanged) StartTable();
        if (searchChanged || searchNow)
        {
            if (searchNow || !next.HasSearch) StartSearch();
            else DebounceSearch();
        }
        Render();
    }

    private void SetPicksQuery(PicksQuery next)
    {
        if (next.SameCall(_picksQuery)) return;
        _picksQuery = next;
        Session.Picks = next;
        StartPicks();
        Render();
    }

    private void DebounceSearch()
    {
        _searchTimer ??= CreateSearchTimer();
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private DispatcherQueueTimer CreateSearchTimer()
    {
        var t = DispatcherQueue.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(450);
        t.IsRepeating = false;
        t.Tick += (_, _) => StartSearch();
        return t;
    }

    // ----- drawing -----

    private void Render()
    {
        RenderRunning();
        RenderPicks();
        RenderTable();
    }

    private void RenderRunning()
    {
        var parts = new List<string>();
        if (_tableRunning) parts.Add(_query.Source == ModelsSource.Catalogue ? "llmfit list" : "llmfit fit");
        if (_searchRunning) parts.Add("llmfit search");
        if (_picksRunning) parts.Add("llmfit recommend");
        var running = parts.Count > 0;
        RunningPanel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = running && !IsToolRun ? Visibility.Visible : Visibility.Collapsed;
        RunningText.Text = running ? $"Running {string.Join(", ", parts)}." : "";
        RunningRing.IsActive = running && Motion.Enabled;
        RunningRing.Visibility = Motion.Enabled ? Visibility.Visible : Visibility.Collapsed;
        RunningStill.Visibility = Motion.Enabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderPicks()
    {
        var load = _picks.Load;
        PicksCaption.Text = "llmfit recommend" + string.Concat(LlmFitCommands.Recommend(_picksQuery.ToRecommendOptions()).Flags.Select(f => " " + f));
        // With no engine the table says so; the picks section would only repeat it.
        PicksSection.Visibility = load.Outcome == ModelsOutcome.NoEngine ? Visibility.Collapsed : Visibility.Visible;
        var loading = load.Outcome == ModelsOutcome.Loading || (_picksRunning && !load.IsReady);
        PicksLoading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;

        string? message = null;
        if (!loading && !load.IsReady) message = load.Message.Length > 0 ? load.Message : OutcomeTitle(load.Outcome);
        else if (load.IsReady && load.Rows.Count == 0) message = "llmfit recommend returned no models for these options.";
        PicksMessage.Text = message ?? "";
        PicksMessage.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;

        PicksPanel.Children.Clear();
        if (!load.IsReady) return;
        for (var i = 0; i < load.Rows.Count; i++)
        {
            var cmd = i < _picks.LlamaCppCommands.Count ? _picks.LlamaCppCommands[i] : null;
            PicksPanel.Children.Add(PickCard(load.Rows[i], cmd, i));
        }
    }

    private static Border PickCard(ModelRowView row, string? llamaCppCommand, int index)
    {
        var card = new Border { Style = (Style)Application.Current.Resources["CardBorderStyle"], Padding = new Thickness(4) };
        var stack = new StackPanel { Spacing = 4 };
        var r = new ModelRow();
        r.Set(row, wide: false, "Models_Pick_" + index);
        stack.Children.Add(r);
        if (!string.IsNullOrWhiteSpace(llamaCppCommand))
        {
            var cmd = new StackPanel { Spacing = 2, Margin = new Thickness(12, 0, 12, 8) };
            cmd.Children.Add(new TextBlock { Text = "llama.cpp command", Style = (Style)Application.Current.Resources["AppCaptionTextStyle"] });
            cmd.Children.Add(new TextBlock
            {
                Text = llamaCppCommand,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
            stack.Children.Add(cmd);
        }
        card.Child = stack;
        return card;
    }

    private void RenderTable()
    {
        var catalogue = _query.Source == ModelsSource.Catalogue;
        FitFilterGroup.Visibility = AvailabilityGroup.Visibility = InstalledFirstBox.Visibility = FiltersToggle.Visibility =
            catalogue ? Visibility.Collapsed : Visibility.Visible;
        if (catalogue) FiltersPanel.Visibility = Visibility.Collapsed;
        CatalogueNote.Visibility = catalogue ? Visibility.Visible : Visibility.Collapsed;
        // llmfit prints its tok/s note under a fit table only.
        FooterNotes.Visibility = Visibility.Collapsed;
        FiltersToggleText.Text = _query.Filters.IsActive || _query.ToolUse || _query.ShowIncompatible || _query.Providers.Count > 0 || _query.Limit is not null
            ? "More filters (on)" : "More filters";
        ProvidersButton.Content = _query.Providers.Count switch
        {
            0 => "Providers: all",
            1 => "Provider: " + _query.Providers[0],
            var n => $"Providers: {n} chosen",
        };

        // Loading with nothing to show yet, or an error from llmfit.
        if (!_table.IsReady)
        {
            _view = null;
            SetShown([]);
            RowsCard.Visibility = Visibility.Collapsed;
            MeasuredNote.Visibility = Visibility.Collapsed;
            if (_table.Outcome == ModelsOutcome.Loading || _tableRunning)
            {
                TableEmpty.Visibility = Visibility.Collapsed;
                TableLoading.Visibility = Visibility.Visible;
                TableLoading.Text = catalogue
                    ? "Running llmfit list. It reads llmfit's whole catalogue."
                    : "Running llmfit fit. It scores every model in llmfit's catalogue for this PC.";
                CountText.Text = "";
                CountText.Visibility = Visibility.Collapsed;
                return;
            }
            TableLoading.Visibility = Visibility.Collapsed;
            ShowEmpty(OutcomeGlyph(_table.Outcome), OutcomeTitle(_table.Outcome), _table.Message,
                _table.Outcome == ModelsOutcome.Cancelled ? "Run again" : "Try again", "Models_TryAgain");
            CountText.Text = "";
            CountText.Visibility = Visibility.Collapsed;
            return;
        }

        TableLoading.Visibility = Visibility.Collapsed;
        var hits = _query.HasSearch && _hits is { IsReady: true } h ? h.Rows : null;
        // While the first search runs, or if it failed, the table shows llmfit's rows without it.
        var query = _query.HasSearch && hits is null ? _query with { Search = "" } : _query;
        var view = ModelsView.Build(query, _table.Rows, hits);
        _view = view;

        var count = $"{view.ReturnedLine()}. Showing {view.Rows.Count}.";
        if (_query.HasSearch && _hits is { IsReady: false, Outcome: not ModelsOutcome.Loading } failed)
            count += " The search did not run: " + (failed.Message.Length > 0 ? failed.Message : OutcomeTitle(failed.Outcome));
        CountText.Text = count;
        CountText.Visibility = Visibility.Visible;
        MeasuredNote.Visibility = view.AnyMeasured ? Visibility.Visible : Visibility.Collapsed;

        if (view.Empty != ModelsEmpty.None)
        {
            SetShown([]);
            RowsCard.Visibility = Visibility.Collapsed;
            var (action, id) = view.Empty switch
            {
                ModelsEmpty.NoSearchMatch => ("Clear search", "Models_EmptyClearSearch"),
                ModelsEmpty.NoFilterMatch => ("Clear filters", "Models_EmptyClearFilters"),
                _ => (IsToolRun ? "" : "Refresh", "Models_EmptyRefresh"),
            };
            ShowEmpty(view.Empty == ModelsEmpty.NothingFits ? "" : "", view.EmptyTitle, "", action, id);
            return;
        }

        TableEmpty.Visibility = Visibility.Collapsed;
        RowsCard.Visibility = Visibility.Visible;
        FooterNotes.Visibility = catalogue ? Visibility.Collapsed : Visibility.Visible;
        TableHeader.ShowSort(_query.Sort, _query.Reversed);
        UpdateWide(force: false);
        SetShown(view.Rows);
    }

    private void ShowEmpty(string glyph, string title, string body, string action, string actionId)
    {
        TableEmpty.Glyph = glyph;
        TableEmpty.Title = title;
        TableEmpty.Body = body;
        TableEmpty.ActionText = action;
        TableEmpty.ActionAutomationId = actionId;
        TableEmpty.Tag = actionId;
        TableEmpty.Visibility = Visibility.Visible;
    }

    private static string OutcomeTitle(ModelsOutcome o) => o switch
    {
        ModelsOutcome.NoEngine => "The llmfit engine is missing.",
        ModelsOutcome.Crashed => "llmfit stopped unexpectedly.",
        ModelsOutcome.BadOutput => "llmfit's output could not be read.",
        ModelsOutcome.Cancelled => "Stopped.",
        ModelsOutcome.Failed => "llmfit reported an error.",
        _ => "",
    };

    private static string OutcomeGlyph(ModelsOutcome o) => o == ModelsOutcome.Cancelled ? "" : "";

    private void SetShown(IReadOnlyList<ModelRowView> rows)
    {
        if (ReferenceEquals(rows, _shown) || (rows.Count == 0 && _shown.Count == 0)) return;
        _shown = rows;
        Rows.ItemsSource = rows.Count == 0 ? null : rows;
    }

    private void UpdateWide(bool force = true)
    {
        // The card's padding and border take 10 px of the column.
        var width = PageContent.ActualWidth - 10;
        if (width <= 0) return;
        var wide = width >= ModelColumns.WideMinWidth;
        TableHeader.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        if (wide == _wide) return;
        _wide = wide;
        if (force && _shown.Count > 0)
        {
            // Re-make the rows in the other layout.
            Rows.ItemsSource = null;
            Rows.ItemsSource = _shown;
        }
    }

    private void Rows_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is ModelRow row && args.Index >= 0 && args.Index < _shown.Count)
        {
            row.Visibility = Visibility.Visible;
            row.Set(_shown[args.Index], _wide, "Models_Row_" + args.Index);
        }
    }

    /// <summary>A row the repeater keeps for reuse is parked far off screen; hide it until it is used again, so
    /// screen readers and the layout checks see only real rows.</summary>
    private void Rows_ElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args) =>
        args.Element.Visibility = Visibility.Collapsed;

    // ----- controls -----

    private void FillChoiceBoxes()
    {
        _syncing = true;
        Fill(FitBox, Enum.GetValues<FitFilter>().Select(f => (ModelsFilters.Label(f), (object)f)));
        Fill(AvailabilityBox, Enum.GetValues<AvailabilityFilter>().Select(a => (ModelsFilters.Label(a), (object)a)));
        Fill(TpBox, Enum.GetValues<TpFilter>().Select(t => (ModelsFilters.Label(t), (object)t)));
        Fill(UseCaseBox, new[] { ("Any", (object)"") }.Concat(PicksQuery.UseCases.Select(u => (Title(u), (object)u))));
        Fill(MinFitBox, PicksQuery.MinFits.Select(m => (Title(m), (object)m)));
        Fill(RuntimeBox, PicksQuery.Runtimes.Select(r => (RuntimeLabel(r), (object)r)));
        Fill(ForceRuntimeBox, new[] { ("None", (object)"") }.Concat(PicksQuery.ForceRuntimes.Select(r => (RuntimeLabel(r), (object)r))));
        RunModePanel.Children.Clear();
        foreach (var m in ModelsFilters.RunModeOptions)
            RunModePanel.Children.Add(FilterBox(m, m, "Models_RunMode_" + Safe(m), RunModeBox_Click));
        BucketPanel.Children.Clear();
        for (var i = 0; i < ModelsFilters.ParamsBucketLabels.Count; i++)
            BucketPanel.Children.Add(FilterBox(ModelsFilters.ParamsBucketLabels[i], i, "Models_Size_" + i, BucketBox_Click));
        _syncing = false;
    }

    private void FillQuantBoxes()
    {
        _syncing = true;
        QuantPanel.Children.Clear();
        foreach (var q in Session.QuantOptions)
        {
            var box = FilterBox(q, q, "Models_Quant_" + Safe(q), QuantBox_Click);
            box.IsChecked = _query.Filters.Quants.Count == 0 || _query.Filters.Quants.Contains(q);
            QuantPanel.Children.Add(box);
        }
        if (QuantPanel.Children.Count == 0)
            QuantPanel.Children.Add(new TextBlock { Text = "-", Style = (Style)Application.Current.Resources["AppBodySmallSecondaryTextStyle"] });
        _syncing = false;
    }

    private static CheckBox FilterBox(string text, object tag, string id, RoutedEventHandler click)
    {
        var b = new CheckBox { Content = text, Tag = tag, MinWidth = 0, IsChecked = true };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(b, id);
        b.Click += click;
        return b;
    }

    private static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    private static string Title(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string RuntimeLabel(string code) => code switch
    {
        "any" => "Any",
        "llamacpp" => "llama.cpp",
        "mlx" => "MLX",
        "vllm" => "vLLM",
        "bitnetcpp" => "bitnet.cpp",
        _ => code,
    };

    private static void Fill(ComboBox box, IEnumerable<(string Label, object Tag)> items)
    {
        box.Items.Clear();
        foreach (var (label, tag) in items) box.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
    }

    private static void Select(ComboBox box, Func<object?, bool> match)
    {
        foreach (var item in box.Items.OfType<ComboBoxItem>())
            if (match(item.Tag)) { box.SelectedItem = item; return; }
        box.SelectedIndex = box.Items.Count > 0 ? 0 : -1;
    }

    private static object? Selected(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag;

    /// <summary>Puts the query's values into the controls without raising their change handlers.</summary>
    private void SyncControls()
    {
        _syncing = true;
        try
        {
            var catalogue = _query.Source == ModelsSource.Catalogue;
            SourceSelector.SelectedItem = catalogue ? CatalogueItem : FitItem;
            var keys = catalogue ? SortKey.All.Where(k => SortKey.CatalogueKeys.Contains(k.Value)) : SortKey.All;
            Fill(SortBox, keys.Select(k => (k.Label, (object)k.Value)));
            var sortShown = catalogue && _query.ToListSort() is null ? "date" : _query.Sort;
            Select(SortBox, t => string.Equals(t as string, sortShown, StringComparison.OrdinalIgnoreCase));
            ReverseToggle.IsChecked = _query.Reversed;
            SearchBox.Text = _query.Search;
            Select(FitBox, t => t is FitFilter f && f == _query.Filters.Fit);
            Select(AvailabilityBox, t => t is AvailabilityFilter a && a == _query.Filters.Availability);
            Select(TpBox, t => t is TpFilter p && p == _query.Filters.Tp);
            InstalledFirstBox.IsChecked = _query.InstalledFirst;
            ToolUseBox.IsChecked = _query.ToolUse;
            IncompatibleBox.IsChecked = _query.ShowIncompatible;
            LimitBox.Value = _query.Limit ?? double.NaN;
            ParamsMinBox.Text = _query.Filters.ParamsMin;
            ParamsMaxBox.Text = _query.Filters.ParamsMax;
            MemMinBox.Text = _query.Filters.MemPctMin;
            MemMaxBox.Text = _query.Filters.MemPctMax;
            foreach (var b in RunModePanel.Children.OfType<CheckBox>())
                b.IsChecked = _query.Filters.RunModes.Count == 0 || _query.Filters.RunModes.Contains((string)b.Tag);
            foreach (var b in BucketPanel.Children.OfType<CheckBox>())
                b.IsChecked = _query.Filters.ParamsBuckets.Count == 0 || _query.Filters.ParamsBuckets.Contains((int)b.Tag);

            Select(UseCaseBox, t => string.Equals(t as string, _picksQuery.UseCase ?? "", StringComparison.OrdinalIgnoreCase));
            Select(MinFitBox, t => string.Equals(t as string, _picksQuery.MinFit ?? "marginal", StringComparison.OrdinalIgnoreCase));
            Select(RuntimeBox, t => string.Equals(t as string, _picksQuery.Runtime ?? "any", StringComparison.OrdinalIgnoreCase));
            Select(ForceRuntimeBox, t => string.Equals(t as string, _picksQuery.ForceRuntime ?? "", StringComparison.OrdinalIgnoreCase));
            PickLimitBox.Value = _picksQuery.Limit ?? double.NaN;
            LicenseBox.Text = string.Join(",", _picksQuery.Licenses);
            foreach (var c in new[] { CapVisionBox, CapToolUseBox, CapAudioBox, CapTtsBox })
                c.IsChecked = _picksQuery.Capabilities.Contains((string)c.Tag);
            LlamaCppBox.IsChecked = _picksQuery.OutputLlamaCpp;
        }
        finally
        {
            _syncing = false;
        }
        FillQuantBoxes();
    }

    private ModelsFilters FiltersFromControls() => _query.Filters with
    {
        Fit = Selected(FitBox) is FitFilter f ? f : FitFilter.All,
        Availability = Selected(AvailabilityBox) is AvailabilityFilter a ? a : AvailabilityFilter.All,
        Tp = Selected(TpBox) is TpFilter t ? t : TpFilter.All,
        Quants = AllOrChecked<string>(QuantPanel),
        RunModes = AllOrChecked<string>(RunModePanel),
        ParamsBuckets = AllOrChecked<int>(BucketPanel),
        ParamsMin = ParamsMinBox.Text,
        ParamsMax = ParamsMaxBox.Text,
        MemPctMin = MemMinBox.Text,
        MemPctMax = MemMaxBox.Text,
    };

    /// <summary>The terminal UI's rule for a checkbox list: every box ticked means no filter (an empty set).</summary>
    private static HashSet<T> AllOrChecked<T>(Panel panel)
    {
        var boxes = panel.Children.OfType<CheckBox>().ToList();
        if (boxes.All(b => b.IsChecked == true)) return [];
        return boxes.Where(b => b.IsChecked == true).Select(b => (T)b.Tag).ToHashSet();
    }

    private PicksQuery PicksFromControls()
    {
        var limit = double.IsNaN(PickLimitBox.Value) ? (int?)null : (int)PickLimitBox.Value;
        return new PicksQuery
        {
            Limit = limit,
            UseCase = Selected(UseCaseBox) as string is { Length: > 0 } u ? u : null,
            // llmfit's default is marginal: pass --min-fit only when the user chose another level.
            MinFit = Selected(MinFitBox) as string is { } m && m != "marginal" ? m : null,
            Runtime = Selected(RuntimeBox) as string is { } r && r != "any" ? r : null,
            ForceRuntime = Selected(ForceRuntimeBox) as string is { Length: > 0 } fr ? fr : null,
            Capabilities = new[] { CapVisionBox, CapToolUseBox, CapAudioBox, CapTtsBox }
                .Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList(),
            Licenses = LicenseBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            OutputLlamaCpp = LlamaCppBox.IsChecked == true,
        };
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { Filters = FiltersFromControls() });
    }

    private void FilterCombo_Changed(object sender, SelectionChangedEventArgs e) => Filter_Changed(sender, e);

    private void Range_Changed(object sender, TextChangedEventArgs e) => Filter_Changed(sender, e);

    private void QuantBox_Click(object sender, RoutedEventArgs e) => Filter_Changed(sender, e);

    private void RunModeBox_Click(object sender, RoutedEventArgs e) => Filter_Changed(sender, e);

    private void BucketBox_Click(object sender, RoutedEventArgs e) => Filter_Changed(sender, e);

    private void FitBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        // Perfect is llmfit's own flag (fit --perfect): ToFitOptions passes it, so SetQuery runs fit again.
        SetQuery(_query with { Filters = FiltersFromControls() });
    }

    private void FitFlag_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { ToolUse = ToolUseBox.IsChecked == true, ShowIncompatible = IncompatibleBox.IsChecked == true });
    }

    private void LimitBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing) return;
        var limit = double.IsNaN(sender.Value) || sender.Value < 1 ? (int?)null : (int)Math.Round(sender.Value);
        if (limit != _query.Limit) SetQuery(_query with { Limit = limit });
    }

    private void InstalledFirst_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { InstalledFirst = InstalledFirstBox.IsChecked == true });
    }

    private void SortBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || Selected(SortBox) is not string key) return;
        SetQuery(_query with { Sort = key });
    }

    private void ReverseToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { Reversed = ReverseToggle.IsChecked == true });
    }

    private void TableHeader_SortRequested(object? sender, string key)
    {
        var next = string.Equals(key, _query.Sort, StringComparison.OrdinalIgnoreCase)
            ? _query with { Reversed = !_query.Reversed }
            : _query with { Sort = key, Reversed = false };
        SetQuery(next);
        SyncControls();
    }

    private void SourceSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncing) return;
        var source = sender.SelectedItem == CatalogueItem ? ModelsSource.Catalogue : ModelsSource.Fit;
        if (source == _query.Source) return;
        var next = _query with { Source = source };
        if (source == ModelsSource.Catalogue && next.ToListSort() is null) next = next with { Sort = "date" };
        if (source == ModelsSource.Fit && next.Sort == "date" && _query.Source == ModelsSource.Catalogue) next = next with { Sort = SortKey.Default.Value };
        // The table's rows belong to the other source until llmfit answers.
        _table = ModelsLoad.Loading;
        SetQuery(next);
        SyncControls();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { Search = SearchBox.Text });
    }

    private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        SetQuery(_query with { Search = SearchBox.Text }, searchNow: true);
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _syncing = true;
        SearchBox.Text = "";
        _syncing = false;
        SetQuery(_query with { Search = "" });
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e) => ClearFilters();

    private void ClearFilters()
    {
        SetQuery(_query with { Filters = ModelsFilters.None, ToolUse = false, ShowIncompatible = false, Providers = [], Limit = null });
        SyncControls();
    }

    private void FiltersToggle_Click(object sender, RoutedEventArgs e) =>
        FiltersPanel.Visibility = FiltersToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private void PickOptionsToggle_Click(object sender, RoutedEventArgs e) =>
        PickOptionsPanel.Visibility = PickOptionsToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private void PickOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetPicksQuery(PicksFromControls());
    }

    private void PickCombo_Changed(object sender, SelectionChangedEventArgs e) => PickOption_Changed(sender, e);

    private void PickLimit_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => PickOption_Changed(sender, new RoutedEventArgs());

    private void LicenseBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        PickOption_Changed(sender, e);
    }

    private void LicenseBox_LostFocus(object sender, RoutedEventArgs e) => PickOption_Changed(sender, e);

    private void PickDefaults_Click(object sender, RoutedEventArgs e)
    {
        SetPicksQuery(PicksQuery.Default);
        SyncControls();
    }

    private void ProvidersFlyout_Opening(object sender, object e)
    {
        _pendingProviders.Clear();
        foreach (var p in _query.Providers) _pendingProviders.Add(p);
        ProviderFilterBox.Text = "";
        FillProviderList();
    }

    private void FillProviderList()
    {
        _syncing = true;
        var find = ProviderFilterBox.Text.Trim();
        var items = Session.ProviderOptions
            .Where(p => find.Length == 0 || p.Contains(find, StringComparison.OrdinalIgnoreCase))
            .Concat(_pendingProviders.Where(p => !Session.ProviderOptions.Contains(p)))
            .ToList();
        ProviderList.ItemsSource = items;
        ProviderList.SelectedItems.Clear();
        foreach (var p in items.Where(_pendingProviders.Contains)) ProviderList.SelectedItems.Add(p);
        _syncing = false;
    }

    private void ProviderFilterBox_TextChanged(object sender, TextChangedEventArgs e) => FillProviderList();

    private void ProviderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        foreach (var a in e.AddedItems.OfType<string>()) _pendingProviders.Add(a);
        foreach (var r in e.RemovedItems.OfType<string>()) _pendingProviders.Remove(r);
    }

    private void ProvidersApply_Click(object sender, RoutedEventArgs e)
    {
        ProvidersFlyout.Hide();
        var chosen = Session.ProviderOptions.Where(_pendingProviders.Contains)
            .Concat(_pendingProviders.Where(p => !Session.ProviderOptions.Contains(p))).ToList();
        SetQuery(_query with { Providers = chosen });
    }

    private void ProvidersAll_Click(object sender, RoutedEventArgs e)
    {
        ProvidersFlyout.Hide();
        SetQuery(_query with { Providers = [] });
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private void Stop_Click(object sender, RoutedEventArgs e) => StopAll();

    private void TableEmpty_ActionClicked(object? sender, EventArgs e)
    {
        switch (TableEmpty.Tag as string)
        {
            case "Models_EmptyClearSearch":
                ClearSearch_Click(this, new RoutedEventArgs());
                break;
            case "Models_EmptyClearFilters":
                ClearFilters();
                break;
            default:
                RefreshAll();
                break;
        }
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        switch (shortcut)
        {
            case AppShortcut.Search:
                SearchBox.Focus(FocusState.Keyboard);
                SearchBox.SelectAll();
                return true;
            case AppShortcut.Refresh:
                RefreshAll();
                return !IsToolRun;
            case AppShortcut.Cancel:
                if (!(_tableRunning || _searchRunning || _picksRunning)) return false;
                StopAll();
                return true;
            default:
                return false;
        }
    }
}
