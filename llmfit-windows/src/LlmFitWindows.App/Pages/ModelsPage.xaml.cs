using LlmFitWindows.App.Controls;
using LlmFitWindows.App.Pages.Models;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using Microsoft.Extensions.Logging;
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
/// the rows llmfit returned by <see cref="ModelsView"/> in Core. The last finished results are kept for the session,
/// so coming back from Model detail does not run llmfit again (F5 does); a stopped or failed call is not kept, and a
/// change of engine or llama.cpp folder in Settings drops them all. The size filter and the ascending Params order read
/// llmfit's unrounded parameter counts from <c>list</c>, fetched once when first needed.
/// </summary>
public sealed partial class ModelsPage : AppPageBase
{
    /// <summary>What the page keeps between visits.</summary>
    private static class Session
    {
        public static ModelsQuery Query = ModelsQuery.Start;
        public static PicksQuery Picks = PicksQuery.Start;
        /// <summary>The finished results, written only by the current visit (<see cref="ModelsVisitCache"/>).</summary>
        public static readonly ModelsVisitCache Cache = new();
        public static string? RawParamsProblem;
        public static IReadOnlyList<string> ProviderOptions = [];
        public static IReadOnlyList<string> QuantOptions = [];
        /// <summary>True when the picker options came from an unrestricted fit; false while they come from a fit
        /// narrowed by a flag (the only rows the page has after a settings or catalogue change).</summary>
        public static bool OptionsComplete;
        /// <summary>The fit counts of the last <c>fit</c> over every model (no flag that narrows its rows).</summary>
        public static FitSummary? FullSummary;
        public static IReadOnlySet<string>? ScoredNames;
        public static InstalledNames InstalledNames = new();
        public static string? FitSortBeforeCatalogue;
        public static string? EngineStamp;
        /// <summary>Where the page was scrolled to, and whether More filters and Pick options were open, when the user left it: Back returns to it.</summary>
        public static double ScrollPlace;
        public static bool FiltersOpen, PickOptionsOpen;
        public static CancellationTokenSource? TableCts, SearchCts, PicksCts, RawCts, SystemCts;

        public static void CancelAll()
        {
            foreach (var c in new[] { TableCts, SearchCts, PicksCts, RawCts, SystemCts }) try { c?.Cancel(); } catch (ObjectDisposedException) { }
        }

    }

    /// <summary>The names of the models llmfit scored for this PC, or null until it has done so with the settings of now.</summary>
    internal static IReadOnlySet<string>? ScoredNames =>
        Session.EngineStamp == CurrentEngineStamp() && Session.Cache.Graphics == SystemReading.Shared.Graphics ? Session.ScoredNames : null;

    /// <summary>Whether llmfit's last fit found this model installed, or null when no fit with the settings of now, and
    /// since the last download, tells.</summary>
    internal static bool? IsInstalled(string name) => Session.EngineStamp == CurrentEngineStamp() ? Session.InstalledNames.Has(name) : null;

    /// <summary>For a model page opened after a download, before Models has read its table again: asks llmfit whether this
    /// model is installed now. At once, without a call, when the answer is known or there was no download (null then).</summary>
    internal static async Task<bool?> AskInstalledAsync(string name, string provider, CancellationToken ct)
    {
        var stamp = CurrentEngineStamp();
        if (Session.EngineStamp != stamp) return null;
        var names = Session.InstalledNames;
        if (!names.NeedsAsking(name)) return names.Has(name);
        if (await ModelsLoader.InstalledAsync(Client, name, provider, Globals, ct) is not { } answer) return null;
        names.Take(name, answer.Installed, answer.At);
        return names.Has(name); // not known, when another download finished during the call
    }

