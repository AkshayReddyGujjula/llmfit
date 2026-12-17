using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Benchmark;

/// <summary>The app's own model server (started on Get models with <c>run --server</c>), as the Benchmark page needs it.</summary>
public sealed partial record BenchServer
{
    /// <summary>llmfit's name for a llama-server in <c>bench --provider</c> (llmfit-tui/src/main.rs, resolve_bench_target).</summary>
    public const string Provider = "llamacpp";

    /// <summary>True once llama-server said where it listens.</summary>
    public bool Ready { get; init; }

    public string? Port { get; init; }

    /// <summary>The address for <c>bench --url</c>, without a slash at the end (llmfit adds <c>/v1/models</c> to it).</summary>
    public string? Url { get; init; }

    /// <summary>Reads the server from the runner, or null when none runs.</summary>
    public static BenchServer? From(LongCommandRunner runner) => runner.ServerStage switch
    {
        ServerStage.None => null,
        ServerStage.Ready when runner.Server?.RunInfo is { } info => From(info),
        _ => new BenchServer(),
    };

    /// <summary>The address in llama-server's own "listening on" line, else this PC with the port from llmfit's start line.</summary>
    public static BenchServer From(RunInfo info)
    {
        var m = AddressPattern().Match(info.ListeningLine ?? "");
        // A server that listens on every network address is reached on this PC at 127.0.0.1.
        var host = m.Success && m.Groups["host"].Value is not ("0.0.0.0" or "[::]") ? m.Groups["host"].Value : "127.0.0.1";
        var port = m.Success ? m.Groups["port"].Value : info.Port;
        return new BenchServer { Ready = true, Port = port, Url = port is null ? null : $"http://{host}:{port}" };
    }

    /// <summary>True when <paramref name="r"/> names this server: llamacpp and the same address.</summary>
    public bool IsUsedBy(BenchmarkRequest r) =>
        Url is not null && !(r.All && r.Mode != BenchMode.ToolCalls)
        && string.Equals(r.Provider?.Trim(), Provider, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Plain(r.Url), Plain(Url), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when llmfit may pick an llama-server by itself for <paramref name="r"/>.</summary>
    public static bool MayBeUsedBy(BenchmarkRequest r) =>
        (r.All && r.Mode != BenchMode.ToolCalls) || string.IsNullOrWhiteSpace(r.Provider)
        || r.Provider.Trim().ToLowerInvariant() is "auto" or Provider;

    /// <summary>The same request, aimed at this server. No model name: llmfit asks the server which model it runs.</summary>
    public BenchmarkRequest Fill(BenchmarkRequest r) => r with { All = false, Provider = Provider, Url = Url, Model = null };

    private static string Plain(string? url)
    {
        string s;
        try { s = BenchmarkAddress.Clean(url) ?? ""; }
        catch (FormatException) { s = (url ?? "").Trim(); }
        return s.Replace("//localhost", "//127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"http://(?<host>\[[^\]\s]+\]|[^\s:/]+):(?<port>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AddressPattern();
}
