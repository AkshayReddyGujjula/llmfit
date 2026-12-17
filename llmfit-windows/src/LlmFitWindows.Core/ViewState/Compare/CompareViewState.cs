using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Compare;

/// <summary>What the Compare page asks llmfit <c>diff</c> for: two named models, or llmfit's auto-compare of the top N.</summary>
public sealed record CompareRequest
{
    /// <summary>The route parameter joins two model names with this character: <c>compare:A|B</c>. One name alone
    /// (<c>compare:A</c>) fills the first picker only. Model names in llmfit's catalogue never contain it.</summary>
    public const char RouteSeparator = '|';

    public string? ModelA { get; init; }
    public string? ModelB { get; init; }

    /// <summary>True for llmfit's auto-compare (no model names), with <see cref="Limit"/>, <see cref="Fit"/> and
    /// <see cref="Sort"/>.</summary>
    public bool Auto { get; init; }

    /// <summary><c>-n/--limit</c> (auto only). llmfit's default is 2 and it refuses less than 2.</summary>
    public CliInteger? Limit { get; init; }

    /// <summary><c>--fit</c> (auto only): all, perfect, good, marginal, tight, runnable (llmfit's default).</summary>
    public string? Fit { get; init; }

    /// <summary><c>--sort</c> (auto only): score (llmfit's default), tps, params, mem, ctx, date, use, provider.</summary>
    public string? Sort { get; init; }

    /// <summary>True when the request names both models (or is an auto-compare), so llmfit can run.</summary>
    public bool IsComplete => Auto || (!string.IsNullOrWhiteSpace(ModelA) && !string.IsNullOrWhiteSpace(ModelB));

    /// <summary>The <c>diff</c> flags. Named pairs pass only the names, so llmfit compares them whatever their fit
    /// (<c>main.rs:2348-2352</c>).</summary>
    public LlmFitInvocation ToInvocation(GlobalOptions? globals = null)
    {
        var options = Auto
            ? new DiffOptions { Fit = Blank(Fit), Sort = Blank(Sort) }
            : new DiffOptions { ModelA = ModelA?.Trim(), ModelB = ModelB?.Trim() };
        var invocation = LlmFitCommands.Diff(options, globals);
        return Auto ? CliInteger.WithFlag(invocation, "--limit", Limit) : invocation;
    }

    /// <summary>Reads a route parameter: "A|B", "A", or null.</summary>
    public static CompareRequest FromRouteParameter(string? parameter)
    {
        if (string.IsNullOrWhiteSpace(parameter)) return new CompareRequest();
        var i = parameter.IndexOf(RouteSeparator);
        if (i < 0) return new CompareRequest { ModelA = parameter.Trim() };
        var a = parameter[..i].Trim();
        var b = parameter[(i + 1)..].Trim();
        return new CompareRequest { ModelA = a.Length == 0 ? null : a, ModelB = b.Length == 0 ? null : b };
    }

    /// <summary>The route parameter for two model names ("A|B").</summary>
    public static string ToRouteParameter(string modelA, string? modelB = null) =>
        string.IsNullOrWhiteSpace(modelB) ? modelA.Trim() : modelA.Trim() + RouteSeparator + modelB.Trim();

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>llmfit's <c>--fit</c> values for diff (<c>docs/cli.md</c> diff help), llmfit's default first.</summary>
    public static readonly IReadOnlyList<string> FitChoices = ["runnable", "all", "perfect", "good", "marginal", "tight"];

    /// <summary>llmfit's <c>--sort</c> values, llmfit's default first.</summary>
    public static readonly IReadOnlyList<string> SortChoices = ["score", "tps", "params", "mem", "ctx", "date", "use", "provider"];

    /// <summary>llmfit's <c>SortColumn::label</c> (<c>fit.rs:172-183</c>), used in "sorted by ...".</summary>
    public static string SortLabel(string? sort) => (sort ?? "score").Trim().ToLowerInvariant() switch
    {
        "tps" => "tok/s",
        "params" => "Params",
        "mem" => "Mem%",
        "ctx" => "Ctx",
        "date" => "Date",
        "use" => "Use",
        "provider" => "Provider",
        _ => "Score",
    };
}

/// <summary>Where the Compare page is.</summary>
public enum CompareStateKind
{
    /// <summary>Nothing asked yet: the pickers wait for two models.</summary>
    Idle,
    Loading,
    Ready,
    /// <summary>llmfit did not give a result; see <see cref="CompareViewState.Problem"/>.</summary>
    Problem,
}

/// <summary>A delta hint from llmfit's terminal compare view (<c>tui_ui.rs:1419-1471</c>).</summary>
public enum DeltaHint { None, Up, Down, Same }

