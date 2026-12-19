using LlmFitWindows.App.Themes;
using LlmFitWindows.App.Controls;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.Plan;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static LlmFitWindows.App.Pages.Compare.PlanCompareUi;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// The Plan page: llmfit <c>plan</c>, <c>concurrency</c> and <c>storage</c>, and the what-if, which re-runs llmfit
/// with its own hardware flags (<c>--memory</c>, <c>--memory-percent</c>, <c>--ram</c>, <c>--ram-percent</c>,
/// <c>--cpu-cores</c>, <c>--profile</c>, <c>--max-context</c>) and two environment variables. Those settings go to
/// this page's calls only. The page blocks llmfit's own flag conflicts (<c>main.rs:244-270</c>) and otherwise
/// passes values as typed, so llmfit's own error text is what the user sees.
/// <para>Route parameter: <c>plan:&lt;model&gt;</c> fills the model.</para>
/// </summary>
public sealed partial class PlanPage : AppPageBase
{
    private readonly CancellationTokenSource?[] _cts = new CancellationTokenSource?[4];
    private readonly PlanRuns _runs = new();
    private PlanPageState _state = new();
    private bool _loaded;
    private bool _filling;
    private CancellationTokenSource? _searchCts;
    /// <summary>The requests the last Apply or Reset started (the fit and the visible section), so Escape stops both.</summary>
    private (PlanTab Tab, CancellationTokenSource Cts)[] _applyRuns = [];
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _searchTimer;
    /// <summary>The section whose run button was pressed, until its answer is there: what it shows is brought into view.</summary>
    private PlanTab? _pressed;
    private AnswerView? _answer;
    /// <summary>What the page held when it was left, the boxes as they were typed, and whether a plan was on screen or
    /// running: a visit without a model of its own (the menu) goes on from there.</summary>
    private static (PlanPageState Inputs, TypedBoxes Typed, bool Planned)? _lastVisit;

    /// <summary>The text boxes in the order of <see cref="TextBoxes"/>, and the rest of "Try other hardware". Applied or
    /// not, right or wrong.</summary>
    private sealed record TypedBoxes(string[] Texts, string Profile, double MemoryPercent, double RamPercent, bool HardwareOpen, bool StorageOpen);

    public PlanPage()
    {
        InitializeComponent();
        foreach (var kv in KvQuantChoices.All)
        {
            PlanKvBox.Items.Add(kv);
            SessionsKvBox.Items.Add(kv);
        }
        PlanKvBox.SelectedIndex = 0;
        SessionsKvBox.SelectedIndex = 0;
        SelectionBox.Items.Add("score");
        SelectionBox.Items.Add("largest");
        SelectionBox.SelectedIndex = 0;

        foreach (var box in new[] { MemoryBox, RamBox, CoresBox, MaxContextBox, OllamaContextBox, DdrBox }) box.TextChanged += (_, _) => OnWhatIfEdited();
        foreach (var nb in new[] { MemoryPercentBox, RamPercentBox }) nb.ValueChanged += (_, _) => OnWhatIfEdited();
        foreach (var box in new[] { SessionsContextBox, UsersBox, SessionsQuantBox }) box.TextChanged += (_, _) => OnSessionsEdited();
        SessionsKvBox.SelectionChanged += (_, _) => OnSessionsEdited();
        foreach (var box in new[] { PlanContextBox, PlanQuantBox }) box.TextChanged += (_, _) => OnPlanEdited();
        PlanKvBox.SelectionChanged += (_, _) => OnPlanEdited();
        PlanTpsBox.ValueChanged += (_, _) => OnPlanEdited();
        foreach (var box in new[] { KeepBox, OsReserveBox, ScratchBox, HeadroomBox, StorageSearchBox }) box.TextChanged += (_, _) => OnStorageEdited();
        SelectionBox.SelectionChanged += (_, _) => OnStorageEdited();
        PerfectBox.Click += (_, _) => OnStorageEdited();
        LimitBox.TextChanged += (_, _) => OnLimitEdited();
        ProfileBox.SelectionChanged += (_, _) => DispatcherQueue.TryEnqueue(OnWhatIfEdited); // the text follows the choice
        ProfileBox.TextSubmitted += (_, _) => DispatcherQueue.TryEnqueue(OnWhatIfEdited);
        ProfileBox.LostFocus += (_, _) => OnWhatIfEdited();
        ProfileBox.RegisterPropertyChangedCallback(ComboBox.TextProperty, (_, _) =>
        {
            // An emptied box means this PC. With the old choice still selected, its name would come back on leaving the box.
            if (_filling || ProfileBox.Text.Length > 0 || ProfileBox.SelectedItem is null) return;
            ProfileBox.SelectedItem = null;
            OnWhatIfEdited();
        });
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        var routeModel = string.IsNullOrWhiteSpace(Route?.Parameter) ? null : Route!.Parameter!.Trim();
        if (IsToolRun)
        {
            _state = PlanLoader.FromStateData(StateData, routeModel);
            FillInputs(_state);
            SelectTab(_state.Tab);
            DrawAll();
            IsReady = true;
            return;
        }
        var last = routeModel is null ? _lastVisit : null;
        _state = last?.Inputs ?? new PlanPageState
        {
            Model = routeModel,
            PlanRequest = new PlanRequest { Model = routeModel },
            SessionsRequest = new ConcurrencyRequest { Model = routeModel },
        };
        FillInputs(_state);
        if (last is { } visit) FillTyped(visit.Typed);
        SelectTab(_state.Tab);
        DrawAll();
        if (last?.Planned == true) Run(PlanTab.Plan);
        IsReady = true;
        _ = LoadProfilesAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        if (!IsToolRun)
            _lastVisit = (new PlanPageState
            {
                Model = Blank(ModelBox.Text),
                WhatIf = _state.WhatIf,
                Tab = CurrentTab,
                PlanRequest = PlanFromInputs(strict: false),
                SessionsRequest = SessionsFromInputs(strict: false),
                StorageRequest = StorageFromInputs(strict: false),
                WhatIfLimit = LimitFromInputs(strict: false) ?? PlanLoader.DefaultWhatIfLimit,
                Plan = _state.Plan.Kind == SectionKind.Idle ? _state.Plan : SectionState<PlanView>.Idle(PlanAgainText),
            },
            new(TextBoxes.Select(b => b.Text).ToArray(), ProfileText() ?? "", MemoryPercentBox.Value, RamPercentBox.Value,
                OtherHardwarePanel.IsExpanded, StorageOptionsPanel.IsExpanded),
            _state.Plan.Kind is SectionKind.Ready or SectionKind.Loading);
        _runs.ChangeHardware();
        for (var i = 0; i < _cts.Length; i++) Cancel((PlanTab)i);
        _searchCts?.Cancel();
        _searchTimer?.Stop();
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        switch (shortcut)
        {
            case AppShortcut.Search:
                ModelBox.Focus(FocusState.Keyboard);
                return true;
            case AppShortcut.Refresh:
                if (IsToolRun) return false;
                Run(CurrentTab);
                return true;
            case AppShortcut.Cancel:
                // Apply and Reset start the visible section and a fit for Models on this hardware: Escape stops both.
                var tabs = _applyRuns.Where(a => ReferenceEquals(_cts[(int)a.Tab], a.Cts)).Select(a => a.Tab).ToList();
                if (_cts[(int)CurrentTab] is not null && !tabs.Contains(CurrentTab)) tabs.Add(CurrentTab);
                if (tabs.Count == 0) return false;
                foreach (var t in tabs) CancelWithNotice(t);
                _applyRuns = [];
                return true;
            default:
                return false;
        }
    }

