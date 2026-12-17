namespace LlmFitWindows.Core.Engine;

/// <summary>
/// What the user's settings add to EVERY llmfit call: the llama.cpp folder (passed as <c>--llama-cpp-path</c> by
/// <see cref="LlamaCppLocation"/>) and the environment variables llmfit reads that Settings shows. The app gives
/// these to <see cref="EngineHost"/> once at startup as a provider, read again on every call, so a changed setting
/// reaches the next call. Per-call values win: an invocation's own <see cref="GlobalOptions.LlamaCppPath"/> or
/// <see cref="LlmFitInvocation.Environment"/> entry replaces the default for that call only.
/// </summary>
public sealed record EngineDefaults
{
    public static readonly EngineDefaults None = new();

    /// <summary>The llama.cpp folder from Settings, or null (then llmfit finds llama.cpp itself).</summary>
    public string? LlamaCppPath { get; init; }

    /// <summary>Environment variables for every llmfit process. A name left out is inherited from the app as it is;
    /// a blank value (an empty Settings box) is the same as left out; a null value removes the variable from the
    /// child's environment. A name not in <see cref="Variables"/> is never passed.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = LlmFitInvocation.NoEnvironment;

    /// <summary>The variables the app may set for llmfit: the "app" env rows of docs\feature-inventory.md. HF_TOKEN is
    /// set only by the Updates page, for one update, when the user types a token. Others (HUGGING_FACE_HUB_TOKEN and
    /// the tokens for result sharing, dashboard and cluster) are left out and never set by the app; llmfit still reads
    /// them from the app's own environment.</summary>
    public static readonly IReadOnlySet<string> Variables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "OLLAMA_HOST",
        "OLLAMA_CONTEXT_LENGTH",
        "LLAMA_CPP_PATH",
        "LLAMA_SERVER_HOST",
        "LLAMA_SERVER_PORT",
        "LLMFIT_MODELS_DIR",
        "LLMFIT_CUSTOM_MODELS",
        "LLMFIT_HARDWARE_PROFILES",
        "LLMFIT_BENCH_STORE",
        "LLMFIT_DDR_BANDWIDTH",
        "DOCKER_MODEL_RUNNER_HOST",
        "LMSTUDIO_HOST",
        "LMSTUDIO_API_KEY",
        "VLLM_HOST",
        "VLLM_PORT",
        "MLX_LM_HOST",
        "RAMALAMA_HOST",
        "FERRUM_HOST",
        "HF_TOKEN",
    };

    /// <summary>Set by <see cref="EngineHost"/> while Windows still gives no answer about the saved llama.cpp folder for the
    /// first time: ends when there is one or the time is up.</summary>
    internal Task? FirstLook { get; init; }

    /// <summary>Set by <see cref="EngineHost"/> for its calls: passes the proxy of Windows to those that go online.</summary>
    internal WindowsProxy? Proxy { get; init; }

    /// <summary>These defaults without the llama.cpp folder from Settings, as when none is saved.</summary>
    internal EngineDefaults WithoutLlamaCppFolder() => this with
    {
        LlamaCppPath = null,
        Environment = Environment.Where(e => !string.Equals(e.Key, "LLAMA_CPP_PATH", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase),
    };

    private const string OllamaHost = "OLLAMA_HOST";

    /// <summary>The address Ollama listens on when nothing else is set, written as a number.</summary>
    public const string OllamaDefaultAddress = "http://127.0.0.1:11434";

    /// <summary>These defaults with Ollama's own default address as a number instead of llmfit's "localhost". When Ollama
    /// does not run, Windows needs about 2 seconds to refuse each address and "localhost" stands for two, so llmfit's
    /// first look for installed models was about 2 seconds longer. An address from Settings or from the PC's own
    /// OLLAMA_HOST (<paramref name="inherited"/>) is never touched.</summary>
    public EngineDefaults WithQuickOllamaCheck(string? inherited)
    {
        if (!string.IsNullOrWhiteSpace(inherited) || Environment.Any(e => string.Equals(e.Key, OllamaHost, StringComparison.OrdinalIgnoreCase)))
            return this;
        return this with { Environment = new Dictionary<string, string?>(Environment, StringComparer.OrdinalIgnoreCase) { [OllamaHost] = OllamaDefaultAddress } };
    }

    /// <summary>The address with its "http://" or "https://" in lower case, the rest as typed. llmfit knows only lower case:
    /// with "HTTPS://host" it asks this PC instead, and sends the LM Studio key there.</summary>
    public static string WithLowerCaseScheme(string address)
    {
        foreach (var scheme in new[] { "http://", "https://" })
            if (address.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return scheme + address[scheme.Length..];
        return address;
    }

    private static string? ValueFor(string name, string? value) =>
        value is not null && name.EndsWith("_HOST", StringComparison.OrdinalIgnoreCase) ? WithLowerCaseScheme(value.Trim()) : value;

    /// <summary>True when the app may set <paramref name="name"/> for llmfit.</summary>
    public static bool IsAllowedVariable(string? name) => !string.IsNullOrWhiteSpace(name) && Variables.Contains(name.Trim());

    /// <summary>The invocation as it is run: the default llama.cpp folder when the call set none, and the default
    /// environment with the call's own entries on top. Names not in <see cref="Variables"/> are dropped.</summary>
    public LlmFitInvocation ApplyTo(LlmFitInvocation invocation)
    {
        var globals = invocation.Globals;
        if (string.IsNullOrWhiteSpace(globals.LlamaCppPath) && !string.IsNullOrWhiteSpace(LlamaCppPath))
            globals = globals with { LlamaCppPath = LlamaCppPath };

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in Environment)
            if (IsAllowedVariable(k) && (v is null || !string.IsNullOrWhiteSpace(v))) env[k.Trim()] = ValueFor(k.Trim(), v);
        foreach (var (k, v) in invocation.Environment)
            if (IsAllowedVariable(k) && (v is null || !string.IsNullOrWhiteSpace(v))) env[k.Trim()] = ValueFor(k.Trim(), v);

        Proxy?.AddTo(env, invocation);

        return invocation with
        {
            Globals = globals,
            Environment = env.Count == 0 ? LlmFitInvocation.NoEnvironment : env,
        };
    }

    /// <summary>What a call waits for before its defaults are read: the first answer about a slow llama.cpp folder, and for a
    /// call that goes online the proxy of Windows, which comes back in the invocation. Any other call is done at once.
    /// Never throws: a cancelled caller finds out at its next step.</summary>
    internal static async ValueTask<LlmFitInvocation> SettleAsync(Func<EngineDefaults>? provider, LlmFitInvocation invocation,
        CancellationToken ct)
    {
        var defaults = Read(provider);
        if (defaults.Proxy is { } proxy && WindowsProxy.GoesOnline(invocation))
            invocation = invocation with { ProxyAddress = await proxy.LookAsync(invocation, ct).ConfigureAwait(false) };
        if (defaults.FirstLook is { } look)
        {
            try { await look.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        return invocation;
    }

    /// <summary>Reads <paramref name="provider"/>; a missing provider, a null result or a provider that throws gives
    /// <see cref="None"/>, so a settings problem never stops a call.</summary>
    internal static EngineDefaults Read(Func<EngineDefaults>? provider)
    {
        if (provider is null) return None;
        try
        {
            return provider() ?? None;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return None;
        }
    }
}
