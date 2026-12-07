using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Updates;

public sealed record CatalogueUpdateOptions(ulong? Trending = null, ulong? Downloads = null, string? Token = null);

public sealed record CatalogueStatus(string Text, bool Failed)
{
    internal static CatalogueStatus FromResult(LlmFitResult<string> result) =>
        !string.IsNullOrWhiteSpace(result.Stderr) ? new(result.Stderr, true)
        : result.IsOk ? new(result.Value ?? "", false)
        : new(result.Message, true);
}

public sealed record CatalogueResult(LongCommandState State, string Detail, string Progress)
{
    public static CatalogueResult FromOutcome(LongCommandOutcome outcome, bool clearing)
    {
        var stdout = string.Join('\n', outcome.StdoutLines);
        var stderr = string.Join('\n', outcome.StderrLines);
        if (outcome.State != LongCommandState.Done || (clearing && !string.IsNullOrWhiteSpace(stderr)))
        {
            var state = outcome.State == LongCommandState.Done ? LongCommandState.Failed : outcome.State;
            return new(state, string.IsNullOrWhiteSpace(stderr) ? outcome.Message : stderr, stdout);
        }

        if (clearing) return new(LongCommandState.Done, stdout, "");

        // llmfit prints a blank line after the save phase, followed by its summary and next-step text.
        var lines = outcome.StdoutLines;
        for (var i = 0; i + 2 < lines.Count; i++)
        {
            if (!lines[i].StartsWith("Saving ", StringComparison.Ordinal) || lines[i + 1].Length != 0) continue;
            return new(LongCommandState.Done, string.Join('\n', lines.Skip(i + 2)), string.Join('\n', lines.Take(i + 1)));
        }

        return new(LongCommandState.Done, stdout, "");
    }
}

/// <summary>Runs cache reads through the shared client and serializes cache writes with other long commands.</summary>
public sealed class UpdatesWorkflow(EngineHost host, INetworkStatus network)
{
    public const string NoNetworkMessage = "Connect to a network to update the model catalogue.";

    public bool HasNetwork => network.IsAvailable;

    public async Task<CatalogueStatus> ReadStatusAsync(CancellationToken ct = default)
    {
        var result = await host.Client.Runner.RunAsync(LlmFitCommands.Update(new UpdateOptions { Status = true }),
            LlmFitParsers.Text, ct).ConfigureAwait(false);
        return CatalogueStatus.FromResult(result);
    }

    public bool TryUpdate(CatalogueUpdateOptions options, out LongCommand? command, out string? reason)
    {
        if (!HasNetwork)
        {
            command = null;
            reason = NoNetworkMessage;
            return false;
        }

        var invocation = LlmFitCommands.Update(new UpdateOptions { Token = options.Token });
        // The x64 engine accepts usize counts, wider than UpdateOptions' signed int fields.
        var flags = new List<string>();
        if (options.Trending is { } trending) flags.Add("--trending=" + trending.ToString(CultureInfo.InvariantCulture));
        if (options.Downloads is { } downloads) flags.Add("--downloads=" + downloads.ToString(CultureInfo.InvariantCulture));
        flags.AddRange(invocation.Flags);
        // The enrichment phase fetches model configuration files sequentially.
        return host.Long.TryStart(invocation with { Flags = flags, Timeout = TimeSpan.FromHours(1) }, out command, out reason);
    }

    public bool TryClear(out LongCommand? command, out string? reason) =>
        host.Long.TryStart(LlmFitCommands.Update(new UpdateOptions { Clear = true }) with { Timeout = LlmFitRunner.DefaultTimeout },
            out command, out reason);

    public static bool IsClear(LongCommand command) => command.Invocation.Flags is ["--clear"];
}
