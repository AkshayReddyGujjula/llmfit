using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Plan;

/// <summary>Where one Plan section is.</summary>
public enum SectionKind
{
    /// <summary>Waiting for input (for example a model, or plan's required context).</summary>
    Idle,
    Loading,
    Ready,
    Problem,
}

/// <summary>One Plan section (hardware plan, sessions, storage, what-if models): its state and its view.</summary>
public sealed record SectionState<T> where T : class
{
    public required SectionKind Kind { get; init; }
    public T? View { get; init; }
    public string Stderr { get; init; } = "";
    public LlmFitProblem? Problem { get; init; }
    /// <summary>Why the section is idle, in plain words.</summary>
    public string IdleText { get; init; } = "";

    public static SectionState<T> Idle(string text) => new() { Kind = SectionKind.Idle, IdleText = text };
    public static SectionState<T> Loading() => new() { Kind = SectionKind.Loading };
    public static SectionState<T> Ready(T view) => new() { Kind = SectionKind.Ready, View = view };
    public static SectionState<T> Failed(LlmFitProblem p) => new() { Kind = SectionKind.Problem, Problem = p };

    public static SectionState<T> From<TDoc>(LlmFitResult<TDoc> r, string what, Func<TDoc, SectionState<T>> build) =>
        r.IsOk && r.Value is not null ? build(r.Value) with { Stderr = r.Stderr } : Failed(LlmFitProblem.From(r, what));
}

/// <summary>A label and llmfit's value for it.</summary>
public sealed record PlanLine(string Label, string Value);

// ---------------------------------------------------------------------------------------------------------------
// plan

/// <summary>The inputs of <c>llmfit plan</c>.</summary>
public sealed record PlanRequest
{
    public string? Model { get; init; }
    /// <summary><c>--context</c>: required by llmfit, with no default. Plan runs only once it is given.</summary>
    public CliInteger? Context { get; init; }
    public string? Quant { get; init; }
    public string? KvQuant { get; init; }
    public double? TargetTps { get; init; }

    /// <summary>The sentence for a target speed llmfit would refuse under the name of its option.</summary>
    public const string TargetSpeedRefusal = "Target speed (tok/s): enter a number above 0.";

    /// <summary>The target speed for llmfit. An empty box stays null; 0 and below throw <see cref="FormatException"/>
    /// with <see cref="TargetSpeedRefusal"/>.</summary>
    public static double? CheckTargetSpeed(double? tps) => tps is <= 0 ? throw new FormatException(TargetSpeedRefusal) : tps;

    public LlmFitInvocation? ToInvocation(GlobalOptions globals)
    {
        if (string.IsNullOrWhiteSpace(Model) || Context is not { } context) return null;
        // Replace the builder's required context before this invocation is run.
        var options = new PlanOptions { Model = Model.Trim(), Context = 1, Quant = Blank(Quant), KvQuant = Blank(KvQuant), TargetTps = TargetTps };
        return CliInteger.WithFlag(LlmFitCommands.Plan(options, globals), "--context", context);
    }