    private ModelsQuery _query = ModelsQuery.Default;
    private PicksQuery _picksQuery = PicksQuery.Start;
    private ModelsLoad _table = ModelsLoad.Loading;
    private ModelsQuery? _tableFor;
    /// <summary>The query of the latest table call started (running, or the one that last finished).</summary>
    private ModelsQuery? _tableRequested;
    private ModelsVisitCache.Visit? _visit;
    private ModelsLoad? _hits;
    private string? _hitsFor;
    private PicksLoad? _picks = PicksLoad.Loading;
    private PicksQuery? _picksFor;
    private PicksLoad? _picksShown, _picksLevelled;
    private bool _placeholdersShown;
    private double _pickWidth = -1;
    private RawParams? _raw;
    private int _tableGen, _searchGen, _picksGen, _rawGen, _systemGen;
    private bool _tableRunning, _searchRunning, _picksRunning, _rawRunning, _systemRunning;
    /// <summary>The table call waits for the top picks (<see cref="StartTableAfterPicks"/>).</summary>
    private bool _tableWaiting;
    /// <summary>The picks wait for the table call that is running: its rows hold them (<see cref="PicksFromFit"/>).</summary>
    private bool _picksFromTable;
    /// <summary>Completed when the latest picks call has ended, in any way.</summary>
    private TaskCompletionSource _picksEnded = new();
    private SystemSpecs? _system;
    /// <summary>What the line about this PC shows: the specs, and whether llmfit was still looking.</summary>
    private (SystemSpecs? Specs, bool Looking) _systemShown = (null, true);
    private (ModelsQuery Query, IReadOnlyList<ModelRowView> Rows, IReadOnlyList<ModelRowView>? Hits, RawParams? Raw)? _viewFor;
    private bool _virtualisationChecked;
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
        PicksPanel.SizeChanged += (_, _) => LevelPickTitles();
    }

    // The app's one engine entry point: the user's settings reach every call through it, and the shell stops it on
    // close. The page adds no hardware overrides of its own, so it passes none.
    private static LlmFitClient Client => EngineHost.Shared.Client;

    private static GlobalOptions? Globals => null;

    /// <summary>What the cached results depend on: the engine file and the settings every call gets.</summary>
    internal static string CurrentEngineStamp()
    {
        var d = EngineHost.Shared.Defaults;
        return string.Join('|', EngineHost.Shared.ExePath, d.LlamaCppPath ?? "", "catalogue " + CatalogueRevision.Current,
            string.Join(';', d.Environment.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        FillChoiceBoxes();
        FillPurposes();
        FillWords();
        if (IsToolRun)
        {
            ShowState();
            IsReady = true;
            return;
        }

        // A different engine or llama.cpp folder (Settings) gives different answers: the cache starts again.
        var stamp = CurrentEngineStamp();
        if (Session.EngineStamp != stamp)
        {
            Session.RawParamsProblem = null;
            Session.ProviderOptions = [];
            Session.QuantOptions = [];
            Session.OptionsComplete = false;
            Session.FullSummary = null;
            Session.ScoredNames = null;
            Session.InstalledNames = new();
        }
        Session.EngineStamp = stamp;
        _visit = Session.Cache.Begin(stamp);
        TakeGraphics();

        _query = Session.Query;
        _picksQuery = Session.Picks;
        _raw = Session.Cache.RawParams;
        SyncControls();
        _system = SystemReading.Shared.For(stamp);
        InstalledRevision.Changed += OnDownloadDone;
        var picksKept = Session.Cache.PicksMatching(_picksQuery);
        if (picksKept is { } p)
        {
            _picks = p;
            _picksFor = Session.Cache.PicksFor;
        }
        // Only finished results are kept: a stopped, failed or timed-out call runs again.
        var tableKept = Session.Cache.TableMatching(_query);
        if (tableKept is { } t)
        {
            _table = t;
            _tableFor = _tableRequested = _query;
        }
        Read(ModelsCallRules.ToRead(tableKept, picksKept));
        if (_query.HasSearch)
        {
            if (Session.Cache.HitsMatching(_query.Search) is { } h)
            {
                _hits = h;
                _hitsFor = Session.Cache.HitsFor;
            }
            else StartSearch();
        }
        EnsureRawParams();
        if (_cameBack)
        {
            FiltersToggle.IsChecked = Session.FiltersOpen;
            PickOptionsToggle.IsChecked = Session.PickOptionsOpen;
            PickOptionsPanel.Visibility = Session.PickOptionsOpen ? Visibility.Visible : Visibility.Collapsed;
        }
        Render();
        // Without rows (they are being read again) there is no place to return to.
        if (_cameBack && Session.ScrollPlace > 0 && _table.IsReady) ReturnTo(Session.ScrollPlace);
        IsReady = true;
    }

    private void Read((bool Table, bool Picks) what)
    {
        if (what is { Table: true, Picks: true }) StartPicksAndTable();
        else if (what.Table) StartTable();
        else if (what.Picks) RunPicks();
    }

    /// <summary>A download finished while this page is open, and what that makes old has not been asked again yet.</summary>
    private bool _downloadDone;

    private void OnDownloadDone() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_visit is not { } visit || !Session.Cache.IsActive(visit)) return;
        _downloadDone = true;
        ReadAgainAfterDownload();
    });

    /// <summary>Asks llmfit again for the finished rows and picks on screen that are from before a download. They stay
    /// there until the new ones arrive. While calls run it waits for their end: they may have started before it too.</summary>
    private void ReadAgainAfterDownload()
    {
        if (!_downloadDone || _tableRunning || _picksRunning) return;
        _downloadDone = false;
        Read((_table is { IsReady: true, IsBeforeDownload: true } && !ModelsCallRules.TableStale(_query, _tableFor),
            _picks is { Load: { IsReady: true, IsBeforeDownload: true } }));
    }

    private bool _cameBack;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _cameBack = e.NavigationMode == NavigationMode.Back;
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        Session.ScrollPlace = Scroller.VerticalOffset;
        Session.FiltersOpen = FiltersToggle.IsChecked == true;
        Session.PickOptionsOpen = PickOptionsToggle.IsChecked == true;
    }

    /// <summary>Scrolls to the place the user left. The page is as long as that only after its rows are laid out, so it is
    /// tried after each layout until it fits, for two seconds at most, and never after the user has scrolled.</summary>
    private void ReturnTo(double place)
    {
        var tries = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(50);
        var reached = 0.0;
        timer.Tick += (t, _) =>
        {
            var now = Scroller.VerticalOffset;
            if (!IsLoaded || ++tries > 40 || Math.Abs(now - place) < 1 || now + 1 < reached || now > place + 1) { t.Stop(); return; }
            reached = now;
            if (Scroller.ScrollableHeight >= place || Scroller.ScrollableHeight > now + 1) Scroller.ChangeView(null, Math.Min(place, Scroller.ScrollableHeight), null, true);
        };
        timer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _searchTimer?.Stop();
        InstalledRevision.Changed -= OnDownloadDone;
        // Calls still running are not needed once the page is gone; finished results stay in the session. A call
        // that already finished but has not reached the page yet must not publish either: end the visit and retire
        // every call this instance started.
        Session.CancelAll();
        if (_visit is { } visit) Session.Cache.End(visit);
        _tableGen++; _searchGen++; _picksGen++; _rawGen++; _systemGen++;
        _picksFromTable = _tableWaiting = _tableRunning = _searchRunning = _picksRunning = _rawRunning = _systemRunning = false;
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
        _tableFor = data.Query;
        _hits = data.SearchHits is { } hits ? new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = hits } : null;
        _hitsFor = data.Query.Search.Trim();
        _picks = data.Picks;
        _picksFor = data.PicksQuery;
        _raw = data.RawParams;
        _tableRunning = data.Outcome == ModelsOutcome.Loading;
        _picksRunning = data.PicksRunning || data.Picks?.Load.Outcome == ModelsOutcome.Loading;
        if (data.PicksRunning) _picksFor = null;
        Session.ProviderOptions = data.View.ProviderOptions;
        Session.QuantOptions = data.View.QuantOptions;
        Session.OptionsComplete = true;
        Session.FullSummary = data.Query.IsUnrestrictedFit ? data.Load.Facts?.Summary : null;
        _system = data.System ?? data.Picks?.Load.System;
        SyncControls();
        FiltersToggle.IsChecked = data.ShowFilters;
        FiltersPanel.Visibility = data.ShowFilters && _query.Source == ModelsSource.Fit ? Visibility.Visible : Visibility.Collapsed;
        PickOptionsToggle.IsChecked = data.ShowPickOptions;
        PickOptionsPanel.Visibility = data.ShowPickOptions ? Visibility.Visible : Visibility.Collapsed;
        Render();
        if (data.ShowPickDetails) PicksPanel.Children.OfType<PickCard>().FirstOrDefault()?.ShowDetails(true);
        Rows.LayoutUpdated += CheckVirtualisation;
    }

    /// <summary>Most rows the table may have built at once. The repeater builds the rows in and near the window, a
    /// few dozen even at 4K; a table that builds thousands is not virtualised.</summary>
    private const int MaxBuiltRows = 400;

    /// <summary>UI walks only: fails the snapshot (through the error reporter) if the table builds far more rows than
    /// fit on screen, so a large state proves the 15 000 row table stays virtualised.</summary>
    private void CheckVirtualisation(object? sender, object e)
    {
        if (_virtualisationChecked || _shown.Count <= MaxBuiltRows) return;
        var built = 0;
        var n = VisualTreeHelper.GetChildrenCount(Rows);
        for (var i = 0; i < n; i++)
            if (VisualTreeHelper.GetChild(Rows, i) is ModelRow { Visibility: Visibility.Visible }) built++;
        if (built <= MaxBuiltRows) return;
        _virtualisationChecked = true;
        ErrorReporter.Report(new InvalidOperationException(
            $"The Models table built {built} of {_shown.Count} rows at once; it should build only the rows near the window."), "Models table");
    }

    // ----- llmfit calls -----

    /// <summary>How long the table call waits for the picks. llmfit spends its first seconds asking this PC's model
    /// servers what is installed and does its heavy work (scoring every model) at the end, so a later start keeps the
    /// two heavy parts apart without making the table wait for the whole picks call.</summary>
    private static readonly TimeSpan PicksHeadStart = TimeSpan.FromSeconds(2.5);

    /// <summary>Runs llmfit for the picks and the table: both from the one table call when its rows hold the picks (one
    /// heavy run of llmfit instead of two), else the picks first.</summary>
    private void StartPicksAndTable()
    {
        if (PicksFromFit.CanAnswer(_picksQuery, _query))
        {
            StartTable();
            RunPicks();
            return;
        }
        StartPicks();
        StartTableAfterPicks();
    }

    /// <summary>The picks first, then the big <c>fit</c> call: it starts when the picks call has ended, in any way, or
    /// after <see cref="PicksHeadStart"/>. A newer table call or Stop takes its place.</summary>
    private async void StartTableAfterPicks()
    {
        if (IsToolRun) return;
        if (ModelsCallRules.SkipsCall(_query))
        {
            StartTable();
            return;
        }
        try { Session.TableCts?.Cancel(); } catch (ObjectDisposedException) { }
        var gen = ++_tableGen;
        _tableRequested = _query;
        _tableWaiting = _tableRunning = true;
        // At once: after a failed or stopped call the page must not keep its old message while this one waits.
        Render();
        await Task.WhenAny(_picksEnded.Task, Task.Delay(PicksHeadStart));
        if (gen != _tableGen) return;
        StartTable();
    }

    /// <summary>Reads what llmfit finds in this PC, for the line on top. Nothing is said when it fails: the picks and the
    /// table print the same object, and they say why when llmfit cannot run.</summary>
    private async void StartSystem()
    {
        if (IsToolRun) return;
        Swap(ref Session.SystemCts, out var ct);
        var gen = ++_systemGen;
        var stamp = Session.EngineStamp ?? "";
        _systemRunning = true;
        void Draw() { RenderRunning(); RenderStrip(); }
        await GuardedCall.RunAsync(() => ModelsLoader.SystemAsync(Client, Globals, ct), () => gen == _systemGen,
            ended: () => _systemRunning = false,
            take: specs => { TakeSystem(specs, stamp); Draw(); },
            failed: Draw,
            log: ex => LogFailed(ex, "system"));
    }

    private static void LogFailed(Exception ex, string call) => Program.Log.LogError(ex, "Models: the {Call} call failed unexpectedly.", call);

    private void TakeSystem(SystemSpecs? specs, string stamp)
    {
        if (specs is null) return;
        _system = specs;
        SystemReading.Shared.Store(stamp, specs);
        TakeGraphics();
    }

    /// <summary>When llmfit reads other graphics, here or on This PC, what is kept for the old ones is forgotten: the next
    /// visit asks llmfit again.</summary>
    private static void TakeGraphics()
    {
        if (!Session.Cache.TakeGraphics(SystemReading.Shared.Graphics)) return;
        Session.FullSummary = null;
        Session.ScoredNames = null;
    }

    private async void StartTable()
    {
        if (IsToolRun) return;
        _tableWaiting = false;
        // The picks were waiting for a table this call replaces: they need a call of their own now.
        if (_picksFromTable && !PicksFromFit.CanAnswer(_picksQuery, _query)) StartPicks();
        // No provider selected runs nothing (Refresh, a revisit and a tab switch included): no row can match, and no
        // --providers would mean every provider. A call still running for the previous options is stopped.
        if (ModelsCallRules.SkipsCall(_query))
        {
            try { Session.TableCts?.Cancel(); } catch (ObjectDisposedException) { }
            _tableGen++;
            _tableRunning = false;
            Render();
            return;
        }
        Swap(ref Session.TableCts, out var ct);
        var gen = ++_tableGen;
        var query = _query;
        var call = KnownMakers.CallFor(query);
        try
        {
            _tableRequested = query;
            _tableRunning = true;
            Render();
            var load = query.Source == ModelsSource.Catalogue
                ? await ModelsLoader.CatalogueAsync(Client, query, Globals, ct)
                : await ModelsLoader.FitAsync(Client, call, Globals, ct);
            if (gen != _tableGen) return;
            _tableRunning = false;
            TakeSystem(load.System, Session.EngineStamp ?? ""); // first: other graphics forget what is kept, not this answer
            // A stopped call leaves the last finished rows on screen; anything else replaces them.
            if (load.Outcome == ModelsOutcome.Cancelled && _table.IsReady && _tableFor?.Source == query.Source)
            {
                EndPicksWait(load);
                Render();
                ReadAgainAfterDownload();
                return;
            }
            if (load.IsReady && !ReferenceEquals(call, query))
            {
                // The rows are every maker's: they are kept for the switch, and the counts and choices come from them.
                if (_visit is { } v) Session.Cache.StoreTable(v, call, load);
                TakeFacts(call, load);
                load = KnownMakers.From(load);
            }
            var sameTable = _table.IsReady && _tableFor?.SameCall(query) == true;
            _table = load;
            _tableFor = query;
            if (_visit is { } visit) Session.Cache.StoreTable(visit, query, load);
            TakePicksFromTable();
            // The counts of an earlier fit do not stay beside an error.
            if (!load.IsReady && load.Outcome != ModelsOutcome.Cancelled && call.IsUnrestrictedFit) Session.FullSummary = null;
            if (load.IsReady)
            {
                if (query.Source == ModelsSource.Fit) TakeFacts(query, load);
                else if (query.Source == ModelsSource.Catalogue && _raw is null)
                {
                    // The catalogue rows carry llmfit's raw parameter counts: keep only that map.
                    _raw = RawParams.From(load.Rows);
                    if (_visit is { } v) Session.Cache.StoreRawParams(v, _raw);
                }
            }
            // The same rows read again (Refresh, a download) must not move the page under the user.
            var place = sameTable && load.IsReady ? Scroller.VerticalOffset : 0;
            Render();
            if (place > 0) ReturnTo(place);
            ReadAgainAfterDownload();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never leave the table on Loading: show the error state, with the details in the log only.
            Program.Log.LogError(ex, "Models: the table call failed unexpectedly.");
            if (gen != _tableGen) return;
            _tableRunning = false;
            _table = ModelsLoad.Unexpected;
            _tableFor = query;
            EndPicksWait(_table);
            Render();
            ReadAgainAfterDownload();
        }
    }

    /// <summary>What the page keeps from a finished <c>fit</c> call beside its rows.</summary>
    private void TakeFacts(ModelsQuery query, ModelsLoad load)
    {
        if (load.Facts is not { } facts) return;
        // The provider picker and the quantisation boxes list what an unrestricted fit returned, as the
        // terminal UI's lists come from all of fit's rows (tui_app.rs:1437-1450): --perfect, --tool-use,
        // --providers or --limit never remove a choice. A narrowed call fills them only until then.
        // FillQuantBoxes also keeps every selected value.
        if (query.IsUnrestrictedFit || Session.ProviderOptions.Count == 0) Session.ProviderOptions = facts.ProviderOptions;
        if (query.IsUnrestrictedFit || Session.QuantOptions.Count == 0) Session.QuantOptions = facts.QuantOptions;
        if (query.IsUnrestrictedFit) Session.OptionsComplete = true;
        if (query.IsUnrestrictedFit) { Session.FullSummary = facts.Summary; Session.ScoredNames = facts.Names; }
        Session.InstalledNames.Take(facts, load.InstalledAt ?? 0, query.IsUnrestrictedFit);
        FillQuantBoxes();
    }

    /// <summary>Reads <c>list</c> once for llmfit's raw parameter counts when the view needs them.</summary>
    private async void EnsureRawParams()
    {
        if (IsToolRun || _raw is not null || _rawRunning || !_query.NeedsRawParams || Session.RawParamsProblem is not null) return;
        Swap(ref Session.RawCts, out var ct);
        var gen = ++_rawGen;
        _rawRunning = true;
        Render();
        await GuardedCall.RunAsync(() => ModelsLoader.RawParamsAsync(Client, Globals, ct), () => gen == _rawGen,
            ended: () => _rawRunning = false,
            take: answer =>
            {
                var (load, raw) = answer;
                if (raw is not null)
                {
                    _raw = raw;
                    if (_visit is { } visit) Session.Cache.StoreRawParams(visit, raw);
                }
                else if (load.Outcome != ModelsOutcome.Cancelled)
                    Session.RawParamsProblem = load.Message.Length > 0 ? load.Message : ModelsLoad.Title(load.Outcome);
                Render();
            },
            failed: () => { Session.RawParamsProblem = ModelsLoad.Title(ModelsOutcome.Unexpected); Render(); },
            log: ex => LogFailed(ex, "list"));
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
        await GuardedCall.RunAsync(() => ModelsLoader.SearchAsync(Client, text, Globals, ct), () => gen == _searchGen,
            ended: () => _searchRunning = false,
            take: load => TakeHits(text, load),
            failed: () => TakeHits(text, ModelsLoad.UnexpectedSearch),
            log: ex => LogFailed(ex, "search"));
    }

    private void TakeHits(string text, ModelsLoad load)
    {
        // A stopped search leaves the last finished hits on screen (marked as older) and is not kept.
        if (load.Outcome == ModelsOutcome.Cancelled && _hits is { IsReady: true })
        {
            Render();
            return;
        }
        _hits = load;
        _hitsFor = text;
        if (_visit is { } visit) Session.Cache.StoreHits(visit, text, load);
        Render();
    }

    /// <summary>Gets the picks for the current options the quickest way: from the table's rows when they hold the answer,
    /// from the table call that is running when it will, else with a <c>recommend</c> call.</summary>
    private void RunPicks()
    {
        if (IsToolRun) return;
        var ready = _table.IsReady && PicksFromFit.CanAnswer(_picksQuery, _tableFor);
        if (!ready && !(_tableRunning && PicksFromFit.CanAnswer(_picksQuery, _tableRequested)))
        {
            StartPicks();
            return;
        }
        // A picks call still running is for older options.
        Swap(ref Session.PicksCts, out _);
        _picksGen++;
        _picksEnded.TrySetResult();
        _picksRunning = _picksFromTable = true;
        if (ready) TakePicksFromTable();
        // After Refresh the rows on screen are the old ones: the picks stay and are read again from the new table.
        if (ready && _tableRunning && PicksFromFit.CanAnswer(_picksQuery, _tableRequested)) _picksFromTable = _picksRunning = true;
        PicksChanged();
    }

    /// <summary>The table has an answer (or a reason for none): the picks that waited for it are read from it.</summary>
    private void TakePicksFromTable()
    {
        if (!_picksFromTable) return;
        if (!_table.IsReady || !PicksFromFit.CanAnswer(_picksQuery, _tableFor))
        {
            EndPicksWait(_table);
            return;
        }
        _picksFromTable = _picksRunning = false;
        _picks = PicksFromFit.Read(_picksQuery, _table);
        _picksFor = _picksQuery;
        // Picks from rows that are being replaced are not kept for the next visit.
        if (!_tableRunning && _visit is { } visit) Session.Cache.StorePicks(visit, _picksQuery, _picks);
    }

    /// <summary>The table call the picks waited for gave no rows. Picks already on screen stay when it was stopped.</summary>
    private void EndPicksWait(ModelsLoad why)
    {
        if (!_picksFromTable) return;
        _picksFromTable = _picksRunning = false;
        if (why.Outcome == ModelsOutcome.Cancelled && _picks is { Load.IsReady: true }) return;
        _picks = new PicksLoad { Load = new ModelsLoad { Outcome = why.Outcome, Message = why.Message, Command = why.Command } };
        _picksFor = _picksQuery;
    }

    private async void StartPicks()
    {
        if (IsToolRun) return;
        _picksFromTable = false;
        Swap(ref Session.PicksCts, out var ct);
        var gen = ++_picksGen;
        var q = _picksQuery;
        _picksEnded.TrySetResult();
        var ended = _picksEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _picksRunning = true;
        PicksChanged();
        await GuardedCall.RunAsync(async () =>
            {
                try { return await ModelsLoader.PicksAsync(Client, q, Globals, ct); }
                finally { ended.TrySetResult(); }
            }, () => gen == _picksGen,
            ended: () => _picksRunning = false,
            take: load => TakePicks(q, load),
            failed: () => TakePicks(q, new PicksLoad { Load = ModelsLoad.UnexpectedPicks }),
            log: ex => LogFailed(ex, "recommend"));
    }

    private void TakePicks(PicksQuery q, PicksLoad load)
    {
        if (load.Load.Outcome == ModelsOutcome.Cancelled && _picks is { Load.IsReady: true })
        {
            PicksChanged();
            return;
        }
        _picks = load;
        _picksFor = q;
        TakeSystem(load.Load.System, Session.EngineStamp ?? "");
        if (_visit is { } visit) Session.Cache.StorePicks(visit, q, load);
        PicksChanged();
        ReadAgainAfterDownload();
    }

    /// <summary>Redraws only what a picks call changes. The table's thousands of rows stay as they are.</summary>
    private void PicksChanged()
    {
        RenderRunning();
        RenderStrip();
        RenderPicks();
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
        Session.Cache.ForgetTablesAndPicks();
        StartSystem();
        if (ModelsCallRules.SkipsCall(_query)) { StartTable(); StartPicks(); }
        else StartPicksAndTable();
        if (_query.HasSearch) StartSearch();
        // A list that could not be read is tried again.
        Session.RawParamsProblem = null;
        EnsureRawParams();
    }

    /// <summary>Stop (and Esc): cancels every running llmfit call and the search waiting to start.</summary>
    private void StopAll()
    {
        _searchTimer?.Stop();
        _downloadDone = false;
        Session.CancelAll();
        if (_tableWaiting)
        {
            // The table call had not started yet: there is nothing to cancel, so end the wait here.
            _tableGen++;
            _tableWaiting = _tableRunning = false;
            if (!_table.IsReady) _table = new ModelsLoad { Outcome = ModelsOutcome.Cancelled, Message = LlmFitMessages.Cancelled };
            EndPicksWait(new ModelsLoad { Outcome = ModelsOutcome.Cancelled, Message = LlmFitMessages.Cancelled });
        }
        Render();
    }

    /// <summary>Takes a new query: runs llmfit again only when a flag changed, else redraws from the rows llmfit
    /// already returned.</summary>
    private void SetQuery(ModelsQuery next, bool searchNow = false)
    {
        var callChanged = ModelsCallRules.NeedsTableCall(next, _query, _tableRunning ? _tableRequested : null,
            _table.IsReady ? _tableFor : null);
        var searchChanged = !string.Equals(next.Search.Trim(), _query.Search.Trim(), StringComparison.Ordinal);
        _query = next;
        Session.Query = next;
        // The makers switch is the provider picker with a ready-made choice, so it follows the picker, and the picks
        // follow the switch. A hand-made choice in the picker is for the table only.
        var picks = _picksQuery with { Providers = KnownMakers.IsChoice(next.Providers) ? KnownMakers.Providers : null };
        var picksChanged = !picks.SameCall(_picksQuery);
        _picksQuery = Session.Picks = picks;
        SyncMakers();
        if (ModelsCallRules.SkipsCall(next) && (_tableRunning || _tableWaiting)) StartTable(); // stops the call
        else if (callChanged)
        {
            if (Session.Cache.TableMatching(next) is { } kept)
            {
                UseTable(next, kept);
                if (kept.IsBeforeDownload) StartTable();
            }
            else StartTable();
        }
        if (picksChanged || _picksFromTable) RunPicks();
        if (searchChanged || searchNow)
        {
            if (searchNow || !next.HasSearch) StartSearch();
            else DebounceSearch();
        }
        EnsureRawParams();
        Render();
    }

    /// <summary>Puts a table that is already in memory on screen. A call still running is for other options.</summary>
    private void UseTable(ModelsQuery query, ModelsLoad kept)
    {
        Swap(ref Session.TableCts, out _);
        _tableGen++;
        _tableRunning = _tableWaiting = false;
        _table = kept;
        _tableFor = _tableRequested = query;
        if (_visit is { } visit) Session.Cache.StoreTable(visit, query, kept);
    }

    private void SetPicksQuery(PicksQuery next)
    {
        next = next with { Providers = _picksQuery.Providers };
        if (next.SameCall(_picksQuery)) return;
        _picksQuery = next;
        Session.Picks = next;
        SyncPurposes();
        RunPicks();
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
        // All table transitions come through here, including Stop during the picks head start
        // and a switch to cached rows. Never retry a stopped or failed system call on redraw, and never start one after Stop.
        if (_visit is { } visit && Session.Cache.NeedsSystem(visit, _tableRunning ? _tableRequested : null,
                hasReading: _system is not null, alreadyRequested: _systemGen != 0, _table.Outcome))
            StartSystem();
        RenderRunning();
        RenderPicks();
        RenderTable();
        RenderStrip(); // after the table: it may count the rows the table shows
    }

    /// <summary>This PC and the fit bar. The bar counts every model llmfit scored for this PC once such a call has
    /// finished, whatever the table's filters are; until then, the rows the table shows, and the caption says so.</summary>
    private void RenderStrip()
    {
        // With an engine problem llmfit cannot say anything about this PC; the table says why.
        var broken = ModelsLoad.IsEngineProblem(_table.Outcome) || (_picks is { } pl && ModelsLoad.IsEngineProblem(pl.Load.Outcome));
        Strip.Visibility = broken || (IsToolRun && _system is null && _table.Outcome != ModelsOutcome.Loading) ? Visibility.Collapsed : Visibility.Visible;
        var fitRunning = _tableRunning && _query.Source == ModelsSource.Fit;
        // fit and recommend print the same object as system, so any of the three can still bring it.
        var looking = _system is null && (_systemRunning || fitRunning || _picksRunning);
        if (!ReferenceEquals(_system, _systemShown.Specs) || looking != _systemShown.Looking)
        {
            _systemShown = (_system, looking);
            Strip.SetPc(_system is null ? null : ThisPcLine.From(_system), looking);
        }
        var fitRows = _table.IsReady && _tableFor?.Source == ModelsSource.Fit ? _view?.Rows : null;
        Strip.SetFit(FitBarView.From(Session.FullSummary, fitRows, fitRunning, someMakers: _query.Providers is not null));
    }

    private void RenderRunning()
    {
        var parts = new List<string>();
        if (_tableRunning) parts.Add(_query.Source == ModelsSource.Catalogue ? "llmfit list" : "llmfit fit");
        if (_searchRunning) parts.Add("llmfit search");
        if (_picksRunning && !_picksFromTable) parts.Add("llmfit recommend");
        if (_rawRunning) parts.Add("llmfit list (parameter counts)");
        var systemOnly = _systemRunning && parts.Count == 0;
        if (_systemRunning) parts.Add("llmfit system");
        var running = parts.Count > 0;
        RunningPanel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = (running || _searchTimer?.IsRunning == true) && !IsToolRun ? Visibility.Visible : Visibility.Collapsed;
        // Plain words on the page; the commands in the tooltip.
        RunningText.Text = systemOnly ? "llmfit is checking this PC..." : running ? "llmfit is checking models..." : "";
        Explain.Tip(RunningPanel, running ? $"Running {string.Join(", ", parts)}." : null);
        RunningRing.IsActive = running && Motion.Enabled;
        RunningRing.Visibility = Motion.Enabled ? Visibility.Visible : Visibility.Collapsed;
        RunningStill.Visibility = Motion.Enabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderPicks()
    {
        PicksCaption.Text = _picksQuery.Sentence();
        ToolTipService.SetToolTip(PicksCaption, _picksQuery.CommandText());
        // A UI state with no picks data has no section. With an engine problem the table says so; the picks section
        // would only repeat it.
        if (!PicksLoad.ShowsSection(_picks) || _picks is not { } picks)
        {
            PicksSection.Visibility = Visibility.Collapsed;
            PicksPanel.Children.Clear();
            _picksShown = null;
            return;
        }
        PicksSection.Visibility = Visibility.Visible;
        var load = picks.Load;
        var loading = load.Outcome == ModelsOutcome.Loading || (_picksRunning && !load.IsReady);
        PicksLoading.Visibility = loading || _picksRunning ? Visibility.Visible : Visibility.Collapsed;
        // While recommend runs with new options, or after it was stopped, the cards on screen are for the old ones.
        var stale = ModelsCallRules.PicksStale(picks, _picksQuery, _picksFor);

        string? message = null;
        if (!loading && !load.IsReady) message = load.Message.Length > 0 ? load.Message : ModelsLoad.Title(load.Outcome);
        else if (stale) message = _picksRunning ? null : ModelsCallRules.PicksStoppedNote;
        else if (load.IsReady && load.Rows.Count == 0) message = _picksQuery.NoPicks();
        PicksMessage.Text = message ?? "";
        PicksMessage.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        PicksPanel.Opacity = stale ? 0.5 : 1.0;

        if (ReferenceEquals(_picksShown, picks) && loading == _placeholdersShown) return;
        _picksShown = picks;
        _placeholdersShown = loading;
        PicksPanel.Children.Clear();
        if (loading)
        {
            // Empty cards of the same size hold the place, so the table below stays where it is.
            for (var i = 0; i < Math.Min(_picksQuery.Limit ?? PicksQuery.DefaultLimit, 6); i++) PicksPanel.Children.Add(PickCard.Placeholder());
            return;
        }
        if (!load.IsReady) return;
        for (var i = 0; i < load.Rows.Count; i++)
        {
            var cmd = i < picks.LlamaCppCommands.Count ? picks.LlamaCppCommands[i] : null;
            var card = new PickCard();
            card.Set(load.Rows[i], cmd, i);
            PicksPanel.Children.Add(card);
        }
        LevelPickTitles();
    }

    /// <summary>Gives the cards one title size and height, whenever the cards or the panel's width change.</summary>
    private void LevelPickTitles()
    {
        var cards = PicksPanel.Children.OfType<PickCard>().ToList();
        // Worked out for the cards there are now: the panel's own layout may still be for the cards before them.
        var width = PicksPanel.ActualWidth > 0 ? PicksPanel.ItemWidthFor(PicksPanel.ActualWidth) : 0;
        if (cards.Count == 0 || width <= 0 || (Math.Abs(width - _pickWidth) < 0.5 && ReferenceEquals(_picksLevelled, _picksShown))) return;
        _pickWidth = width;
        _picksLevelled = _picksShown;
        PickCard.LevelTitles(cards, width);
    }

    private void RenderTable()
    {
        var catalogue = _query.Source == ModelsSource.Catalogue;
        FitFilterGroup.Visibility = AvailabilityGroup.Visibility = InstalledFirstBox.Visibility = FiltersToggle.Visibility =
            catalogue ? Visibility.Collapsed : Visibility.Visible;
        // The panel follows its toggle; the catalogue has no such filters, so it is hidden there and back on return.
        FiltersPanel.Visibility = !catalogue && FiltersToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TableNote.Visibility = Visibility.Collapsed;
        RowsCard.Opacity = 1.0;
        CatalogueNote.Text = ModelsCallRules.CatalogueNote(_picksQuery.Providers is not null);
        CatalogueNote.Visibility = catalogue ? Visibility.Visible : Visibility.Collapsed;
        MakersLine.Visibility = Visibility.Collapsed;
        // llmfit prints its tok/s note under a fit table only.
        FooterNotes.Visibility = Visibility.Collapsed;
        FiltersToggleText.Text = _query.Filters.IsActive || _query.ToolUse || _query.ShowIncompatible || _query.Limit is not null
            || (_query.Providers is not null && !KnownMakers.IsChoice(_query.Providers)) // the switch has a line of its own
            ? "More filters (on)" : "More filters";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(FiltersToggle, FiltersToggleText.Text);
        ProvidersButton.Content = _query.Providers switch
        {
            null => "Providers: all",
            { Count: 0 } => "Providers: none",
            var p when KnownMakers.IsChoice(p) => "Providers: well-known makers",
            { Count: 1 } p => "Provider: " + p[0],
            var p => $"Providers: {p.Count} chosen",
        };

        // No provider selected: no llmfit call runs, so the state does not wait for one.
        if (!_table.IsReady && ModelsCallRules.SkipsCall(_query))
        {
            _view = null;
            SetShown([]);
            RowsCard.Visibility = Visibility.Collapsed;
            MeasuredNote.Visibility = Visibility.Collapsed;
            TableLoading.Visibility = Visibility.Collapsed;
            var none = ModelsView.Build(_query, [], null);
            ShowEmpty("", none.EmptyTitle, none.EmptyBody, "Clear filters", "Models_EmptyClearFilters");
            CountText.Text = "";
            CountText.Visibility = Visibility.Collapsed;
            return;
        }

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
                TableLoading.Text = (catalogue
                    ? "Running llmfit list. It reads llmfit's whole catalogue."
                    : "Running llmfit fit. It scores every model in llmfit's catalogue for this PC.")
                    + "\nThis can take a minute or more the first time or on a slow PC.";
                CountText.Text = "";
                CountText.Visibility = Visibility.Collapsed;
                return;
            }
            TableLoading.Visibility = Visibility.Collapsed;
            ShowEmpty(OutcomeGlyph(_table.Outcome), ModelsLoad.Title(_table.Outcome), _table.Message,
                _table.Outcome == ModelsOutcome.Cancelled ? "Run again" : "Try again", "Models_TryAgain");
            CountText.Text = "";
            CountText.Visibility = Visibility.Collapsed;
            return;
        }

        TableLoading.Visibility = Visibility.Collapsed;
        var searchText = _query.Search.Trim();
        var hits = _query.HasSearch && _hits is { IsReady: true } h ? h.Rows : null;
        // While the first search runs, or if it failed, the table shows llmfit's rows without it. While a new search
        // runs (or waits to start), the hits on screen are the last finished ones, for their own words.
        var query = _query.HasSearch && hits is null ? _query with { Search = "" }
            : hits is not null && _hitsFor is { } hf && hf != searchText ? _query with { Search = hf } : _query;
        // The same question over the same rows keeps its answer: a redraw for something else does not filter them again.
        var key = (query, _table.Rows, hits, _raw);
        var view = _view is { } last && _viewFor == key ? last : ModelsView.Build(query, _table.Rows, hits, _raw);
        _view = view;
        _viewFor = key;

        var count = $"{view.ReturnedLine()}. Showing {view.Rows.Count}.";
        if (_query.HasSearch && _hits is { IsReady: false, Outcome: not ModelsOutcome.Loading } failed)
            count += " The search did not run: " + (failed.Message.Length > 0 ? failed.Message : ModelsLoad.Title(failed.Outcome));
        CountText.Text = count;
        CountText.Visibility = Visibility.Visible;
        // Says why the table is short, with the way to all models. The empty table below has its own words and button.
        if (view.Empty != ModelsEmpty.SearchNotByMakers && !ModelsCallRules.TableStale(_query, _tableFor)
            && KnownMakers.TableLine(_query, _table.Rows.Count, Session.FullSummary?.Total) is { } line)
        {
            MakersLineText.Text = line;
            MakersLine.Visibility = Visibility.Visible;
        }
        MeasuredNote.Visibility = view.AnyMeasured ? Visibility.Visible : Visibility.Collapsed;

        var notes = new List<string>();
        if (_table.CustomModelsSkipped is { } skipped) notes.Add(CustomModelsWarning.Sentence(skipped));
        // Rows for other options stay on screen, dimmed and labelled, until a matching result arrives: while the new
        // call runs, and after it was stopped (Stop or Esc).
        var tableStale = ModelsCallRules.TableStale(_query, _tableFor);
        var search = ModelsCallRules.Search(_query, hits is not null ? _hitsFor : null,
            attempted: _hits is { IsReady: false, Outcome: not ModelsOutcome.Loading });
        if (tableStale) notes.Add(ModelsCallRules.TableNote(_query.Source, _tableRunning));
        if (ModelsCallRules.SearchNote(search, searchText, _hitsFor, _searchRunning || _searchTimer?.IsRunning == true) is { } searchNote)
            notes.Add(searchNote);
        if (view.ParamsFromJson)
            notes.Add(_rawRunning
                ? "Reading llmfit list for the exact parameter counts. Until then the size and Params order use fit's rounded params_b."
                : "The size and Params order use fit's rounded params_b, because llmfit list could not be read"
                  + (Session.RawParamsProblem is { } problem && !IsToolRun ? ": " + problem : ".")
                  + " A model within 0.005B of a bucket edge may land in the next bucket.");
        TableNote.Text = string.Join(" ", notes);
        TableNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RowsCard.Opacity = tableStale || search != SearchStanding.Current ? 0.5 : 1.0;

        if (view.Empty != ModelsEmpty.None)
        {
            SetShown([]);
            RowsCard.Visibility = Visibility.Collapsed;
            var (action, id) = view.Empty switch
            {
                ModelsEmpty.NoSearchMatch or ModelsEmpty.SearchNotInFit => ("Clear search", "Models_EmptyClearSearch"),
                ModelsEmpty.SearchNotByMakers => ("Show all models", "Models_EmptyShowAll"),
                ModelsEmpty.NoFilterMatch => ("Clear filters", "Models_EmptyClearFilters"),
                _ => (IsToolRun ? "" : "Refresh", "Models_EmptyRefresh"),
            };
            ShowEmpty(view.Empty == ModelsEmpty.NothingFits ? "" : "", view.EmptyTitle, view.EmptyBody, action, id);
            return;
        }

        TableEmpty.Visibility = Visibility.Collapsed;
        RowsCard.Visibility = Visibility.Visible;
        FooterNotes.Visibility = catalogue ? Visibility.Collapsed : Visibility.Visible;
        TableHeader.ShowSort(_query.Sort, _query.Reversed, catalogue);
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

    private static string OutcomeGlyph(ModelsOutcome o) => o == ModelsOutcome.Cancelled ? "" : "";

    /// <summary>Gives the repeater a new list only when the rows changed, so a redraw with the same rows (a keystroke
    /// in a box that changes nothing, a call finishing elsewhere) keeps the rows it has built.</summary>
    private void SetShown(IReadOnlyList<ModelRowView> rows)
    {
        if (SameRows(rows, _shown)) return;
        _shown = rows;
        Rows.ItemsSource = rows.Count == 0 ? null : rows;
    }

    private static bool SameRows(IReadOnlyList<ModelRowView> a, IReadOnlyList<ModelRowView> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (!ReferenceEquals(a[i], b[i])) return false;
        return true;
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

    /// <summary>The "What do you want it for?" buttons. One is always on; the Use case box in Pick options is the same
    /// setting.</summary>
    private void FillPurposes()
    {
        MakersInfo.Title = KnownMakers.Help.Term;
        MakersInfo.Text = KnownMakers.Help.Text;
        var at = 0;
        foreach (var (label, useCase, tip) in PicksQuery.Purposes)
        {
            var b = new ToggleButton { Content = label, Tag = useCase ?? "", VerticalAlignment = VerticalAlignment.Center };
            Explain.Tip(b, tip);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(b, "Models_Purpose_" + label);
            b.Click += Purpose_Click;
            PurposePanel.Children.Insert(at++, b);
        }
        SyncPurposes();
    }

    /// <summary>Every llmfit word in the table with its plain explanation, in one place: the columns are too narrow for an
    /// (i) each (their headings have the same text as a tooltip).</summary>
    private void FillWords()
    {
        foreach (var w in PlainWords.All)
            WordsPanel.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = w.Term, Style = (Style)Application.Current.Resources["AppBodySmallTextStyle"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                    new TextBlock { Text = w.Text, Style = (Style)Application.Current.Resources["AppBodySmallSecondaryTextStyle"] },
                },
            });
    }

    private void Purpose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string useCase }) return;
        SetPicksQuery(_picksQuery with { UseCase = useCase.Length == 0 ? null : useCase });
        // The box in Pick options follows, and pressing the button that is already on leaves it on.
        SyncPurposes();
    }

    private void SyncPurposes()
    {
        foreach (var b in PurposePanel.Children.OfType<ToggleButton>())
            b.IsChecked = string.Equals((string)b.Tag, _picksQuery.UseCase ?? "", StringComparison.OrdinalIgnoreCase);
        var was = _syncing;
        _syncing = true;
        Select(UseCaseBox, t => string.Equals(t as string, _picksQuery.UseCase ?? "", StringComparison.OrdinalIgnoreCase));
        _syncing = was;
    }

    private void MakersSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { Providers = MakersSwitch.IsOn ? KnownMakers.Providers : null });
    }

    /// <summary>Turns the switch off from the table. The button goes away with it, so the keyboard goes to the search box
    /// beside it.</summary>
    private void ShowAllMakers_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus(FocusState.Programmatic);
        SetQuery(_query with { Providers = null });
    }

    private void SyncMakers()
    {
        var was = _syncing;
        _syncing = true;
        MakersSwitch.IsOn = KnownMakers.IsChoice(_query.Providers);
        _syncing = was;
    }

    private void FillQuantBoxes()
    {
        _syncing = true;
        QuantPanel.Children.Clear();
        var selected = _query.Filters.Quants;
        // Every value that is filtering stays on screen, even when the last llmfit call returned none of it.
        var options = Session.QuantOptions.Concat((selected ?? new HashSet<string>()).Where(q => !Session.QuantOptions.Contains(q))
            .Order(StringComparer.Ordinal));
        foreach (var q in options)
        {
            var box = FilterBox(q, q, "Models_Quant_" + Safe(q), QuantBox_Click);
            box.IsChecked = selected is null || selected.Contains(q);
            QuantPanel.Children.Add(box);
        }
        if (QuantPanel.Children.Count == 0)
            QuantPanel.Children.Add(new TextBlock { Text = "-", Style = (Style)Application.Current.Resources["AppBodySmallSecondaryTextStyle"] });
        else if (!Session.OptionsComplete)
            QuantPanel.Children.Add(new TextBlock { Text = PartialOptionsNote, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["AppCaptionTextStyle"] });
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
                b.IsChecked = _query.Filters.RunModes is not { } modes || modes.Contains((string)b.Tag);
            foreach (var b in BucketPanel.Children.OfType<CheckBox>())
                b.IsChecked = _query.Filters.ParamsBuckets is not { } buckets || buckets.Contains((int)b.Tag);

            SyncPurposes();
            SyncMakers();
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

    /// <summary>The terminal UI's rule for a checkbox list: every box ticked is no filter (null); otherwise the ticked
    /// values, and none ticked is an empty set that no row passes (tui_app.rs:2036-2088).</summary>
    private static HashSet<T>? AllOrChecked<T>(Panel panel)
    {
        var boxes = panel.Children.OfType<CheckBox>().ToList();
        if (boxes.All(b => b.IsChecked == true)) return null;
        return boxes.Where(b => b.IsChecked == true).Select(b => (T)b.Tag).ToHashSet();
    }

    /// <summary>The box's number as llmfit takes it: whole. A typed fraction is rounded in the box too.</summary>
    private int? WholeNumber(NumberBox box)
    {
        if (double.IsNaN(box.Value)) return null;
        var whole = (int)Math.Round(box.Value);
        if (box.Value != whole)
        {
            _syncing = true;
            try { box.Value = whole; } finally { _syncing = false; }
        }
        return whole;
    }

    private PicksQuery PicksFromControls()
    {
        return new PicksQuery
        {
            Limit = WholeNumber(PickLimitBox),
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
        // With a limit, Perfect is llmfit's own flag (ToFitOptions) and SetQuery runs fit again.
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
        var limit = WholeNumber(sender) is { } n and > 0 ? n : (int?)null;
        if (limit is null && !double.IsNaN(sender.Value)) { _syncing = true; try { sender.Value = double.NaN; } finally { _syncing = false; } } // 0 means no limit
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
        Session.FitSortBeforeCatalogue = null; // the user's own choice stays when the table changes
        SetQuery(_query with { Sort = key });
    }

    private void ReverseToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        SetQuery(_query with { Reversed = ReverseToggle.IsChecked == true });
    }

    private void TableHeader_SortRequested(object? sender, string key)
    {
        if (!ModelTableHeader.CanSort(key, _query.Source == ModelsSource.Catalogue)) return;
        var next = string.Equals(key, _query.Sort, StringComparison.OrdinalIgnoreCase)
            ? _query with { Reversed = !_query.Reversed }
            : _query with { Sort = key, Reversed = false };
        if (next.Sort != _query.Sort) Session.FitSortBeforeCatalogue = null; // as in the sort box
        SetQuery(next);
        SyncControls();
    }

    private void SourceSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncing) return;
        var source = sender.SelectedItem == CatalogueItem ? ModelsSource.Catalogue : ModelsSource.Fit;
        if (source == _query.Source) return;
        var next = _query with { Source = source };
        // list sorts by four keys only. A fit key it cannot use becomes date there and comes back on return; a key
        // both share (date included) is the user's choice and stays.
        if (source == ModelsSource.Catalogue)
        {
            Session.FitSortBeforeCatalogue = null;
            if (next.ToListSort() is null)
            {
                Session.FitSortBeforeCatalogue = next.Sort;
                next = next with { Sort = "date" };
            }
        }
        else if (Session.FitSortBeforeCatalogue is { } before)
        {
            if (next.Sort == "date") next = next with { Sort = before };
            Session.FitSortBeforeCatalogue = null;
        }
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
        SetQuery(_query with { Filters = ModelsFilters.None, ToolUse = false, ShowIncompatible = false, Providers = null, Limit = null });
        SyncControls();
    }

    private void FiltersToggle_Click(object sender, RoutedEventArgs e) =>
        FiltersPanel.Visibility = FiltersToggle.IsChecked == true && _query.Source == ModelsSource.Fit ? Visibility.Visible : Visibility.Collapsed;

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
        foreach (var p in _query.Providers ?? []) _pendingProviders.Add(p);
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
        ProviderOptionsNote.Text = PartialOptionsNote;
        ProviderOptionsNote.Visibility = Session.OptionsComplete || items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ProviderList.SelectedItems.Clear();
        foreach (var p in items.Where(_pendingProviders.Contains)) ProviderList.SelectedItems.Add(p);
        _syncing = false;
    }

    private const string PartialOptionsNote =
        "These choices come from a fit narrowed by Tool use, Providers or Limit. The full list loads with the next fit without them.";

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
        // Nothing selected is "none" (no row matches), as in the terminal UI; All providers is the button beside it.
        var chosen = Session.ProviderOptions.Where(_pendingProviders.Contains)
            .Concat(_pendingProviders.Where(p => !Session.ProviderOptions.Contains(p))).ToList();
        SetQuery(_query with { Providers = chosen });
    }

    private void ProvidersAll_Click(object sender, RoutedEventArgs e)
    {
        ProvidersFlyout.Hide();
        SetQuery(_query with { Providers = null });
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
            case "Models_EmptyShowAll":
                ShowAllMakers_Click(this, new RoutedEventArgs());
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
                if (!(_tableRunning || _searchRunning || _picksRunning || _rawRunning || _systemRunning || _searchTimer?.IsRunning == true)) return false;
                StopAll();
                return true;
            default:
                return false;
        }
    }
}