/// <summary>The colour llmfit's terminal gives a hint: <c>good</c> or <c>warning</c> (<c>tui_ui.rs:1455-1473</c>).</summary>
public enum DeltaTone { Neutral, Good, Warning }

/// <summary>One value in one model's column.</summary>
public sealed record CompareCell
{
    /// <summary>The value as llmfit's <c>diff</c> text prints it, without the delta (for example "67.7").</summary>
    public required string Text { get; init; }
    /// <summary>llmfit's delta against M1, as its <c>diff</c> text prints it ("(+13.7)"), or null.</summary>
    public string? Delta { get; init; }
    public DeltaHint Hint { get; init; }
    public DeltaTone Tone { get; init; }

    /// <summary>The whole cell as llmfit's <c>diff</c> text prints it ("81.4 (+13.7)").</summary>
    public string CliText => Delta is null ? Text : $"{Text} {Delta}";
}

/// <summary>One attribute row: a label and one cell per model.</summary>
public sealed record CompareRow(string Label, IReadOnlyList<CompareCell> Cells, string? Help = null)
{
    /// <summary>True when every model shows the same text (presentation only: the page may fold such rows).</summary>
    public bool AllSame => Cells.Count > 1 && Cells.All(c => c.CliText == Cells[0].CliText);
}

/// <summary>One model column.</summary>
public sealed record CompareColumn
{
    /// <summary>"M1", "M2", ... as llmfit labels them.</summary>
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Provider { get; init; }
    public FitLevel? Fit { get; init; }
    /// <summary>llmfit's fit text ("Perfect", "Too Tight").</summary>
    public required string FitText { get; init; }
    /// <summary>llmfit's notes for this model, as printed.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>The Compare page's state. Every value is llmfit's, in llmfit's text form.</summary>
public sealed record CompareViewState
{
    public required CompareStateKind Kind { get; init; }
    public CompareRequest Request { get; init; } = new();
    public LlmFitProblem? Problem { get; init; }

    /// <summary>"Comparing 2 model(s) (in the order named; deltas are against M1)" (<c>display.rs:351-358</c>).</summary>
    public string Summary { get; init; } = "";
    public IReadOnlyList<CompareColumn> Columns { get; init; } = [];
    /// <summary>The rows of llmfit's <c>diff</c> text, in its order (<c>display.rs:386-461</c>).</summary>
    public IReadOnlyList<CompareRow> Rows { get; init; } = [];
    /// <summary>The other fields of <c>diff --json</c>, under llmfit's names.</summary>
    public IReadOnlyList<CompareRow> DetailRows { get; init; } = [];
    /// <summary>The machine llmfit scored against (the diff JSON's <c>system</c>).</summary>
    public IReadOnlyList<(string Label, string Value)> System { get; init; } = [];
    /// <summary>True when llmfit put the second named model first (a model that cannot run is never the baseline,
    /// <c>main.rs:2398-2415</c>).</summary>
    public bool OrderChanged { get; init; }
    /// <summary>What llmfit wrote to stderr on a run that succeeded (a warning, such as a fallback it used).</summary>
    public string Stderr { get; init; } = "";

    /// <summary>What the empty page says before the first comparison, for the choice made at the top.</summary>
    public static (string Title, string Body) IdleText(bool topModels) => topModels
        ? ("llmfit's top models", "llmfit picks them from all models, also from less known makers, so they can differ from the top picks on Models. Choose Compare to start.")
        : ("Choose two models", "Search llmfit's catalogue for two models, or switch to llmfit's top models, then choose Compare.");

    public static CompareViewState Idle(CompareRequest? r = null) => new() { Kind = CompareStateKind.Idle, Request = r ?? new() };
    public static CompareViewState Loading(CompareRequest r) => new() { Kind = CompareStateKind.Loading, Request = r };
}

/// <summary>Builds <see cref="CompareViewState"/> from llmfit's <c>diff --json</c>.</summary>
public static class CompareViewStateBuilder
{
    /// <summary>The delta legend llmfit's terminal shows under its compare view (<c>tui_ui.rs:1475-1478</c>).</summary>
    public const string DeltaLegend = "Delta hints: ↑ value increased, ↓ value decreased (for Mem%, lower is better)";

    public static CompareViewState FromResult(LlmFitResult<DiffDocument> r, CompareRequest request)
    {
        if (!r.IsOk) return new() { Kind = CompareStateKind.Problem, Request = request, Problem = LlmFitProblem.From(r, "Compare") };
        var state = FromDocument(r.Value!, request);
        return state.Kind == CompareStateKind.Ready ? state with { Stderr = r.Stderr } : state;
    }