    internal static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>llmfit's <c>--kv-quant</c> values (<c>models.rs:854-861</c>), llmfit's default first.</summary>
public static class KvQuantChoices
{
    public static readonly IReadOnlyList<string> All = ["fp16", "fp8", "q8_0", "q4_0", "tq"];
}

public sealed record HardwareNeedView(string Vram, string Ram, string CpuCores);

public sealed record RunPathView
{
    /// <summary>"GPU", "CPU offload", "CPU-only" (<c>plan.rs:55-62</c>).</summary>
    public required string Label { get; init; }
    /// <summary>"Yes" or "No" (<c>display.rs:1011-1013</c>).</summary>
    public required string Feasible { get; init; }
    public bool? IsFeasible { get; init; }
    /// <summary>The path's minimum, as llmfit's text prints it ("VRAM=6.4 GB RAM=8.0 GB cores=4"), or null.</summary>
    public string? Minimum { get; init; }
    public HardwareNeedView? MinimumParts { get; init; }
    /// <summary>"14.0 tok/s", or null when llmfit gives no speed.</summary>
    public string? Speed { get; init; }
    public FitLevel? Fit { get; init; }
    /// <summary>llmfit's fit text, or "-".</summary>
    public required string FitText { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
}

public sealed record KvAlternativeView
{
    /// <summary>"fp16", or "tq (n/a)" when llmfit says it is not supported (<c>display.rs:1048-1052</c>).</summary>
    public required string Label { get; init; }
    public bool? Supported { get; init; }
    /// <summary>KV cache, GB, two decimals (<c>display.rs:1060</c>).</summary>
    public required string KvCacheGb { get; init; }
    /// <summary>Total memory, GB, two decimals.</summary>
    public required string TotalGb { get; init; }
    /// <summary>"-50%", or "-" (<c>display.rs:1053-1057</c>).</summary>
    public required string Savings { get; init; }
    public string Note { get; init; } = "";
    /// <summary>The KV size as a number, for the bar chart only (llmfit's value).</summary>
    public double KvCacheValue { get; init; }
}

/// <summary><c>llmfit plan --json</c> in llmfit's text form (<c>display.rs:966-1066</c>).</summary>
public sealed record PlanView
{
    public required string ModelName { get; init; }
    public required IReadOnlyList<PlanLine> Header { get; init; }
    public required string Notice { get; init; }
    public required HardwareNeedView Minimum { get; init; }
    public required HardwareNeedView Recommended { get; init; }
    public required IReadOnlyList<RunPathView> RunPaths { get; init; }
    /// <summary>How the model runs on the machine llmfit scored (plan's <c>current</c>).</summary>
    public required IReadOnlyList<PlanLine> Current { get; init; }
    public FitLevel? CurrentFit { get; init; }
    /// <summary>llmfit's upgrade sentences, or "None required for the selected target." (<c>display.rs:1029-1037</c>).</summary>
    public required IReadOnlyList<string> UpgradeDeltas { get; init; }
    public required IReadOnlyList<KvAlternativeView> KvAlternatives { get; init; }
}

public static class PlanViewBuilder
{
    public const string NoDeltas = "None required for the selected target.";

    public static SectionState<PlanView> FromResult(LlmFitResult<PlanDocument> r) => SectionState<PlanView>.From(r, "Plan", FromDocument);

    public static SectionState<PlanView> FromDocument(PlanDocument p)
    {
        if (p.ModelName is null || p.Minimum is null || p.Recommended is null)
            return SectionState<PlanView>.Failed(LlmFitProblem.Unreadable("the plan has no model name or hardware estimate"));

        var header = new List<PlanLine>
        {
            new("Model", p.ModelName),
            new("Provider", Show(p.Provider)),
            new("Context", LlmNumber.Show(p.Context)),
            new("Quantization", Show(p.Quantization)),
            new("Disk (est)", p.DiskSizeGb is null ? LlmNumber.Missing : $"{LlmFitCliFormat.Fixed(p.DiskSizeGb, 2)} GB (weights only)"), // display.rs:971-976
            new("KV cache", Show(p.KvQuant)),
        };
        if (p.TargetTps is not null) header.Add(new("Target TPS", $"{LlmFitCliFormat.Fixed(p.TargetTps, 1)} tok/s")); // display.rs:978-980

        var current = new List<PlanLine>
        {
            new("Fit", LlmFitTerms.ShowFitLevel(p.Current?.FitLevel)),
            new("Run mode", LlmFitTerms.ShowRunMode(p.Current?.RunMode)),
            // The same {:.1} tok/s rule llmfit's text uses for a path speed (display.rs:1026).
            new("Speed", p.Current?.EstimatedTps is null ? LlmNumber.Missing : $"{LlmFitCliFormat.Fixed(p.Current.EstimatedTps, 1)} tok/s"),
        };

        var deltas = p.UpgradeDeltas is { Count: > 0 } d
            ? d.Select(x => Show(x.Description)).ToList()
            : [NoDeltas];

        return SectionState<PlanView>.Ready(new PlanView
        {
            ModelName = p.ModelName,
            Header = header,
            Notice = Show(p.EstimateNotice),
            Minimum = Need(p.Minimum, "Not required"),
            Recommended = Need(p.Recommended, "Not required"),
            RunPaths = (p.RunPaths ?? []).Select(Path).ToList(),
            Current = current,
            CurrentFit = p.Current?.Fit,
            UpgradeDeltas = deltas,
            KvAlternatives = (p.KvAlternatives ?? []).Select(Kv).ToList(),
        });
    }

