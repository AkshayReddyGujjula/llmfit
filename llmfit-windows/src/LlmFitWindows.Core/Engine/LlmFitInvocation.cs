namespace LlmFitWindows.Core.Engine;

/// <summary>Every llmfit subcommand the app runs. Left-out commands (serve, cluster, claim) have no entry.</summary>
public enum LlmFitCommandKind
{
    System,
    HardwareList,
    HardwareShow,
    HardwarePath,
    Doctor,
    Fit,
    List,
    Search,
    Info,
    Recommend,
    Diff,
    Plan,
    Concurrency,
    Storage,
    HfSearch,
    Download,
    Run,
    Bench,
    Update,
}

/// <summary>
/// One llmfit command line, built by <see cref="LlmFitCommands"/>. The argument order is always:
/// <c>--no-dashboard</c>, global flags, the subcommand words, the subcommand's flags, <c>--json</c>, then
/// <c>--</c> and the positional values (model names, queries), so a value can never be read as a flag.
/// </summary>
public sealed record LlmFitInvocation
{
    public required LlmFitCommandKind Kind { get; init; }

    /// <summary>The subcommand words, such as <c>["hardware", "show"]</c>.</summary>
    public required IReadOnlyList<string> Command { get; init; }

    /// <summary>The subcommand's own flags and their values.</summary>
    public IReadOnlyList<string> Flags { get; init; } = [];

    /// <summary>Positional values, passed after <c>--</c>.</summary>
    public IReadOnlyList<string> Positionals { get; init; } = [];

    public GlobalOptions Globals { get; init; } = GlobalOptions.None;

    /// <summary>Environment variables for this call's llmfit process only, on top of the app's
    /// <see cref="EngineDefaults"/> (a blank value is ignored; a null value removes the variable). Only names in
    /// <see cref="EngineDefaults.Variables"/> are passed. Never shown in <see cref="ToString"/>, since a value can be
    /// a token.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = NoEnvironment;

    /// <summary>The proxy of Windows for this one call, found by <see cref="EngineDefaults.SettleAsync"/>. Null: none.</summary>
    internal string? ProxyAddress { get; init; }

    /// <summary>An empty environment set.</summary>
    public static readonly IReadOnlyDictionary<string, string?> NoEnvironment =
        new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Overrides the runner's default timeout for this call.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Leaves <c>--json</c> out, for the one call that needs llmfit's text output (Model detail's
    /// <c>info</c> text, which carries the numbers as llmfit prints them and the MoE block). The parser then reads
    /// plain text. Everything else about the call (slots, engine check, timeout, shutdown) is unchanged.</summary>
    internal bool OmitJson { get; init; }

    /// <summary>True for download, run, bench and update: they go through <see cref="LongCommandRunner"/>.</summary>
    public bool IsLong => Kind is LlmFitCommandKind.Download or LlmFitCommandKind.Run
        or LlmFitCommandKind.Bench or LlmFitCommandKind.Update;

    /// <summary>The full argument list passed to llmfit.exe.</summary>
    public IReadOnlyList<string> ToArgumentList()
    {
        var a = new List<string> { "--no-dashboard" };
        a.AddRange(Globals.ToArgs());
        a.AddRange(Command);
        a.AddRange(Flags);
        if (!OmitJson) a.Add("--json");
        if (Positionals.Count > 0)
        {
            a.Add("--");
            a.AddRange(Positionals);
        }
        return a;
    }

    /// <summary>Words that never reach llmfit from this app (left out: servers, clusters, Kubernetes, uploads, the TUI).</summary>
    public static readonly IReadOnlyList<string> RefusedWords = ["serve", "cluster", "claim", "--share", "--tui", "--cli"];

    /// <summary>Null when the argument list may be run, else why not. Only the part before <c>--</c> is checked,
    /// because what follows is a model name or a query.</summary>
    public static string? Check(IReadOnlyList<string> args)
    {
        if (!args.Contains("--no-dashboard", StringComparer.Ordinal)) return "The app refused to run llmfit without --no-dashboard.";
        foreach (var a in args)
        {
            if (a == "--") break;
            var t = a.Trim();
            if (RefusedWords.Any(w => string.Equals(t, w, StringComparison.OrdinalIgnoreCase))
                || t.StartsWith("--share", StringComparison.OrdinalIgnoreCase))
                return $"The app does not run llmfit with \"{t}\".";
        }
        return null;
    }

    public override string ToString() => string.Join(' ', ToArgumentList().Select(Quote));

    private static string Quote(string s) => s.Length == 0 || s.Any(char.IsWhiteSpace) ? $"\"{s}\"" : s;
}