    public static CompareViewState FromDocument(DiffDocument doc, CompareRequest request)
    {
        var models = doc.Models?.Where(m => m is not null).ToList() ?? [];
        if (models.Count < 2)
            return new()
            {
                Kind = CompareStateKind.Problem,
                Request = request,
                // display.rs:352-355: llmfit's own text for fewer than two models.
                Problem = new LlmFitProblem { Kind = ProblemKind.Error, Title = "Nothing to compare", Body = "Need at least 2 models to compare." },
            };
        if (models.Any(m => m.Model?.Name is null)) return Bad(request, "a model has no name");

        var named = !request.Auto;
        var order = named
            ? "in the order named; deltas are against M1"
            : $"sorted by {CompareRequest.SortLabel(request.Sort)}"; // display.rs:343-349
        var columns = models.Select((m, i) => new CompareColumn
        {
            Key = "M" + (i + 1).ToString(CultureInfo.InvariantCulture),
            Name = m.Model!.Name!,
            Provider = Show(m.Model.Provider),
            Fit = m.Fit,
            FitText = LlmFitTerms.ShowFitLevel(m.FitLevel),
            Notes = m.Notes ?? [],
        }).ToList();

        // llmfit takes the exact name, else a part of it that fits one model (main.rs, find_name_index_by_selector).
        var first = request.ModelA?.Trim() ?? "";
        bool Is(int i) => string.Equals(columns[i].Name, first, StringComparison.OrdinalIgnoreCase);
        bool Has(int i) => columns[i].Name.Contains(first, StringComparison.OrdinalIgnoreCase);
        var orderChanged = named && first.Length > 0 && !Is(0) && (Is(1) || (Has(1) && !Has(0)));

        return new CompareViewState
        {
            Kind = CompareStateKind.Ready,
            Request = request,
            Summary = $"Comparing {models.Count.ToString(CultureInfo.InvariantCulture)} model(s) ({order})",
            Columns = columns,
            Rows = MainRows(models),
            DetailRows = DetailRows(models),
            System = SystemRows(doc.System),
            OrderChanged = orderChanged,
        };
    }

    /// <summary>The rows of llmfit's diff text, <c>display.rs:386-461</c>, with llmfit's rounding and deltas.</summary>
    public static IReadOnlyList<CompareRow> MainRows(IReadOnlyList<DiffModel> models)
    {
        var b = models[0];
        double V(LlmNumber? n) => n?.Value ?? 0.0;
        return
        [
            // display.rs:386-393: {:.1} and a delta from M1.
            new CompareRow("Score", models.Select((m, i) => Delta(Fixed1(m.Score), i, V(m.Score) - V(b.Score), higherIsBetter: true, m.Score is null || b.Score is null)).ToList(),
                "llmfit's overall score for this model on this PC."),
            // display.rs:394-399, 473-482: "-" with no speed; no delta when M1 has no speed.
            new CompareRow("Baseline tok/s", models.Select((m, i) => TpsCell(m, b, i)).ToList(),
                "llmfit's estimated decode speed, in tokens per second."),
            // display.rs:400-407: fit emoji and text. The page shows the text with its own fit icon.
            new CompareRow("Fit", models.Select(m => new CompareCell { Text = LlmFitTerms.ShowFitLevel(m.FitLevel) }).ToList()),
            new CompareRow("Run Mode", models.Select(m => new CompareCell { Text = LlmFitTerms.ShowRunMode(m.RunMode) }).ToList()),
            new CompareRow("Runtime", models.Select(m => new CompareCell { Text = LlmFitCliFormat.Runtime(m.Runtime) }).ToList()),
            // display.rs:420-432: {:.1}% and a delta. Lower is better (tui_ui.rs:1466-1470).
            new CompareRow("Memory %", models.Select((m, i) => Delta(m.UtilizationPct is null ? LlmNumber.Missing : Fixed1(m.UtilizationPct) + "%", i,
                V(m.UtilizationPct) - V(b.UtilizationPct), higherIsBetter: false, m.UtilizationPct is null || b.UtilizationPct is null)).ToList(),
                "Share of the memory pool this model needs, as llmfit estimates it."),
            // display.rs:433-440: parameter_count as printed.
            new CompareRow("Params", models.Select(m => new CompareCell { Text = Show(m.Model?.ParameterCount) }).ToList()),
            // display.rs:441-448: "<context_length> tokens", the advertised window.
            new CompareRow("Context", models.Select((m, i) => ContextCell(m, b, i)).ToList(),
                "The model's advertised context window, as llmfit's diff prints it."),
            new CompareRow("Best Quant", models.Select(m => new CompareCell { Text = Show(m.BestQuant) }).ToList()),
            new CompareRow("Provider", models.Select(m => new CompareCell { Text = Show(m.Model?.Provider) }).ToList()),
        ];
    }

