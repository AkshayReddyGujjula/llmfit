using System.Globalization;

namespace LlmFitWindows.Core.Engine;

// The per-command options. Each property is one llmfit flag; null, false or empty means "not passed", so
// llmfit's own default applies. Values are passed as typed; llmfit validates them.

/// <summary><c>fit</c> flags.</summary>
public sealed record FitOptions
{
    /// <summary><c>--show-incompatible</c>.</summary>
    public bool ShowIncompatible { get; init; }
    /// <summary><c>-p/--perfect</c>.</summary>
    public bool Perfect { get; init; }
    /// <summary><c>--tool-use</c>.</summary>
    public bool ToolUse { get; init; }
    /// <summary><c>--providers a,b</c>.</summary>
    public IReadOnlyList<string> Providers { get; init; } = [];
    /// <summary><c>-n/--limit</c>.</summary>
    public int? Limit { get; init; }
    /// <summary><c>--sort</c>: score, tps, params, mem, ctx, date, use, provider.</summary>
    public string? Sort { get; init; }
    /// <summary><c>--codes</c>: machine codes instead of display strings.</summary>
    public bool Codes { get; init; }
}

/// <summary><c>recommend</c> flags.</summary>
public sealed record RecommendOptions
{
    /// <summary><c>-n/--limit</c> (llmfit's default is 5).</summary>
    public int? Limit { get; init; }
    /// <summary><c>--use-case</c>: general, coding, reasoning, chat, multimodal, embedding.</summary>
    public string? UseCase { get; init; }
    /// <summary><c>--min-fit</c>: perfect, good, marginal.</summary>
    public string? MinFit { get; init; }
    /// <summary><c>--runtime</c>: mlx, llamacpp, vllm, bitnetcpp, any.</summary>
    public string? Runtime { get; init; }
    /// <summary><c>--force-runtime</c>.</summary>
    public string? ForceRuntime { get; init; }
    /// <summary><c>--capability a,b</c>: vision, tool_use, audio, tts.</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];
    /// <summary><c>--license a,b</c>.</summary>
    public IReadOnlyList<string> Licenses { get; init; } = [];
    /// <summary><c>--output-llamacpp</c>.</summary>
    public bool OutputLlamaCpp { get; init; }
    /// <summary><c>--codes</c>.</summary>
    public bool Codes { get; init; }
}

/// <summary><c>diff</c> flags. Give both models, or neither for llmfit's auto-compare of the top N.</summary>
public sealed record DiffOptions
{
    public string? ModelA { get; init; }
    public string? ModelB { get; init; }
    /// <summary><c>--sort</c>.</summary>
    public string? Sort { get; init; }
    /// <summary><c>--fit</c>: all, perfect, good, marginal, tight, runnable.</summary>
    public string? Fit { get; init; }
    /// <summary><c>-n/--limit</c> (at least 2).</summary>
    public int? Limit { get; init; }
}

/// <summary><c>plan</c> flags.</summary>
public sealed record PlanOptions
{
    public required string Model { get; init; }
    /// <summary><c>--context</c> (required by llmfit).</summary>
    public required int Context { get; init; }
    /// <summary><c>--quant</c>.</summary>
    public string? Quant { get; init; }
    /// <summary><c>--kv-quant</c>: fp16, fp8, q8_0, q4_0, tq.</summary>
    public string? KvQuant { get; init; }
    /// <summary><c>--target-tps</c>.</summary>
    public double? TargetTps { get; init; }
}

/// <summary><c>concurrency</c> flags.</summary>
public sealed record ConcurrencyOptions
{
    public required string Model { get; init; }
    public string? Quant { get; init; }
    public string? KvQuant { get; init; }
    public int? Context { get; init; }
    /// <summary><c>--users</c>.</summary>
    public int? Users { get; init; }
}

