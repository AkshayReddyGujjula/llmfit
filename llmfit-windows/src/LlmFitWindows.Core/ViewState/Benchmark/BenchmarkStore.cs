using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Benchmark;

internal enum RemoteRunKind
{
    None,
    /// <summary>The address was typed on the Benchmark page.</summary>
    TypedAddress,
    /// <summary>Auto, every model, or an address from Settings or the environment.</summary>
    FromEnvironment,
}

/// <summary>
/// Keeps a benchmark of a server on another PC out of the local benchmark store that Models reads for this PC's
/// speed estimates. The run gets its own folder under the user's chosen store (or llmfit's default), in a
/// <c>remote-benchmarks</c> subfolder Models never reads.
/// </summary>
internal static class BenchmarkStore
{
    public const string Variable = "LLMFIT_BENCH_STORE";
    public const string RemoteFolder = "remote-benchmarks";

    public const string TypedRemoteNote =
        "This server is on another PC, so its speed does not change the speeds on Models.";

    public const string EnvRemoteNote =
        "An address of another PC is set, so these results do not change the speeds on Models.";

    private static readonly string[] ProviderHostVariables =
    [
        "OLLAMA_HOST",
        "LMSTUDIO_HOST",
        "LLAMA_SERVER_HOST",
        "MLX_LM_HOST",
        "FERRUM_HOST",
    ];

    /// <summary>The invocation with its own <c>LLMFIT_BENCH_STORE</c> when the run may reach another PC, and the
    /// note to show instead of llmfit's local-save note.</summary>
    public static (LlmFitInvocation Invocation, string? RemoteNote) Prepare(
        LlmFitInvocation invocation, BenchmarkRequest request, EngineDefaults defaults)
    {
        RemoteRunKind kind;
        try { kind = RemoteKindOf(request, defaults); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // If the addresses cannot be checked, keep the results away from Models.
            var typedUrl = !(request.All && request.Mode != BenchMode.ToolCalls)
                && !string.IsNullOrWhiteSpace(request.Provider)
                && !request.Provider.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(request.Url);
            kind = typedUrl ? RemoteRunKind.TypedAddress : RemoteRunKind.FromEnvironment;
        }
        if (kind == RemoteRunKind.None) return (invocation, null);
        var note = kind == RemoteRunKind.TypedAddress ? TypedRemoteNote : EnvRemoteNote;

        var modelsStore = ResolveEnv(defaults, Variable) ?? DefaultStore();
        var typedResults = invocation.Environment.TryGetValue(Variable, out var chosen) && !string.IsNullOrWhiteSpace(chosen)
            ? chosen.Trim()
            : null;
        string store;
        if (typedResults is not null)
        {
            // A Results folder the user typed stays as typed unless it is the store Models reads.
            if (!SameFolder(typedResults, modelsStore)) return (invocation, note);
            store = Path.Combine(typedResults, RemoteFolder);
        }
        else
        {
            store = Path.Combine(modelsStore, RemoteFolder);
        }

        var env = new Dictionary<string, string?>(invocation.Environment, StringComparer.OrdinalIgnoreCase)
        {
            [Variable] = store,
        };
        return (invocation with { Environment = env }, note);
    }

    private static RemoteRunKind RemoteKindOf(BenchmarkRequest r, EngineDefaults defaults)
    {
        var all = r.All && r.Mode != BenchMode.ToolCalls;
        if (all) return AnyProviderRemote(defaults) ? RemoteRunKind.FromEnvironment : RemoteRunKind.None;

        var provider = string.IsNullOrWhiteSpace(r.Provider) ? null : r.Provider.Trim();
        var explicitProvider = provider is not null && !provider.Equals("auto", StringComparison.OrdinalIgnoreCase);
        if (!explicitProvider) return AnyProviderRemote(defaults) ? RemoteRunKind.FromEnvironment : RemoteRunKind.None;

        if (!string.IsNullOrWhiteSpace(r.Url))
        {
            var url = BenchmarkAddress.Clean(r.Url);
            return url is not null && !IsLocal(url) ? RemoteRunKind.TypedAddress : RemoteRunKind.None;
        }
        return ProviderDefaultRemote(provider!, defaults) ? RemoteRunKind.FromEnvironment : RemoteRunKind.None;
    }

    private static bool ProviderDefaultRemote(string provider, EngineDefaults defaults)
    {
        switch (provider.ToLowerInvariant())
        {
            case "ollama":
                return EnvRemote(defaults, "OLLAMA_HOST");
            case "lmstudio":
            case "lm-studio":
                return EnvRemote(defaults, "LMSTUDIO_HOST");
            case "llamacpp":
            case "llama.cpp":
            case "llama-server":
                return EnvRemote(defaults, "LLAMA_SERVER_HOST");
            case "mlx":
                return EnvRemote(defaults, "MLX_LM_HOST");
            case "ferrum":
                return EnvRemote(defaults, "FERRUM_HOST");
            // bench always uses localhost with VLLM_PORT for vLLM.
            case "vllm":
                return false;
            default:
                return AnyProviderRemote(defaults);
        }
    }

    private static bool EnvRemote(EngineDefaults defaults, string variable)
    {
        var value = ResolveEnv(defaults, variable);
        return !string.IsNullOrWhiteSpace(value) && !IsLocal(value);
    }

    private static bool AnyProviderRemote(EngineDefaults defaults)
    {
        foreach (var name in ProviderHostVariables)
        {
            var value = ResolveEnv(defaults, name);
            if (!string.IsNullOrWhiteSpace(value) && !IsLocal(value)) return true;
        }
        return false;
    }

    /// <summary>The value the child gets for one variable, following <see cref="EngineDefaults.ApplyTo"/>:
    /// a set setting wins, a null setting removes it, a blank setting leaves the PC's own value.</summary>
    private static string? ResolveEnv(EngineDefaults defaults, string name)
    {
        foreach (var (key, value) in defaults.Environment)
        {
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (value is null) return null;
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
            break;
        }
        var inherited = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(inherited) ? null : inherited.Trim();
    }

    private static string DefaultStore() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "llmfit", "benchmarks");

    private static bool SameFolder(string a, string b)
    {
        try
        {
            var fa = Path.GetFullPath(a.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fb = Path.GetFullPath(b.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(fa, fb, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return string.Equals(a.Trim().TrimEnd('/', '\\'), b.Trim().TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>True when the address is this PC: loopback, a wildcard bind address, this PC's own name, or one
    /// of its own addresses. No network lookup is done.</summary>
    private static bool IsLocal(string raw)
    {
        var text = raw.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return true;
        var candidate = text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            return true;
        var host = uri.Host.Trim('[', ']').TrimEnd('.');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(host, out var ip)) return IsLocalIp(ip);
        var name = host.Split('.')[0]; // "this-pc.local" and "this-pc.company.com" are this PC too
        if (name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        try { return name.Equals(Dns.GetHostName().Split('.')[0], StringComparison.OrdinalIgnoreCase); }
        catch (SocketException) { return false; }
    }

    private static bool IsLocalIp(IPAddress ip)
    {
        var mapped = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        if (mapped.Equals(IPAddress.Any) || mapped.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(mapped))
            return true;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    if (unicast.Address.Equals(mapped)) return true;
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException
                                       or UnauthorizedAccessException)
        {
        }
        return false;
    }
}