    /// <summary>The other <c>diff --json</c> fields. Numbers that llmfit's <c>fit --json</c> rounds use the same
    /// rounding (<c>serve_shared.rs:60-77, 118-123</c>); the rest show as llmfit printed them.</summary>
    public static IReadOnlyList<CompareRow> DetailRows(IReadOnlyList<DiffModel> models)
    {
        CompareRow Row(string label, Func<DiffModel, string> text, string? help = null) =>
            new(label, models.Select(m => new CompareCell { Text = text(m) }).ToList(), help);
        static string R(LlmNumber? n, int d) => LlmFitCliFormat.Rounded(n, d);
        static string Gb(LlmNumber? n)
        {
            if (n is null) return LlmNumber.Missing;
            var text = LlmFitCliFormat.Rounded(n, 2);
            return text == LlmNumber.Missing ? LlmNumber.Missing : text + " GB";
        }
        static string YesNo(bool? b) => b switch { true => "Yes", false => "No", null => LlmNumber.Missing };
        static string Join(IReadOnlyList<string>? l) => l is { Count: > 0 } ? string.Join(", ", l) : LlmNumber.Missing;

        return
        [
            Row("Use", m => Show(m.UseCase)),
            Row("Memory required", m => Gb(m.MemoryRequiredGb)),
            Row("Memory available", m => Gb(m.MemoryAvailableGb)),
            Row("MoE offloaded", m => Gb(m.MoeOffloadedGb)),
            Row("Quality score", m => R(m.ScoreComponents?.Quality, 1)),
            Row("Speed score", m => R(m.ScoreComponents?.Speed, 1)),
            Row("Fit score", m => R(m.ScoreComponents?.Fit, 1)),
            Row("Context score", m => R(m.ScoreComponents?.Context, 1)),
            Row("Effective context", m => Tokens(m.EffectiveContextLength), "The context length llmfit used for this estimate."),
            Row("Usable context", m => Tokens(m.UsableContext), "The largest context llmfit estimates fits in memory."),
            Row("Prefill tok/s", m => R(m.PrefillTps, 1)),
            Row("TTFT (ms)", m => R(m.TtftMs, 1)),
            Row("Measured tok/s", m => LlmNumber.Show(m.MeasuredTps?.TokS)),
            Row("Estimate confidence", m => Show(m.EstimateConfidence)),
            Row("Estimate method", m => Show(m.EstimateBasis?.Method)),
            Row("Efficiency", m => LlmNumber.Show(m.EstimateBasis?.Efficiency)),
            Row("Installed", m => YesNo(m.Installed)),
            Row("Fits with TurboQuant", m => YesNo(m.FitsWithTurboquant)),
            Row("TP size", m => LlmNumber.Show(m.TpSize)),
            Row("PP size", m => LlmNumber.Show(m.PpSize)),
            Row("Layout refusal", m => Show(m.LayoutRefusal?.Message ?? m.LayoutRefusal?.Reason)),
            Row("Catalogue quant", m => Show(m.Model?.Quantization)),
            Row("Min RAM", m => m.Model?.MinRamGb is { } n ? n.Text + " GB" : LlmNumber.Missing),
            Row("Recommended RAM", m => m.Model?.RecommendedRamGb is { } n ? n.Text + " GB" : LlmNumber.Missing),
            Row("Min VRAM", m => m.Model?.MinVramGb is { } n ? n.Text + " GB" : LlmNumber.Missing),
            Row("MoE", m => YesNo(m.Model?.IsMoe)),
            Row("Architecture", m => Show(m.Model?.Architecture)),
            Row("Capabilities", m => Join(m.Model?.Capabilities)),
            Row("Licence", m => Show(m.Model?.License)),
            Row("Released", m => Show(m.Model?.ReleaseDate)),
        ];
    }