    /// <summary><c>display.rs:984-1005</c>: VRAM {:.1} GB or <paramref name="noVram"/>, RAM {:.1} GB, cores as printed.</summary>
    public static HardwareNeedView Need(HardwareNeed n, string noVram) => new(
        n.VramGb is null ? noVram : $"{LlmFitCliFormat.Fixed(n.VramGb, 1)} GB",
        n.RamGb is null ? LlmNumber.Missing : $"{LlmFitCliFormat.Fixed(n.RamGb, 1)} GB",
        LlmNumber.Show(n.CpuCores));

    /// <summary><c>display.rs:1008-1028</c>.</summary>
    public static RunPathView Path(RunPathPlan r)
    {
        var min = r.Minimum is null ? null : Need(r.Minimum, "n/a");
        return new RunPathView
        {
            Label = PathLabel(r.Path),
            Feasible = r.Feasible switch { true => "Yes", false => "No", null => LlmNumber.Missing },
            IsFeasible = r.Feasible,
            MinimumParts = min,
            Minimum = min is null ? null : $"VRAM={min.Vram} RAM={min.Ram} cores={min.CpuCores}",
            Speed = r.EstimatedTps is null ? null : $"{LlmFitCliFormat.Fixed(r.EstimatedTps, 1)} tok/s",
            Fit = r.Fit,
            FitText = LlmFitTerms.ShowFitLevel(r.FitLevel),
            Notes = r.Notes ?? [],
        };
    }

    /// <summary><c>plan.rs:55-62</c> <c>PlanRunPath::label</c>.</summary>
    public static string PathLabel(string? path) => path switch
    {
        "gpu" => "GPU",
        "cpu_offload" => "CPU offload",
        "cpu_only" => "CPU-only",
        _ => Show(path),
    };

    /// <summary><c>display.rs:1047-1063</c>.</summary>
    public static KvAlternativeView Kv(KvAlternative a)
    {
        var label = Show(a.KvQuant);
        var savings = a.SavingsFraction is { } s && s.Value > 0.0 && double.IsFinite(s.Value * 100.0)
            ? "-" + LlmFitCliFormat.Fixed(s.Value * 100.0, 0) + "%"
            : "-";
        return new KvAlternativeView
        {
            Label = a.Supported switch { true => label, false => $"{label} (n/a)", null => $"{label} (-)" },
            Supported = a.Supported,
            KvCacheGb = LlmFitCliFormat.Fixed(a.KvCacheGb, 2),
            TotalGb = LlmFitCliFormat.Fixed(a.MemoryRequiredGb, 2),
            Savings = savings,
            Note = a.Note ?? "",
            KvCacheValue = a.KvCacheGb?.Value ?? 0,
        };
    }