/// <summary><c>storage</c> flags.</summary>
public sealed record StorageOptions
{
    /// <summary><c>--keep</c> (llmfit's default is 3).</summary>
    public int? Keep { get; init; }
    /// <summary><c>--selection</c>: score, largest.</summary>
    public string? Selection { get; init; }
    /// <summary><c>--os-reserve</c>: a size such as 100G.</summary>
    public string? OsReserve { get; init; }
    /// <summary><c>--scratch</c>: auto or a size.</summary>
    public string? Scratch { get; init; }
    /// <summary><c>--headroom</c>: 0 to 99.</summary>
    public int? Headroom { get; init; }
    /// <summary><c>--perfect</c>.</summary>
    public bool Perfect { get; init; }
    /// <summary><c>--search</c>.</summary>
    public string? Search { get; init; }
}

/// <summary><c>download</c> flags.</summary>
public sealed record DownloadOptions
{
    public required string Model { get; init; }
    /// <summary><c>-q/--quant</c>.</summary>
    public string? Quant { get; init; }
    /// <summary><c>--budget</c> in GB.</summary>
    public double? Budget { get; init; }
    /// <summary><c>--list</c>: list the files instead of downloading.</summary>
    public bool List { get; init; }
    /// <summary><c>--output-dir</c>.</summary>
    public string? OutputDir { get; init; }
}

/// <summary><c>run</c> flags.</summary>
public sealed record RunOptions
{
    public required string Model { get; init; }
    /// <summary><c>--server</c>: start llama-server instead of llama-cli.</summary>
    public bool Server { get; init; }
    /// <summary><c>--port</c> (llmfit's default is 8080).</summary>
    public int? Port { get; init; }
    /// <summary><c>-g/--ngl</c>.</summary>
    public int? Ngl { get; init; }
    /// <summary><c>-c/--ctx-size</c>.</summary>
    public int? CtxSize { get; init; }
}

/// <summary><c>bench</c> flags. Sharing (<c>--share</c>) is left out of the app.</summary>
public sealed record BenchOptions
{
    public string? Model { get; init; }
    /// <summary><c>--provider</c>: auto, ollama, vllm, ferrum, lmstudio, mlx, llamacpp.</summary>
    public string? Provider { get; init; }
    /// <summary><c>--url</c>.</summary>
    public string? Url { get; init; }
    /// <summary><c>--runs</c>.</summary>
    public int? Runs { get; init; }
    /// <summary><c>--all</c>.</summary>
    public bool All { get; init; }
    /// <summary><c>--quality</c>.</summary>
    public bool Quality { get; init; }
    /// <summary><c>--routing</c>.</summary>
    public bool Routing { get; init; }
    /// <summary><c>--tool-calls</c>.</summary>
    public bool ToolCalls { get; init; }
    /// <summary><c>--roles a,b</c>.</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];
    /// <summary><c>--quality-config</c>: a YAML path.</summary>
    public string? QualityConfig { get; init; }
    /// <summary><c>--skip a,b</c>.</summary>
    public IReadOnlyList<string> Skip { get; init; } = [];
}

/// <summary><c>update</c> flags.</summary>
public sealed record UpdateOptions
{
    /// <summary><c>--trending</c>.</summary>
    public int? Trending { get; init; }
    /// <summary><c>--downloads</c>.</summary>
    public int? Downloads { get; init; }
    /// <summary><c>--token</c>. llmfit also reads HF_TOKEN itself.</summary>
    public string? Token { get; init; }
    /// <summary><c>--status</c>: print the cache status only.</summary>
    public bool Status { get; init; }
    /// <summary><c>--clear</c>: clear the cache.</summary>
    public bool Clear { get; init; }
}

/// <summary>
/// Builds every llmfit command line the app runs. Pages call these and pass the result to
/// <see cref="LlmFitClient"/> (quick commands) or <see cref="LongCommandRunner"/> (download, run, bench, update).
/// </summary>
public static class LlmFitCommands
{
    public static LlmFitInvocation System(GlobalOptions? g = null) => Make(LlmFitCommandKind.System, ["system"], g);

