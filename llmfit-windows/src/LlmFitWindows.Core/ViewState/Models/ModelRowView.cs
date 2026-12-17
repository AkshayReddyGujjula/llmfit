using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// One row of the Models table: llmfit's values as text, exactly as llmfit printed them in its JSON, with "-" for a
/// value llmfit did not give. Built from a <c>fit</c>/<c>recommend</c> row (<see cref="FromFit"/>) or from a
/// catalogue row of <c>list</c>/<c>search</c> (<see cref="FromCatalog"/>), which has no fit fields.
/// Nothing here is worked out: every cell is a field llmfit printed, or llmfit's own display rule for it (cited).
/// </summary>
public sealed class ModelRowView
{
    public const string Missing = LlmNumber.Missing;

    /// <summary>The model name exactly as llmfit printed it (used to open Model detail).</summary>
    public required string Name { get; init; }

    public string Provider { get; init; } = Missing;

    /// <summary><c>parameter_count</c>, a display size such as "8.2B".</summary>
    public string Params { get; init; } = Missing;

    /// <summary><c>category</c> (fit rows): General, Coding, Reasoning, Chat, Multimodal, Embedding. Catalogue rows have
    /// no category, so this is "-" there.</summary>
    public string UseCase { get; init; } = Missing;

    /// <summary><c>release_date</c>, or "-".</summary>
    public string Date { get; init; } = Missing;

    /// <summary>True for rows from <c>fit</c>, <c>info</c> or <c>recommend</c>; false for catalogue rows.</summary>
    public bool HasFit { get; init; }

    /// <summary>The fit level, null for catalogue rows or a word this app does not know.</summary>
    public FitLevel? Fit { get; init; }

    /// <summary>What the status cell says: llmfit's fit word, or "Non-runnable" when the runtime is unsupported
    /// (display.rs:144-150). "-" for catalogue rows.</summary>
    public string FitText { get; init; } = Missing;

    /// <summary>True when llmfit's runtime is <c>unsupported</c> (backend-incompatible rows from
    /// <c>--show-incompatible</c>).</summary>
    public bool NonRunnable { get; init; }

    /// <summary><c>score</c> as printed (1 dp in JSON).</summary>
    public string Score { get; init; } = Missing;

    /// <summary>The speed cell (display.rs:751-757): measured <c>tok_s</c> when llmfit attached one, "-" when the
    /// layout was refused, else <c>estimated_tps</c>.</summary>
    public string Tps { get; init; } = Missing;

    /// <summary>True when <see cref="Tps"/> is llmfit's measured value (the CLI marks it with a tick).</summary>
    public bool TpsMeasured { get; init; }

    /// <summary><c>best_quant</c> for fit rows, <c>quantization</c> for catalogue rows; "-" when llmfit cleared it.</summary>
    public string Quant { get; init; } = Missing;

    /// <summary>llmfit's run mode label (GPU, TP, PP, TP+PP, MoE, CPU+GPU, CPU); "-" for unsupported rows
    /// (display.rs:163-167) and catalogue rows.</summary>
    public string Mode { get; init; } = Missing;

    /// <summary>The runtime label (llama.cpp, MLX, vLLM, bitnet.cpp, unsupported).</summary>
    public string Runtime { get; init; } = Missing;

    /// <summary><c>utilization_pct</c> as printed, without the % sign.</summary>
    public string MemPct { get; init; } = Missing;

    /// <summary><c>memory_required_gb</c> as printed.</summary>
    public string MemoryGb { get; init; } = Missing;

    /// <summary><c>memory_available_gb</c> as printed.</summary>
    public string AvailableGb { get; init; } = Missing;

    /// <summary><c>moe_offloaded_gb</c> as printed: the RAM a MoE model needs beside <see cref="MemoryGb"/>, which is then its
    /// graphics memory alone. "-" when llmfit gave none or zero.</summary>
    public string RamBesideGb { get; init; } = Missing;

    /// <summary>The memory cell, as llmfit's detail view words it: "required / available GB" (display.rs:307), and the RAM
    /// beside it when there is some. That part stays on one line.</summary>
    public string MemoryCell =>
        (MemoryGb == Missing ? Missing : AvailableGb == Missing ? $"{MemoryGb} GB" : $"{MemoryGb} / {AvailableGb} GB")
        + (MemoryGb == Missing || RamBesideGb == Missing ? "" : $" +\u00A0{RamBesideGb}\u00A0GB\u00A0RAM");

    /// <summary><c>disk_size_gb</c> as printed.</summary>
    public string DiskGb { get; init; } = Missing;

    /// <summary>llmfit's context cell (fit.rs:1677 context_display, fit.rs:3082 fmt_ctx_tokens): "262k", or
    /// "262k→8k" when the usable context is below the native one. Catalogue rows: list's
    /// <c>{context_length / 1000}k</c> (display.rs list table).</summary>
    public string Context { get; init; } = Missing;

