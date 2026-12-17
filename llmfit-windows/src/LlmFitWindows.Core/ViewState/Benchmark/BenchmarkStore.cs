using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Benchmark;

/// <summary>
/// Keeps a benchmark of a server on another PC out of the local benchmark store that Models reads for this PC's
/// speed estimates. The run gets its own folder under the user's chosen store (or llmfit's default), in a
/// <c>remote-benchmarks</c> subfolder Models never reads.
/// </summary>
internal static class BenchmarkStore
{
    public const string Variable = "LLMFIT_BENCH_STORE";
    private const string RemoteFolder = "remote-benchmarks";

    private static readonly string[] ProviderHostVariables =
    [
        "OLLAMA_HOST",
        "LMSTUDIO_HOST",
        "LLAMA_SERVER_HOST",
        "MLX_LM_HOST",
        "FERRUM_HOST",
        "VLLM_HOST",
        "RAMALAMA_HOST",
        "DOCKER_MODEL_RUNNER_HOST",
    ];

    /// <summary>The invocation with its own <c>LLMFIT_BENCH_STORE</c> when the run may reach another PC.</summary>
    public static LlmFitInvocation IsolateIfRemote(LlmFitInvocation invocation, BenchmarkRequest request, EngineDefaults defaults)
    {
        if (!IsRemote(request, defaults)) return invocation;
        var root = UserStore(invocation, defaults) ?? DefaultStore();
        var isolated = Path.Combine(root, RemoteFolder, Guid.NewGuid().ToString("N"));
        var env = new Dictionary<string, string?>(invocation.Environment, StringComparer.OrdinalIgnoreCase)
        {
            [Variable] = isolated,
        };
        return invocation with { Environment = env };
    }

    private static bool IsRemote(BenchmarkRequest r, EngineDefaults defaults)
    {
        var all = r.All && r.Mode != BenchMode.ToolCalls;
        if (all) return AnyProviderRemote(defaults);

        var provider = string.IsNullOrWhiteSpace(r.Provider) ? null : r.Provider.Trim();
        var explicitProvider = provider is not null && !provider.Equals("auto", StringComparison.OrdinalIgnoreCase);
        if (!explicitProvider) return AnyProviderRemote(defaults);

        if (!string.IsNullOrWhiteSpace(r.Url))
        {
            var url = BenchmarkAddress.Clean(r.Url);
            return url is not null && !IsLocal(url);
        }
        return ProviderDefaultRemote(provider!, defaults);
    }

    private static bool ProviderDefaultRemote(string provider, EngineDefaults defaults)
    {
        string? variable = provider.ToLowerInvariant() switch
        {
            "ollama" => "OLLAMA_HOST",
            "lmstudio" or "lm-studio" => "LMSTUDIO_HOST",
            "llamacpp" or "llama.cpp" or "llama-server" => "LLAMA_SERVER_HOST",
            "mlx" => "MLX_LM_HOST",
            "ferrum" => "FERRUM_HOST",
            "vllm" => "VLLM_HOST",
            _ => null,
        };
        if (variable is null) return AnyProviderRemote(defaults);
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

    private static string? UserStore(LlmFitInvocation invocation, EngineDefaults defaults)
    {
        if (invocation.Environment.TryGetValue(Variable, out var chosen) && !string.IsNullOrWhiteSpace(chosen))
            return chosen.Trim();
        return ResolveEnv(defaults, Variable);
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
        if (host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        try { return host.Equals(Dns.GetHostName(), StringComparison.OrdinalIgnoreCase); }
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