    public static LlmFitInvocation HardwareList(GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.HardwareList, ["hardware", "list"], g);

    public static LlmFitInvocation HardwareShow(string nameOrPath, GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.HardwareShow, ["hardware", "show"], g, positionals: [nameOrPath]);

    public static LlmFitInvocation HardwarePath(GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.HardwarePath, ["hardware", "path"], g);

    /// <summary><c>doctor</c> prints a Markdown report even with --json.</summary>
    public static LlmFitInvocation Doctor(GlobalOptions? g = null) => Make(LlmFitCommandKind.Doctor, ["doctor"], g);

    public static LlmFitInvocation Fit(FitOptions? o = null, GlobalOptions? g = null)
    {
        o ??= new FitOptions();
        var f = new Flags();
        f.Switch("--show-incompatible", o.ShowIncompatible).Switch("--perfect", o.Perfect).Switch("--tool-use", o.ToolUse)
         .List("--providers", o.Providers).Value("--limit", o.Limit).Value("--sort", o.Sort).Switch("--codes", o.Codes);
        return Make(LlmFitCommandKind.Fit, ["fit"], g, f);
    }

    /// <summary><c>list</c>: the whole catalogue (llmfit has no limit flag here; the JSON is large).</summary>
    public static LlmFitInvocation List(string? sort = null, GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.List, ["list"], g, new Flags().Value("--sort", sort));

    public static LlmFitInvocation Search(string query, GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.Search, ["search"], g, positionals: [query]);

    public static LlmFitInvocation Info(string model, bool codes = false, GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.Info, ["info"], g, new Flags().Switch("--codes", codes), [model]);

    public static LlmFitInvocation Recommend(RecommendOptions? o = null, GlobalOptions? g = null)
    {
        o ??= new RecommendOptions();
        var f = new Flags();
        f.Value("--limit", o.Limit).Value("--use-case", o.UseCase).Value("--min-fit", o.MinFit)
         .Value("--runtime", o.Runtime).Value("--force-runtime", o.ForceRuntime).List("--capability", o.Capabilities)
         .List("--license", o.Licenses).Switch("--output-llamacpp", o.OutputLlamaCpp).Switch("--codes", o.Codes);
        return Make(LlmFitCommandKind.Recommend, ["recommend"], g, f);
    }

    public static LlmFitInvocation Diff(DiffOptions? o = null, GlobalOptions? g = null)
    {
        o ??= new DiffOptions();
        var f = new Flags().Value("--sort", o.Sort).Value("--fit", o.Fit).Value("--limit", o.Limit);
        var pos = new List<string>();
        if (!string.IsNullOrWhiteSpace(o.ModelA)) pos.Add(o.ModelA);
        if (!string.IsNullOrWhiteSpace(o.ModelB)) pos.Add(o.ModelB);
        return Make(LlmFitCommandKind.Diff, ["diff"], g, f, pos);
    }

    public static LlmFitInvocation Plan(PlanOptions o, GlobalOptions? g = null)
    {
        var f = new Flags().Value("--context", o.Context).Value("--quant", o.Quant).Value("--kv-quant", o.KvQuant)
                           .Value("--target-tps", o.TargetTps);
        return Make(LlmFitCommandKind.Plan, ["plan"], g, f, [o.Model]);
    }

    public static LlmFitInvocation Concurrency(ConcurrencyOptions o, GlobalOptions? g = null)
    {
        var f = new Flags().Value("--quant", o.Quant).Value("--kv-quant", o.KvQuant).Value("--context", o.Context)
                           .Value("--users", o.Users);
        return Make(LlmFitCommandKind.Concurrency, ["concurrency"], g, f, [o.Model]);
    }