    /// <summary>The <c>system</c> object: CPU and RAM with llmfit's <c>SystemSpecs::display</c> rounding
    /// (<c>hardware.rs:3094-3105</c>), the rest as printed.</summary>
    public static IReadOnlyList<(string Label, string Value)> SystemRows(DiffSystem? s)
    {
        if (s is null) return [];
        static string Gb(LlmNumber? n) => n is null ? LlmNumber.Missing : LlmFitCliFormat.Fixed(n, 2) + " GB";
        var rows = new List<(string, string)>
        {
            ("CPU", s.CpuName is null ? LlmNumber.Missing : $"{s.CpuName} ({LogicalCores.Text(s.TotalCpuCores)})"),
            ("Total RAM", Gb(s.TotalRamGb)),
            ("Available RAM", Gb(s.AvailableRamGb)),
            ("Backend", LlmFitCliFormat.Backend(s.Backend)),
        };
        // More than one card (in gpus[], so every card is named): one line per group, with its own memory and,
        // for a group of more than one, how many cards share that memory each. With one card, the lines below
        // are unchanged.
        var groups = s.Gpus?.Where(g => g is not null).ToList() ?? [];
        if (s.HasGpu != false && (groups.Count > 1 || groups.Any(g => g.Count?.AsLong > 1)))
        {
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                var label = i == 0 ? "GPU" : "GPU " + (i + 1).ToString(CultureInfo.InvariantCulture);
                var value = Show(g.Name);
                if (g.Count?.AsLong > 1)
                    value += $", {LlmNumber.Show(g.Count)} cards" + (g.VramGb is null ? "" : $" with {Gb(g.VramGb)} each");
                else if (g.VramGb is not null)
                    value += $", {Gb(g.VramGb)}";
                rows.Add((label, value));
            }
        }
        else
        {
            rows.Add(("GPU", s.HasGpu == false ? ThisPcLine.NoGraphics : Show(s.GpuName)));
            rows.Add((s.UnifiedMemory != true && s.GpuCount?.AsLong > 1 ? "GPU memory (one card)" : "GPU memory", Gb(s.GpuVramGb)));
        }
        if (s.UnifiedMemory is bool u) rows.Add(("Unified memory", u ? "Yes" : "No"));
        return rows;
    }

    private static CompareCell Delta(string text, int index, double delta, bool higherIsBetter, bool missing)
    {
        if (index == 0 || missing) return new CompareCell { Text = text };
        return new CompareCell { Text = text, Delta = LlmFitCliFormat.DeltaText(delta), Hint = Hint(delta, 0.05), Tone = Tone(delta, higherIsBetter) };
    }

    private static CompareCell TpsCell(DiffModel m, DiffModel b, int index)
    {
        // fit.rs:1647-1649 reports_speed: a refused layout has no speed. (tp_layout_invalid is not in the JSON.)
        if (m.LayoutRefusal is not null || m.EstimatedTps is null) return new CompareCell { Text = LlmNumber.Missing };
        var text = LlmFitCliFormat.Fixed(m.EstimatedTps, 1);
        if (index == 0 || b.LayoutRefusal is not null || b.EstimatedTps is null) return new CompareCell { Text = text, Hint = index == 0 ? DeltaHint.None : DeltaHint.Same };
        var d = m.EstimatedTps.Value.Value - b.EstimatedTps.Value.Value;
        return new CompareCell { Text = text, Delta = LlmFitCliFormat.DeltaText(d), Hint = Hint(d, 0.05), Tone = Tone(d, true) };
    }

    private static CompareCell ContextCell(DiffModel m, DiffModel b, int index)
    {
        var text = m.Model?.ContextLength is { } c ? c.Text + " tokens" : LlmNumber.Missing;
        if (index == 0 || m.Model?.ContextLength?.AsLong is not long mc || b.Model?.ContextLength?.AsLong is not long bc)
            return new CompareCell { Text = text };
        // tui_ui.rs:1449-1455, 1472: the context hint (no number: llmfit's diff text prints none here).
        var d = mc - bc;
        return new CompareCell { Text = text, Hint = d > 0 ? DeltaHint.Up : d < 0 ? DeltaHint.Down : DeltaHint.Same, Tone = d >= 0 ? DeltaTone.Good : DeltaTone.Warning };
    }

    private static DeltaHint Hint(double d, double eps) => d > eps ? DeltaHint.Up : d < -eps ? DeltaHint.Down : DeltaHint.Same;

    private static DeltaTone Tone(double d, bool higherIsBetter) =>
        higherIsBetter ? (d >= 0 ? DeltaTone.Good : DeltaTone.Warning) : (d <= 0 ? DeltaTone.Good : DeltaTone.Warning);

    private static string Fixed1(LlmNumber? n) => LlmFitCliFormat.Fixed(n, 1);

    private static string Tokens(LlmNumber? n) => n is { } v ? v.Text + " tokens" : LlmNumber.Missing;

    private static string Show(string? s) => string.IsNullOrWhiteSpace(s) ? LlmNumber.Missing : s;

    private static CompareViewState Bad(CompareRequest r, string detail) =>
        new() { Kind = CompareStateKind.Problem, Request = r, Problem = LlmFitProblem.Unreadable(detail) };
}