    private void CancelWithNotice(PlanTab tab)
    {
        Cancel(tab);
        ShowSectionProblem(tab, new LlmFitProblem
        {
            Kind = ProblemKind.Cancelled,
            Title = "Cancelled",
            Body = "Stopped before llmfit finished.",
        });
    }

    private void Cancel(PlanTab tab)
    {
        var i = (int)tab;
        var previous = _cts[i];
        _cts[i] = null;
        previous?.Cancel();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Inputs

    private void FillInputs(PlanPageState s)
    {
        _filling = true;
        ModelBox.Text = s.Model ?? "";
        foreach (var p in s.Profiles) if (!ProfileBox.Items.Contains(p)) ProfileBox.Items.Add(p);
        var w = s.WhatIf;
        if (w.Profile is { } prof) ChooseProfile(prof);
        MemoryBox.Text = w.Memory ?? "";
        MemoryPercentBox.Value = w.MemoryPercent ?? double.NaN;
        RamBox.Text = w.Ram ?? "";
        RamPercentBox.Value = w.RamPercent ?? double.NaN;
        CoresBox.Text = w.CpuCores?.Text ?? "";
        MaxContextBox.Text = w.MaxContext?.Text ?? "";
        OllamaContextBox.Text = w.OllamaContextLength ?? "";
        DdrBox.Text = w.DdrBandwidth ?? "";

        PlanContextBox.Text = s.PlanRequest.Context?.Text ?? "";
        PlanQuantBox.Text = s.PlanRequest.Quant ?? "";
        PlanKvBox.SelectedItem = s.PlanRequest.KvQuant ?? KvQuantChoices.All[0];
        PlanTpsBox.Value = s.PlanRequest.TargetTps ?? double.NaN;

        SessionsContextBox.Text = s.SessionsRequest.Context?.Text ?? "";
        UsersBox.Text = s.SessionsRequest.Users?.Text ?? "";
        SessionsQuantBox.Text = s.SessionsRequest.Quant ?? "";
        SessionsKvBox.SelectedItem = s.SessionsRequest.KvQuant ?? KvQuantChoices.All[0];

        var st = s.StorageRequest;
        KeepBox.Text = st.Keep?.Text ?? "";
        SelectionBox.SelectedItem = st.Selection ?? "score";
        OsReserveBox.Text = st.OsReserve ?? "";
        ScratchBox.Text = st.Scratch ?? "";
        HeadroomBox.Text = st.Headroom?.Text ?? "";
        PerfectBox.IsChecked = st.Perfect;
        StorageSearchBox.Text = st.Search ?? "";
        if (st != new StorageRequest()) StorageOptionsPanel.IsExpanded = true;
        LimitBox.Text = s.WhatIfLimit.Text;
        _filling = false;
        OnWhatIfEdited();
        if (w.HasSingleValues) OtherHardwarePanel.IsExpanded = true;
    }

    private TextBox[] TextBoxes =>
    [
        MemoryBox, RamBox, CoresBox, MaxContextBox, OllamaContextBox, DdrBox, PlanContextBox, PlanQuantBox, SessionsContextBox,
        UsersBox, SessionsQuantBox, KeepBox, OsReserveBox, ScratchBox, HeadroomBox, StorageSearchBox, LimitBox,
    ];

    private void FillTyped(TypedBoxes typed)
    {
        _filling = true;
        foreach (var (box, text) in TextBoxes.Zip(typed.Texts)) box.Text = text;
        MemoryPercentBox.Value = typed.MemoryPercent;
        RamPercentBox.Value = typed.RamPercent;
        ChooseProfile(typed.Profile);
        OtherHardwarePanel.IsExpanded = typed.HardwareOpen;
        StorageOptionsPanel.IsExpanded = typed.StorageOpen;
        _filling = false;
        OnWhatIfEdited();
    }

    private void ChooseProfile(string name)
    {
        if (name.Length > 0 && !ProfileBox.Items.Contains(name)) ProfileBox.Items.Add(name);
        ProfileBox.SelectedItem = name.Length > 0 ? name : null;
        if (name.Length == 0) ProfileBox.Text = "";
    }

    private static double? Num(NumberBox b) => double.IsNaN(b.Value) ? null : b.Value;

    private static CliInteger? ReadInteger(string text, string label, ulong minimum, ulong maximum, bool strict = true)
    {
        if (CliInteger.TryRead(text, minimum, maximum, out var integer) || !strict) return integer;
        throw new FormatException(CliInteger.Refusal(text, label, minimum, maximum));
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>What the box shows. A name typed over a chosen one leaves the old choice selected, so the text counts.</summary>
    private string? ProfileText() => Blank(IsToolRun ? ProfileBox.SelectedItem as string : ProfileBox.Text);

    /// <summary>The what-if from the fields llmfit would accept together: a field turned off by a conflict is not
    /// passed (<c>main.rs:244-270</c>).</summary>
    private WhatIfInput WhatIfFromInputs()
    {
        var profile = ProfileText();
        var hasProfile = profile is not null;
        string? memory = hasProfile ? null : Blank(MemoryBox.Text);
        double? memoryPct = hasProfile || memory is not null ? null : Num(MemoryPercentBox);
        string? ram = hasProfile ? null : Blank(RamBox.Text);
        double? ramPct = hasProfile || ram is not null ? null : Num(RamPercentBox);
        return new WhatIfInput
        {
            Profile = profile,
            Memory = memory,
            MemoryPercent = memoryPct,
            Ram = ram,
            RamPercent = ramPct,
            CpuCores = hasProfile ? null : ReadInteger(CoresBox.Text, "CPU cores", 1, CliInteger.Int32Max),
            MaxContext = ReadInteger(MaxContextBox.Text, "Longest context", 1, CliInteger.Int32Max),
            OllamaContextLength = Blank(OllamaContextBox.Text),
            DdrBandwidth = WhatIfInput.NormalizeDdrBandwidth(DdrBox.Text),
        };
    }

    /// <summary>Turns off the fields llmfit would refuse beside the ones already filled, with the reason shown.</summary>
    private void OnWhatIfEdited()
    {
        if (_filling) return;
        var hasProfile = ProfileText() is not null;
        var memorySet = Blank(MemoryBox.Text) is not null;
        var memoryPctSet = Num(MemoryPercentBox) is not null;
        var ramSet = Blank(RamBox.Text) is not null;
        var ramPctSet = Num(RamPercentBox) is not null;

        MemoryBox.IsEnabled = !hasProfile && !memoryPctSet;
        MemoryPercentBox.IsEnabled = !hasProfile && !memorySet;
        RamBox.IsEnabled = !hasProfile && !ramPctSet;
        RamPercentBox.IsEnabled = !hasProfile && !ramSet;
        CoresBox.IsEnabled = !hasProfile;

        var reasons = new List<string>();
        if (hasProfile) reasons.Add(WhatIfInput.ProfileConflict);
        else
        {
            if (memorySet || memoryPctSet) reasons.Add("llmfit takes graphics memory as a size or as a percent, so filling one turns the other off.");
            if (ramSet || ramPctSet) reasons.Add("llmfit takes RAM as a size or as a percent, so filling one turns the other off.");
        }
        ConflictText.Text = string.Join(" ", reasons);
        ConflictText.Visibility = reasons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e) => ApplyWhatIf();

    /// <summary>The terminal's Ctrl-R: back to this PC as detected, and run again.</summary>
    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        _filling = true;
        ProfileBox.SelectedItem = null;
        ProfileBox.Text = "";
        MemoryBox.Text = RamBox.Text = OllamaContextBox.Text = DdrBox.Text = "";
        CoresBox.Text = MaxContextBox.Text = "";
        MemoryPercentBox.Value = RamPercentBox.Value = double.NaN;
        _filling = false;
        OnWhatIfEdited();
        ApplyWhatIf();
    }

    private void ApplyWhatIf()
    {
        if (IsToolRun) return;
        WhatIfInput hardware;
        try
        {
            hardware = WhatIfFromInputs();
        }
        catch (FormatException ex)
        {
            ConflictText.Text = ex.Message;
            ConflictText.Visibility = Visibility.Visible;
            OtherHardwarePanel.IsExpanded = true; // only the folded boxes can hold a value this refuses
            return;
        }

        OnWhatIfEdited();
        _applyRuns = [];
        _pressed = null;
        _runs.ChangeHardware();
        foreach (var tab in Enum.GetValues<PlanTab>()) Cancel(tab);
        _state = _state with
        {
            WhatIf = hardware,
            Plan = SectionState<PlanView>.Idle("Run llmfit plan to estimate with the currently applied hardware."),
            Sessions = SectionState<ConcurrencyView>.Idle(PlanLoader.ModelIdleText),
            Storage = SectionState<StorageView>.Idle(PlanLoader.StorageIdleText),
            WhatIfModels = SectionState<WhatIfView>.Idle(PlanLoader.WhatIfIdleText),
        };
        DrawAll();

        if (CurrentTab == PlanTab.Plan && string.IsNullOrEmpty(PlanContextBox.Text))
        {
            // Selecting this tab already starts fit.
            SelectTab(PlanTab.WhatIf);
            return;
        }

        Run(PlanTab.WhatIf);
        if (CurrentTab != PlanTab.WhatIf) Run(CurrentTab);
        _applyRuns = new[] { PlanTab.WhatIf, CurrentTab }.Distinct()
            .Where(t => _cts[(int)t] is not null).Select(t => (t, _cts[(int)t]!)).ToArray();
    }

    private async Task LoadProfilesAsync()
    {
        try
        {
            var (names, problem) = await PlanLoader.LoadProfilesAsync(EngineHost.Shared.Client);
            if (!_loaded) return;
            _state = _state with { Profiles = names, ProfilesProblem = problem };
            foreach (var n in names) if (!ProfileBox.Items.Contains(n)) ProfileBox.Items.Add(n);
            if (problem is not null) ToolTipService.SetToolTip(ProfileBox, "llmfit hardware list failed: " + problem);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "Plan: hardware list");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Model picker: llmfit search

    private void ModelBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        OnPlanEdited();
        OnSessionsEdited();
        if (_filling || args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || IsToolRun) return;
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
            _searchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _searchCts = cts;
            var query = ModelBox.Text;
            try
            {
                var v = await ModelPicker.SearchAsync(EngineHost.Shared.Client, query, ct: cts.Token);
                if (!_loaded || cts.IsCancellationRequested || ModelBox.Text != query) return;
                ModelBox.ItemsSource = v.Problem is null ? v.Items : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ErrorReporter.Report(ex, "Plan: model search");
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
        if (CurrentTab is PlanTab.Plan or PlanTab.Sessions) RunPressed(CurrentTab);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Tabs

    private PlanTab CurrentTab =>
        Tabs.SelectedItem == SessionsTabItem ? PlanTab.Sessions :
        Tabs.SelectedItem == StorageTabItem ? PlanTab.Storage :
        Tabs.SelectedItem == WhatIfTabItem ? PlanTab.WhatIf : PlanTab.Plan;

    private void SelectTab(PlanTab tab)
    {
        Tabs.SelectedItem = tab switch
        {
            PlanTab.Sessions => SessionsTabItem,
            PlanTab.Storage => StorageTabItem,
            PlanTab.WhatIf => WhatIfTabItem,
            _ => PlanTabItem,
        };
        ShowSection(tab);
    }

    private void ShowSection(PlanTab tab)
    {
        PlanSection.Visibility = tab == PlanTab.Plan ? Visibility.Visible : Visibility.Collapsed;
        SessionsSection.Visibility = tab == PlanTab.Sessions ? Visibility.Visible : Visibility.Collapsed;
        StorageSection.Visibility = tab == PlanTab.Storage ? Visibility.Visible : Visibility.Collapsed;
        WhatIfSection.Visibility = tab == PlanTab.WhatIf ? Visibility.Visible : Visibility.Collapsed;
        ModelRow.Visibility = tab is PlanTab.Plan or PlanTab.Sessions ? Visibility.Visible : Visibility.Collapsed;
        UpdateFlags();
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (PlanSection is null) return;
        var tab = CurrentTab;
        _pressed = null; // the user went to another section
        ShowSection(tab);
        if (IsToolRun || !_loaded) return;
        // Hardware plan starts from its Run button, with the user's explicit context.
        if (tab != PlanTab.Plan && !_runs.Matches(tab, InputsOf(tab)))
            Run(tab);
    }

    private void SectionRetry_Clicked(object? sender, EventArgs e) => RunPressed(CurrentTab);

    private void PlanRunButton_Click(object sender, RoutedEventArgs e) => RunPressed(PlanTab.Plan);

    private void SessionsRunButton_Click(object sender, RoutedEventArgs e) => RunPressed(PlanTab.Sessions);

    private void StorageRunButton_Click(object sender, RoutedEventArgs e) => RunPressed(PlanTab.Storage);

    private void WhatIfRunButton_Click(object sender, RoutedEventArgs e) => RunPressed(PlanTab.WhatIf);

    private void RunPressed(PlanTab tab)
    {
        _pressed = tab;
        (_answer ??= new(PageScroller)).Press();
        Run(tab);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Running llmfit

    private (string? Model, string Context, string Users, string? Quant, string? KvQuant) ReadSessionsInputs() =>
        (Blank(ModelBox.Text), SessionsContextBox.Text, UsersBox.Text, Blank(SessionsQuantBox.Text),
            SessionsKvBox.SelectedIndex > 0 ? SessionsKvBox.SelectedItem as string : null);

    private (string? Model, string Context, string? Quant, string? KvQuant, double? TargetTps) ReadPlanInputs() =>
        (Blank(ModelBox.Text), PlanContextBox.Text, Blank(PlanQuantBox.Text),
            PlanKvBox.SelectedIndex > 0 ? PlanKvBox.SelectedItem as string : null, Num(PlanTpsBox));

    private (string Keep, int Selection, string OsReserve, string Scratch, string Headroom, bool Perfect, string Search) ReadStorageInputs() =>
        (KeepBox.Text, SelectionBox.SelectedIndex, OsReserveBox.Text, ScratchBox.Text, HeadroomBox.Text, PerfectBox.IsChecked == true, StorageSearchBox.Text);

    /// <summary>The inputs a section's result belongs to: a result shows only while the page still shows them.</summary>
    private object? InputsOf(PlanTab tab) => tab switch
    {
        PlanTab.Plan => ReadPlanInputs(),
        PlanTab.Sessions => ReadSessionsInputs(),
        PlanTab.Storage => ReadStorageInputs(),
        _ => LimitBox.Text,
    };

    /// <summary>True when an option of this section changed: what it shows or still runs no longer belongs to the boxes.</summary>
    private bool Outdated(PlanTab tab)
    {
        if (!_loaded || _filling || IsToolRun || _runs.Matches(tab, InputsOf(tab))) return false;
        _runs.Invalidate(tab);
        Cancel(tab);
        _pressed = null; // an edit, not a press, draws the section now
        return true;
    }

    private void OnStorageEdited()
    {
        if (!Outdated(PlanTab.Storage) || _state.Storage.Kind == SectionKind.Idle) return;
        _state = _state with { Storage = SectionState<StorageView>.Idle("Run llmfit storage with these options.") };
        DrawSection(PlanTab.Storage);
    }

    private void OnLimitEdited()
    {
        if (!Outdated(PlanTab.WhatIf) || _state.WhatIfModels.Kind == SectionKind.Idle) return;
        _state = _state with { WhatIfModels = SectionState<WhatIfView>.Idle("Run llmfit fit with this number.") };
        DrawSection(PlanTab.WhatIf);
    }

    private const string PlanAgainText = "Run llmfit plan with these options.";

    private void OnPlanEdited()
    {
        if (!Outdated(PlanTab.Plan) || _state.Plan.Kind == SectionKind.Idle) return;
        _state = _state with { Plan = SectionState<PlanView>.Idle(PlanAgainText) };
        DrawSection(PlanTab.Plan);
    }

    private void OnSessionsEdited()
    {
        if (!Outdated(PlanTab.Sessions)) return;
        var message = Blank(ModelBox.Text) is null ? PlanLoader.ModelIdleText : "Run llmfit concurrency with these options.";
        _state = _state with { Sessions = SectionState<ConcurrencyView>.Idle(message) };
        DrawSection(PlanTab.Sessions);
    }

    // The four requests from the boxes. Strict: a wrong number throws, with the sentence to show.

    private PlanRequest PlanFromInputs(bool strict = true)
    {
        var inputs = ReadPlanInputs();
        return new PlanRequest
        {
            Model = inputs.Model,
            Context = ReadInteger(inputs.Context, "Context in tokens", 1, CliInteger.Int32Max, strict),
            Quant = inputs.Quant,
            KvQuant = inputs.KvQuant,
            TargetTps = strict ? PlanRequest.CheckTargetSpeed(inputs.TargetTps) : inputs.TargetTps,
        };
    }

    private ConcurrencyRequest SessionsFromInputs(bool strict = true)
    {
        var inputs = ReadSessionsInputs();
        return new ConcurrencyRequest
        {
            Model = inputs.Model,
            Context = ReadInteger(inputs.Context, "Context in tokens", 1, CliInteger.Int32Max, strict),
            Users = ReadInteger(inputs.Users, "People at the same time", 1, CliInteger.Int32Max, strict),
            Quant = inputs.Quant,
            KvQuant = inputs.KvQuant,
        };
    }

    private StorageRequest StorageFromInputs(bool strict = true) => new()
    {
        Keep = ReadInteger(KeepBox.Text, "Models to keep", 1, CliInteger.Int32Max, strict),
        Selection = SelectionBox.SelectedIndex > 0 ? SelectionBox.SelectedItem as string : null,
        OsReserve = Blank(OsReserveBox.Text),
        Scratch = Blank(ScratchBox.Text),
        Headroom = ReadInteger(HeadroomBox.Text, "Keep free (%)", 0, 99, strict),
        Perfect = PerfectBox.IsChecked == true,
        Search = Blank(StorageSearchBox.Text),
    };

    private CliInteger? LimitFromInputs(bool strict = true) => ReadInteger(LimitBox.Text, "How many", 1, 200, strict);

    private void Run(PlanTab tab)
    {
        if (!_loaded || IsToolRun) return;
        var client = EngineHost.Shared.Client;
        var hardware = _state.WhatIf;
        try
        {
            switch (tab)
            {
                case PlanTab.Plan:
                    var plan = PlanFromInputs();
                    _ = RunSectionAsync(tab, ct => PlanLoader.LoadPlanAsync(client, plan, hardware, ct),
                        v => _state = _state with { Plan = v }, InputsOf(tab));
                    break;

                case PlanTab.Sessions:
                    var sessions = SessionsFromInputs();
                    _ = RunSectionAsync(tab, ct => PlanLoader.LoadSessionsAsync(client, sessions, hardware, ct),
                        v => _state = _state with { Sessions = v }, InputsOf(tab));
                    break;

                case PlanTab.Storage:
                    var storage = StorageFromInputs();
                    _ = RunSectionAsync(tab, ct => PlanLoader.LoadStorageAsync(client, storage, hardware, ct),
                        v => _state = _state with { Storage = v }, InputsOf(tab));
                    break;

                default:
                    var limit = LimitFromInputs();
                    _ = RunSectionAsync(tab, ct => PlanLoader.LoadWhatIfAsync(client, hardware, limit, ct),
                        v => _state = _state with { WhatIfModels = v }, InputsOf(tab));
                    break;
            }
        }
        catch (FormatException ex)
        {
            _runs.Invalidate(tab);
            Cancel(tab);
            ShowSectionProblem(tab, new LlmFitProblem { Kind = ProblemKind.InvalidOptions, Title = "Check the input", Body = ex.Message });
        }
    }

    private async Task RunSectionAsync<T>(PlanTab tab, Func<CancellationToken, Task<SectionState<T>>> load,
        Action<SectionState<T>> set, object? options = null) where T : class
    {
        var i = (int)tab;
        var request = _runs.Begin(tab, options);
        Cancel(tab);
        using var cts = new CancellationTokenSource();
        _cts[i] = cts;
        set(SectionState<T>.Loading());
        DrawSection(tab);
        try
        {
            var result = await load(cts.Token);
            if (!MayPublish()) return;
            set(result);
            DrawSection(tab);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "Plan: " + tab);
            if (MayPublish()) ShowSectionProblem(tab, LlmFitProblem.Unreadable(""));
        }
        finally
        {
            if (ReferenceEquals(_cts[i], cts)) _cts[i] = null;
        }

        bool MayPublish() => _loaded && _runs.MayPublish(request, cts.Token) && Equals(request.Options, InputsOf(tab));
    }

    private void ShowSectionProblem(PlanTab tab, LlmFitProblem problem)
    {
        _state = tab switch
        {
            PlanTab.Plan => _state with { Plan = SectionState<PlanView>.Failed(problem) },
            PlanTab.Sessions => _state with { Sessions = SectionState<ConcurrencyView>.Failed(problem) },
            PlanTab.Storage => _state with { Storage = SectionState<StorageView>.Failed(problem) },
            _ => _state with { WhatIfModels = SectionState<WhatIfView>.Failed(problem) },
        };
        DrawSection(tab);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing

    private void DrawAll()
    {
        foreach (var t in Enum.GetValues<PlanTab>()) DrawSection(t);
        UpdateFlags();
    }

    private void UpdateFlags()
    {
        if (FlagsText is null) return;
        var applied = _state.WhatIf.ForTab(CurrentTab);
        FlagsText.Text = "Now planning for " + applied.DescribePlainly() + ".";
        ToolTipService.SetToolTip(FlagsText, applied.IsEmpty ? null : "llmfit runs with: " + applied.Describe());
    }

    private void DrawSection(PlanTab tab)
    {
        switch (tab)
        {
            case PlanTab.Plan: Draw(tab, _state.Plan, PlanLoading, PlanStatus, PlanResult, "Plan_Retry", "", "Hardware plan", DrawPlan); break;
            case PlanTab.Sessions: Draw(tab, _state.Sessions, SessionsLoading, SessionsStatus, SessionsResult, "Plan_SessionsRetry", "", "Choose a model", DrawSessions); break;
            case PlanTab.Storage: Draw(tab, _state.Storage, StorageLoading, StorageStatus, StorageResult, "Plan_StorageRetry", "", "Size an SSD", DrawStorage); break;
            default: Draw(tab, _state.WhatIfModels, WhatIfLoading, WhatIfStatus, WhatIfResult, "Plan_WhatIfRetry", "", "Models on this hardware", DrawWhatIf); break;
        }
    }

    private void Draw<T>(PlanTab tab, SectionState<T> s, LoadingBlock loading, EmptyState status, StackPanel result, string retryId,
        string idleGlyph, string idleTitle, Action<T, StackPanel> draw) where T : class
    {
        loading.Visibility = s.Kind == SectionKind.Loading ? Visibility.Visible : Visibility.Collapsed;
        status.Visibility = s.Kind is SectionKind.Idle or SectionKind.Problem ? Visibility.Visible : Visibility.Collapsed;
        result.Visibility = s.Kind == SectionKind.Ready ? Visibility.Visible : Visibility.Collapsed;
        result.Children.Clear();
        if (s.Kind == SectionKind.Idle)
        {
            status.Glyph = idleGlyph;
            status.Title = idleTitle;
            status.Body = s.IdleText;
            status.ActionText = "";
        }
        else if (s.Kind == SectionKind.Problem) ShowProblem(status, s.Problem!, retryId);
        else if (s.Kind == SectionKind.Ready)
        {
            if (!string.IsNullOrWhiteSpace(s.Stderr))
            {
                var warning = Text(s.Stderr.TrimEnd(), "AppBodySmallTextStyle");
                warning.Ink("CautionTextBrush");
                AutomationProperties.SetLiveSetting(warning, AutomationLiveSetting.Polite);
                result.Children.Add(warning);
            }
            draw(s.View!, result);
        }

        if (_pressed != tab) return;
        // The answer ends the press. Idle is one too: it says which box is still empty.
        if (s.Kind != SectionKind.Loading) _pressed = null;
        if (tab == CurrentTab)
            _answer?.Show(s.Kind switch { SectionKind.Loading => loading, SectionKind.Ready => result, _ => status });
    }

    private void DrawPlan(PlanView v, StackPanel p)
    {
        var head = Stack(8, Heading(v.ModelName), FitBadge(v.CurrentFit, v.Current[0].Value));
        head.Children.Add(KeyValues(v.Header.Select(l => (l.Label, l.Value)), 160));
        head.Children.Add(Text("Note: " + v.Notice, "AppCaptionTextStyle"));
        p.Children.Add(Card(head, "llmfit plan for " + v.ModelName));

        var needs = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        FrameworkElement Need(string title, HardwareNeedView n) =>
            Card(Stack(8, Heading(title, 3), KeyValues([("VRAM", n.Vram), ("RAM", n.Ram), ("CPU cores", n.CpuCores)], 120)), title);
        var cards = new[] { Need("Minimum hardware", v.Minimum), Need("Recommended hardware", v.Recommended),
            Card(Stack(8, Heading("On the hardware llmfit assumes", 3), KeyValues(v.Current.Select(l => (l.Label, l.Value)), 120)), "On the hardware llmfit assumes") };
        Columns(needs, cards);
        p.Children.Add(needs);

        var paths = Table(["Run path", "Feasible", "Minimum", "Speed", "Fit", "Notes"],
            v.RunPaths.Select(r => (IReadOnlyList<string>)[r.Label, r.Feasible, r.Minimum ?? "-", r.Speed ?? "-", r.FitText, string.Join(" ", r.Notes)]),
            [1.2, 0.8, 2.2, 1, 1, 2.4], "Feasible run paths");
        p.Children.Add(Card(Stack(12, Heading("Feasible run paths", 3), paths), "Feasible run paths"));

        var deltas = Stack(8, Heading("Upgrade deltas", 3));
        foreach (var d in v.UpgradeDeltas) deltas.Children.Add(Text(d, "AppBodySmallTextStyle"));
        p.Children.Add(Card(deltas, "Upgrade deltas"));

        if (v.KvAlternatives.Count > 0)
        {
            var kv = Table(["kv", "kv (GB)", "total", "savings", "notes"],
                v.KvAlternatives.Select(a => (IReadOnlyList<string>)[a.Label, a.KvCacheGb, a.TotalGb, a.Savings, a.Note]),
                [1, 1, 1, 1, 3], "KV cache alternatives");
            var bars = Bars("KV cache (GB)", v.KvAlternatives.Select(a => (a.Label, a.KvCacheValue, a.KvCacheGb + " GB")).ToList());
            p.Children.Add(Card(Stack(12, Heading("KV cache alternatives", 3), kv, bars), "KV cache alternatives"));
        }
    }

    private void DrawSessions(ConcurrencyView v, StackPanel p)
    {
        var head = Stack(8, Heading(v.Title));
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        chips.Children.Add(FitBadge(v.Fit, v.FitText));
        chips.Children.Add(Text("Run mode: " + v.RunModeText, "AppBodySmallSecondaryTextStyle", wrap: false));
        head.Children.Add(chips);
        head.Children.Add(KeyValues(v.Pool.Select(l => (l.Label, l.Value)), 220));
        p.Children.Add(Card(head, v.Title));

        var table = Table(["context", "clamp", "KV/session", "sessions"],
            v.Ladder.Select(r => (IReadOnlyList<string>)[r.Context, r.Clamp, r.KvPerSession, r.Sessions]), name: "Sessions per context");
        var bars = Bars("Sessions per context", v.Ladder.Select(r => (r.Context, r.SessionsValue, r.Sessions)).ToList());
        var body = Stack(12, Heading("Sessions per context", 3), table, bars);
        if (v.UsersLine is not null)
        {
            var users = Text(v.UsersLine, "AppBodyTextStyle", semibold: true);
            AutomationProperties.SetLiveSetting(users, AutomationLiveSetting.Polite);
            body.Children.Add(users);
        }
        body.Children.Add(Text(ConcurrencyView.Footer, "AppCaptionTextStyle"));
        p.Children.Add(Card(body, "Sessions per context"));
    }

    private void DrawStorage(StorageView v, StackPanel p)
    {
        // The answer first and large; how llmfit got there follows.
        if (v.HasSuggestedSsd)
        {
            var answer = Stack(4, Text("Suggested SSD", "AppBodySmallSecondaryTextStyle"), Text(v.SuggestedSsd, "AppDisplayTextStyle"),
                Text("Minimum SSD: " + v.MinimumSsd, "AppBodySmallSecondaryTextStyle"));
            var tile = Card(answer, $"Suggested SSD: {v.SuggestedSsd}. Minimum SSD: {v.MinimumSsd}");
            AutomationProperties.SetAutomationId(tile, "Plan_SuggestedSsd");
            p.Children.Add(tile);
        }

        var head = Stack(12, Text(v.LibraryLine, "AppBodyTextStyle", semibold: true));
        if (v.Models.Count > 0)
            head.Children.Add(Table(["Model", "Quant", "Fit", "Runtime", "Score", "Disk (GB)", "Context"],
                v.Models.Select(m => (IReadOnlyList<string>)[m.Model, m.Quant, m.Fit, m.Runtime, m.Score, m.DiskGb, m.Context]),
                [3.2, 1, 1, 1, 0.8, 1, 1], "Library"));
        p.Children.Add(Card(head, "Library"));

        p.Children.Add(Card(Stack(8, Heading("Space", 3), KeyValues(v.Totals.Select(l => (l.Label, l.Value)), 220)), "Space"));
        if (!v.HasSuggestedSsd)
        {
            var tiles = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
            Columns(tiles, [
                new MetricTile { Label = "Minimum SSD", Value = v.MinimumSsd },
                new MetricTile { Label = "Suggested SSD", Value = v.SuggestedSsd },
            ]);
            p.Children.Add(tiles);
        }
        if (v.Models.Count > 0)
            p.Children.Add(Card(Bars("Disk (GB) per model", v.Models.Select(m => (m.Model, m.DiskValue, m.DiskGb + " GB")).ToList()), "Disk per model"));
        foreach (var w in v.Warnings)
        {
            var t = Text(w, "AppBodySmallTextStyle");
            t.Ink("CautionTextBrush");
            AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
            p.Children.Add(t);
        }
        p.Children.Add(Text(v.Notice, "AppCaptionTextStyle"));
    }

    private void DrawWhatIf(WhatIfView v, StackPanel p)
    {
        var machine = Card(Stack(8, Heading("Machine llmfit assumed", 3), KeyValues(v.System.Select(l => (l.Label, l.Value)), 160)), "Machine llmfit assumed");
        ToolTipService.SetToolTip(machine, "llmfit ran with: " + v.Flags);
        p.Children.Add(machine);
        if (v.Models.Count == 0)
        {
            p.Children.Add(Text("llmfit fit returned no models for this hardware.", "AppBodySmallTextStyle"));
            return;
        }
        var table = Table(["Model", "Fit", "Run mode", "Score", "tok/s", "Memory", "Mem %", "Quant"],
            v.Models.Select(m => (IReadOnlyList<string>)[m.Name, m.FitText, m.RunMode, m.Score, m.Tps, m.MemoryGb, m.Utilization, m.BestQuant]),
            [3.4, 1, 1, 0.8, 0.8, 1, 0.9, 0.9], "Models on this hardware");
        p.Children.Add(Card(Stack(12, Heading("Top models for this hardware", 3), table), "Top models for this hardware"));
    }

    /// <summary>Side by side when the column is wide, one per row when narrow.</summary>
    private void Columns(Grid g, IReadOnlyList<FrameworkElement> items)
    {
        foreach (var i in items) g.Children.Add(i);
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
        Arrange(PageColumn.ActualWidth > 0 ? PageColumn.ActualWidth : ActualWidth);
        SizeChangedEventHandler h = (_, e) => Arrange(e.NewSize.Width);
        PageColumn.SizeChanged += h;
        g.Unloaded += (_, _) => PageColumn.SizeChanged -= h;
    }
}