    /// <summary><c>estimate_confidence_label</c> as printed (for example "estimated").</summary>
    public string Confidence { get; init; } = Missing;

    /// <summary><c>installed</c>: llmfit found this model in a local runtime.</summary>
    public bool Installed { get; init; }

    /// <summary>The fit row behind this view (null for catalogue rows). Filters read its raw fields.</summary>
    public FitModel? Source { get; init; }

    /// <summary>The catalogue row behind this view (null for fit rows).</summary>
    public CatalogModel? CatalogSource { get; init; }

    /// <summary>Builds a row from llmfit's <c>fit</c>, <c>info</c> or <c>recommend</c> object.</summary>
    public static ModelRowView FromFit(FitModel m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var nonRunnable = LlmFitTerms.ParseRuntime(m.Runtime) == Wire.Runtime.Unsupported;
        return new ModelRowView
        {
            Name = m.Name ?? Missing,
            Provider = Show(m.Provider),
            Params = Show(m.ParameterCount),
            UseCase = Show(m.Category),
            Date = Show(m.ReleaseDate),
            HasFit = true,
            Fit = m.Fit,
            FitText = nonRunnable ? NonRunnableText : FitWord(m),
            NonRunnable = nonRunnable,
            Score = LlmNumber.Show(m.Score),
            Tps = TpsCell(m, out var measured),
            TpsMeasured = measured,
            Quant = Show(m.BestQuant),
            Mode = nonRunnable ? Missing : Show(m.RunModeLabel ?? (m.RunMode is null ? null : LlmFitTerms.ShowRunMode(m.RunMode))),
            Runtime = Show(m.RuntimeLabel ?? (m.Runtime is null ? null : LlmFitTerms.ShowRuntime(m.Runtime))),
            MemPct = LlmNumber.Show(m.UtilizationPct),
            MemoryGb = LlmNumber.Show(m.MemoryRequiredGb),
            AvailableGb = LlmNumber.Show(m.MemoryAvailableGb),
            RamBesideGb = m.MoeOffloadedGb is { Value: > 0 } ? LlmNumber.Show(m.MoeOffloadedGb) : Missing,
            DiskGb = LlmNumber.Show(m.DiskSizeGb),
            Context = ContextCell(m.ContextLength, m.UsableContext),
            Confidence = Show(m.EstimateConfidenceLabel ?? m.EstimateConfidence),
            Installed = m.Installed == true,
            Source = m,
        };
    }

    /// <summary>Builds a row from a <c>list</c> or <c>search</c> catalogue entry: catalogue facts only, every fit
    /// column "-" (page spec models.md section 3: never render fit columns from a list/search row).</summary>
    public static ModelRowView FromCatalog(CatalogModel c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new ModelRowView
        {
            Name = c.Name ?? Missing,
            Provider = Show(c.Provider),
            Params = Show(c.ParameterCount),
            UseCase = Missing,
            Date = Show(c.ReleaseDate),
            HasFit = false,
            Quant = Show(c.Quantization),
            Context = c.ContextLength is { } cl && cl.AsLong is long n ? $"{n / 1000}k" : Missing,
            CatalogSource = c,
        };
    }

    /// <summary>What the CLI prints for a backend-incompatible row (display.rs:146).</summary>
    public const string NonRunnableText = "Non-runnable";

    /// <summary>The measured-value mark the CLI appends (display.rs:753).</summary>
    public const string MeasuredMark = "✓";

    private static string FitWord(FitModel m) =>
        m.FitLabel is { Length: > 0 } label ? label : LlmFitTerms.ShowFitLevel(m.FitLevel);

    /// <summary>display.rs:751-757 tps_cell: measured tok_s, else "-" when llmfit does not report a speed (a refused
    /// layout, fit.rs:1647 reports_speed), else estimated_tps.</summary>
    internal static string TpsCell(FitModel m, out bool measured)
    {
        measured = false;
        if (m.MeasuredTps?.TokS is { } tok)
        {
            measured = true;
            return tok.Text;
        }
        if (m.LayoutRefusal is not null) return Missing;
        return LlmNumber.Show(m.EstimatedTps);
    }

    /// <summary>fit.rs:1677 context_display with fit.rs:3082 fmt_ctx_tokens.</summary>
    internal static string ContextCell(LlmNumber? contextLength, LlmNumber? usableContext)
    {
        if (contextLength?.AsLong is not long native) return Missing;
        var text = Tokens(native);
        if (usableContext?.AsLong is long usable && usable < native) text += "→" + Tokens(usable);
        return text;
    }

    private static string Tokens(long t) => t >= 1000 ? $"{t / 1000}k" : t.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Show(string? s) => string.IsNullOrWhiteSpace(s) ? Missing : s;
}