    internal static string Show(string? s) => string.IsNullOrWhiteSpace(s) ? LlmNumber.Missing : s;
}

// ---------------------------------------------------------------------------------------------------------------
// concurrency

/// <summary>The inputs of <c>llmfit concurrency</c>.</summary>
public sealed record ConcurrencyRequest
{
    public string? Model { get; init; }
    public string? Quant { get; init; }
    public string? KvQuant { get; init; }
    /// <summary><c>--context</c>: one context instead of llmfit's 4k to 256k ladder.</summary>
    public CliInteger? Context { get; init; }
    public CliInteger? Users { get; init; }

    public LlmFitInvocation? ToInvocation(GlobalOptions globals)
    {
        if (string.IsNullOrWhiteSpace(Model)) return null;
        var options = new ConcurrencyOptions { Model = Model.Trim(), Quant = PlanRequest.Blank(Quant), KvQuant = PlanRequest.Blank(KvQuant) };
        var invocation = CliInteger.WithFlag(LlmFitCommands.Concurrency(options, globals), "--context", Context);
        return CliInteger.WithFlag(invocation, "--users", Users);
    }
}

public sealed record LadderRowView
{
    /// <summary>"4k" (<c>main.rs:3331-3337</c>).</summary>
    public required string Context { get; init; }
    /// <summary>"clamp" or "" (<c>main.rs:3452</c>).</summary>
    public required string Clamp { get; init; }
    /// <summary>"0.56 GB" or "8.0 MiB" (<c>main.rs:3343-3349</c>).</summary>
    public required string KvPerSession { get; init; }
    public required string Sessions { get; init; }
    /// <summary>llmfit's session count, for the bar chart only.</summary>
    public double SessionsValue { get; init; }
}

/// <summary><c>llmfit concurrency --json</c> in llmfit's text form (<c>main.rs:3420-3471</c>).</summary>
public sealed record ConcurrencyView
{
    /// <summary>"Concurrent-session capacity - &lt;model&gt;".</summary>
    public required string Title { get; init; }
    public required string ModelName { get; init; }
    public FitLevel? Fit { get; init; }
    public required string FitText { get; init; }
    public required string RunModeText { get; init; }
    public required IReadOnlyList<PlanLine> Pool { get; init; }
    public required IReadOnlyList<LadderRowView> Ladder { get; init; }
    /// <summary>The --users line, or null without --users (<c>main.rs:3456-3468</c>).</summary>
    public string? UsersLine { get; init; }
    public const string Footer = "Memory-capacity ceiling (sessions resident), not a throughput figure under load.";
}

public static class ConcurrencyViewBuilder
{
    public static SectionState<ConcurrencyView> FromResult(LlmFitResult<ConcurrencyDocument> r) =>
        SectionState<ConcurrencyView>.From(r, "Sessions", FromDocument);

    public static SectionState<ConcurrencyView> FromDocument(ConcurrencyDocument d)
    {
        var e = d.Estimate;
        if (d.Model is null || e is null) return SectionState<ConcurrencyView>.Failed(LlmFitProblem.Unreadable("there is no model or estimate"));
        static string Gb1(LlmNumber? n) => n is null ? LlmNumber.Missing : LlmFitCliFormat.Fixed(n, 1) + " GB";
        var pool = new List<PlanLine>
        {
            // main.rs:3425-3432
            new("Pool", Gb1(e.PoolGb)),
            new("Weights and overhead (resident)", Gb1(e.WeightsResidentGb)),
            new("For KV", Gb1(e.KvBudgetGb)),
            new("Quant", PlanViewBuilder.Show(e.Quant)),
            new("KV", PlanViewBuilder.Show(e.KvQuant)),
            new("Native context", LlmFitCliFormat.ContextShort(e.NativeContext)), // main.rs:3433
        };
        if (e.PerSessionRecurrentGb is { } rec && rec.Value != 0)
            pool.Add(new("Recurrent state per session", LlmFitCliFormat.GbPerSession(rec.Value)));

        string? users = null;
        if (d.TargetUsers is { } u)
            users = d.MaxContextForTarget is { } c
                ? $"{u.Text} concurrent sessions fit up to a {LlmFitCliFormat.ContextShort(c)} context."
                : $"{u.Text} concurrent sessions do not fit at any listed context.";

        return SectionState<ConcurrencyView>.Ready(new ConcurrencyView
        {
            Title = $"Concurrent-session capacity - {d.Model}",
            ModelName = d.Model,
            Fit = d.Fit,
            FitText = LlmFitTerms.ShowFitLevel(d.FitLevel),
            RunModeText = LlmFitTerms.ShowRunMode(d.RunMode),
            Pool = pool,
            Ladder = Ladder(e.Ladder ?? []),
            UsersLine = users,
        });
    }