    public static LlmFitInvocation Storage(StorageOptions? o = null, GlobalOptions? g = null)
    {
        o ??= new StorageOptions();
        var f = new Flags().Value("--keep", o.Keep).Value("--selection", o.Selection).Value("--os-reserve", o.OsReserve)
                           .Value("--scratch", o.Scratch).Value("--headroom", o.Headroom).Switch("--perfect", o.Perfect)
                           .Value("--search", o.Search);
        return Make(LlmFitCommandKind.Storage, ["storage"], g, f);
    }

    /// <summary><c>hf-search</c> prints a text table even with --json. It needs the network.</summary>
    public static LlmFitInvocation HfSearch(string query, int? limit = null, GlobalOptions? g = null) =>
        Make(LlmFitCommandKind.HfSearch, ["hf-search"], g, new Flags().Value("--limit", limit), [query]) with
        {
            Timeout = TimeSpan.FromSeconds(90),
        };

    public static LlmFitInvocation Download(DownloadOptions o, GlobalOptions? g = null)
    {
        var f = new Flags().Value("--quant", o.Quant).Value("--budget", o.Budget).Switch("--list", o.List)
                           .Value("--output-dir", o.OutputDir);
        return Make(LlmFitCommandKind.Download, ["download"], g, f, [o.Model]);
    }

    public static LlmFitInvocation Run(RunOptions o, GlobalOptions? g = null)
    {
        var f = new Flags().Switch("--server", o.Server).Value("--port", o.Port).Value("--ngl", o.Ngl)
                           .Value("--ctx-size", o.CtxSize);
        return Make(LlmFitCommandKind.Run, ["run"], g, f, [o.Model]);
    }

    public static LlmFitInvocation Bench(BenchOptions? o = null, GlobalOptions? g = null)
    {
        o ??= new BenchOptions();
        var f = new Flags().Value("--provider", o.Provider).Value("--url", o.Url).Value("--runs", o.Runs)
                           .Switch("--all", o.All).Switch("--quality", o.Quality).Switch("--routing", o.Routing)
                           .Switch("--tool-calls", o.ToolCalls).List("--roles", o.Roles)
                           .Value("--quality-config", o.QualityConfig).List("--skip", o.Skip);
        var pos = string.IsNullOrWhiteSpace(o.Model) ? new List<string>() : [o.Model];
        return Make(LlmFitCommandKind.Bench, ["bench"], g, f, pos);
    }

    public static LlmFitInvocation Update(UpdateOptions? o = null, GlobalOptions? g = null)
    {
        o ??= new UpdateOptions();
        var f = new Flags().Value("--trending", o.Trending).Value("--downloads", o.Downloads).Value("--token", o.Token)
                           .Switch("--status", o.Status).Switch("--clear", o.Clear);
        return Make(LlmFitCommandKind.Update, ["update"], g, f);
    }

    private static LlmFitInvocation Make(LlmFitCommandKind kind, IReadOnlyList<string> command, GlobalOptions? g,
        Flags? flags = null, IReadOnlyList<string>? positionals = null) => new()
    {
        Kind = kind,
        Command = command,
        Flags = flags?.Items ?? [],
        Positionals = positionals ?? [],
        Globals = g ?? GlobalOptions.None,
    };

    /// <summary>Flag values are always passed as <c>--name=value</c>, so a value that starts with "-" is never
    /// read as another flag.</summary>
    private sealed class Flags
    {
        public List<string> Items { get; } = [];

        public Flags Switch(string name, bool on)
        {
            if (on) Items.Add(name);
            return this;
        }

        public Flags Value(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) Items.Add($"{name}={value.Trim()}");
            return this;
        }

        public Flags Value(string name, int? value)
        {
            if (value is int v) Items.Add($"{name}={v.ToString(CultureInfo.InvariantCulture)}");
            return this;
        }

        public Flags Value(string name, double? value)
        {
            if (value is double v) Items.Add($"{name}={GlobalOptions.Num(v)}");
            return this;
        }

        public Flags List(string name, IReadOnlyList<string> values)
        {
            var kept = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
            if (kept.Count > 0) Items.Add($"{name}={string.Join(',', kept)}");
            return this;
        }
    }
}