    /// <summary><c>main.rs:3439-3455</c>: rows that repeat the previous (effective context, sessions) pair are shown once.</summary>
    public static IReadOnlyList<LadderRowView> Ladder(IReadOnlyList<ConcurrencySlot> slots)
    {
        var rows = new List<LadderRowView>();
        (string?, string?)? last = null;
        foreach (var s in slots)
        {
            var key = (s.EffectiveContext?.Text, s.MaxSessions?.Text);
            if (last == key) continue;
            last = key;
            rows.Add(new LadderRowView
            {
                Context = LlmFitCliFormat.ContextShort(s.EffectiveContext),
                Clamp = s.Clamped == true ? "clamp" : "",
                KvPerSession = s.PerSessionKvGb is { } kv ? LlmFitCliFormat.GbPerSession(kv.Value) : LlmNumber.Missing,
                Sessions = LlmNumber.Show(s.MaxSessions),
                SessionsValue = s.MaxSessions?.Value ?? 0,
            });
        }
        return rows;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// storage

/// <summary>The inputs of <c>llmfit storage</c>. Null means llmfit's default.</summary>
public sealed record StorageRequest
{
    public CliInteger? Keep { get; init; }
    public string? Selection { get; init; }
    public string? OsReserve { get; init; }
    public string? Scratch { get; init; }
    public CliInteger? Headroom { get; init; }
    public bool Perfect { get; init; }
    public string? Search { get; init; }

    public LlmFitInvocation ToInvocation(GlobalOptions globals)
    {
        var options = new StorageOptions
        {
            Selection = PlanRequest.Blank(Selection),
            OsReserve = PlanRequest.Blank(OsReserve),
            Scratch = PlanRequest.Blank(Scratch),
            Perfect = Perfect,
            Search = PlanRequest.Blank(Search),
        };
        var invocation = CliInteger.WithFlag(LlmFitCommands.Storage(options, globals), "--keep", Keep);
        return CliInteger.WithFlag(invocation, "--headroom", Headroom);
    }
}

public sealed record StorageRowView
{
    public required string Model { get; init; }
    public required string Quant { get; init; }
    /// <summary>The raw variant name, as llmfit's storage table prints it with <c>{:?}</c> (<c>display.rs:1118</c>).</summary>
    public required string Fit { get; init; }
    public FitLevel? FitLevel { get; init; }
    public required string Runtime { get; init; }
    public required string Score { get; init; }
    public required string DiskGb { get; init; }
    public required string Context { get; init; }
    public double DiskValue { get; init; }
}

/// <summary><c>llmfit storage --json</c> in llmfit's text form (<c>display.rs:1090-1143</c>).</summary>
public sealed record StorageView
{
    public required string LibraryLine { get; init; }
    public required IReadOnlyList<StorageRowView> Models { get; init; }
    public required IReadOnlyList<PlanLine> Totals { get; init; }
    public required string MinimumSsd { get; init; }
    public required string SuggestedSsd { get; init; }
    /// <summary>False when llmfit gave no size (nothing matched, or no drive is large enough).</summary>
    public required bool HasSuggestedSsd { get; init; }
    public required string Notice { get; init; }
    /// <summary>"Warning: ..." lines, llmfit's text.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }
}

public static class StorageViewBuilder
{
    public static SectionState<StorageView> FromResult(LlmFitResult<StorageDocument> r) =>
        SectionState<StorageView>.From(r, "Storage", FromDocument);

    public static SectionState<StorageView> FromDocument(StorageDocument d)
    {
        var s = d.Storage;
        if (s is null) return SectionState<StorageView>.Failed(LlmFitProblem.Unreadable("there is no \"storage\" object"));
        var selection = s.Selection switch
        {
            "largest" => "largest weight storage",
            "score" => "highest score",
            _ => PlanViewBuilder.Show(s.Selection),
        }; // display.rs:1105-1108
        // llmfit's sum of no models is minus zero: adding 0 makes it a plain 0.
        static string Gb2(LlmNumber? n) => n is { } v ? LlmFitCliFormat.Fixed(v.Value + 0.0, 2) + " GB" : LlmNumber.Missing;
        static string Tier(LlmNumber? n) => n is { } v ? $"{v.Text} GB" : "No recommendation"; // display.rs:1132-1136
        var scratch = PlanViewBuilder.Show(s.ScratchPolicy?.Mode);

        return SectionState<StorageView>.Ready(new StorageView
        {
            LibraryLine = $"Library: {LlmNumber.Show(s.SelectedCount)} of {LlmNumber.Show(s.KeepRequested)} requested models ({LlmNumber.Show(s.EligibleCount)} eligible; {selection})",
            Models = (s.Models ?? []).Select(m => new StorageRowView
            {
                Model = PlanViewBuilder.Show(m.Name),
                Quant = PlanViewBuilder.Show(m.BestQuant),
                Fit = PlanViewBuilder.Show(m.FitLevel),
                FitLevel = m.Fit,
                Runtime = LlmFitCliFormat.Runtime(m.Runtime),
                Score = LlmFitCliFormat.Fixed(m.Score, 1),
                DiskGb = LlmFitCliFormat.Fixed(m.DiskSizeGb, 2),
                Context = LlmNumber.Show(m.EffectiveContextLength),
                DiskValue = m.DiskSizeGb?.Value ?? 0,
            }).ToList(),
            Totals =
            [
                // display.rs:1125-1131
                new("Library weights", Gb2(s.LibraryGb)),
                new("OS/apps reserve", Gb2(s.OsReserveGb)),
                new("Scratch", Gb2(s.DownloadScratchGb)),
                new("Scratch policy", scratch),
                new("Required", Gb2(s.NeedGb)),
                new($"Capacity target ({LlmNumber.Show(s.HeadroomPercent)}% free)", Gb2(s.TargetCapacityGb)),
            ],
            MinimumSsd = Tier(s.MinimumSsdGb),
            SuggestedSsd = Tier(s.SuggestedSsdGb),
            HasSuggestedSsd = s.SuggestedSsdGb is not null,
            Notice = PlanViewBuilder.Show(s.EstimateNotice),
            Warnings = (s.Warnings ?? []).Select(w => $"Warning: {w}").ToList(), // display.rs:1140-1142
        });
    }
}

// ---------------------------------------------------------------------------------------------------------------
// what-if: fit under the overrides

public sealed record WhatIfModelRow
{
    public required string Name { get; init; }
    public FitLevel? Fit { get; init; }
    public required string FitText { get; init; }
    public required string RunMode { get; init; }
    public required string Score { get; init; }
    public required string Tps { get; init; }
    public required string MemoryGb { get; init; }
    public required string Utilization { get; init; }
    public required string BestQuant { get; init; }
}

/// <summary><c>llmfit fit --json</c> run with the what-if flags: the machine llmfit assumed, and its top models.
/// Every value is as <c>fit --json</c> printed it (already rounded by llmfit).</summary>
public sealed record WhatIfView
{
    /// <summary>The flags llmfit was run with.</summary>
    public required string Flags { get; init; }
    public required IReadOnlyList<PlanLine> System { get; init; }
    public required IReadOnlyList<WhatIfModelRow> Models { get; init; }
}

public static class WhatIfViewBuilder
{
    public static SectionState<WhatIfView> FromResult(LlmFitResult<FitDocument> r, WhatIfInput input) =>
        SectionState<WhatIfView>.From(r, "What-if", d => FromDocument(d, input));

    public static SectionState<WhatIfView> FromDocument(FitDocument d, WhatIfInput input)
    {
        if (d.System is null) return SectionState<WhatIfView>.Failed(LlmFitProblem.Unreadable("there is no \"system\" object"));
        var s = d.System;
        static string Gb(LlmNumber? n) => n is { } v ? v.Text + " GB" : LlmNumber.Missing;
        // A count the user typed under "CPU cores" stays "cores"; llmfit's own count is logical cores.
        var cores = input.CpuCores is null ? LogicalCores.Text(s.CpuCores) : LlmNumber.Show(s.CpuCores) + " cores";
        var system = new List<PlanLine>
        {
            new("CPU", s.CpuName is null ? LlmNumber.Missing : $"{s.CpuName} ({cores})"),
            new("Total RAM", Gb(s.TotalRamGb)),
            new("Available RAM", Gb(s.AvailableRamGb)),
        };
        // More than one card (in gpus[], so every card is named): one line per group instead of only the first
        // card, saying whether its memory is for one card ("NAME, 8.0 GB") or for each of several ("NAME, 2 cards
        // with 24.0 GB each"; with no memory llmfit gave, only the name and count). With one card, unchanged below.
        var groups = s.Gpus ?? [];
        if (s.HasGpu != false && (groups.Count > 1 || groups.Any(g => g.Count?.AsLong > 1)))
        {
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                var label = i == 0 ? "GPU" : "GPU " + (i + 1).ToString(CultureInfo.InvariantCulture);
                var value = PlanViewBuilder.Show(g.Name);
                if (g.Count?.AsLong > 1)
                    value += $", {LlmNumber.Show(g.Count)} cards" + (g.VramGb is null ? "" : $" with {Gb(g.VramGb)} each");
                else if (g.VramGb is not null)
                    value += $", {Gb(g.VramGb)}";
                system.Add(new PlanLine(label, value));
            }
        }
        else
        {
            system.Add(new("GPU", s.HasGpu == false ? ThisPcLine.NoGraphics : PlanViewBuilder.Show(s.GpuName)));
            system.Add(new(s.UnifiedMemory != true && s.GpuCount?.AsLong > 1 ? "GPU memory (one card)" : "GPU memory", Gb(s.GpuVramGb)));
        }
        system.Add(new("Backend", PlanViewBuilder.Show(s.Backend)));
        if (s.UnifiedMemory is bool u) system.Add(new("Unified memory", u ? "Yes" : "No"));

        return SectionState<WhatIfView>.Ready(new WhatIfView
        {
            Flags = input.Describe(),
            System = system,
            Models = (d.Models ?? []).Where(m => m.Name is not null).Select(m => new WhatIfModelRow
            {
                Name = m.Name!,
                Fit = LlmFitTerms.ParseFitLevel(m.FitLevel),
                FitText = LlmFitTerms.ShowFitLevel(m.FitLevel),
                RunMode = LlmFitTerms.ShowRunMode(m.RunMode),
                Score = LlmNumber.Show(m.Score),
                Tps = LlmNumber.Show(m.EstimatedTps),
                MemoryGb = Gb(m.MemoryRequiredGb),
                Utilization = m.UtilizationPct is { } p ? p.Text + "%" : LlmNumber.Missing,
                BestQuant = PlanViewBuilder.Show(m.BestQuant),
            }).ToList(),
        });
    }
}

/// <summary>Formats an int for an input box.</summary>
internal static class PlanText
{
    public static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);
}
