using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Updates;

/// <summary>What the Updates page asks for. <see cref="Token"/> is a typed Hugging Face token; it is never shown by
/// <see cref="ToString"/>.</summary>
public sealed record CatalogueUpdateOptions(ulong? Trending = null, ulong? Downloads = null, string? Token = null)
{
    public override string ToString() =>
        $"CatalogueUpdateOptions {{ Trending = {Trending}, Downloads = {Downloads}, Token = {(string.IsNullOrWhiteSpace(Token) ? "none" : "set")} }}";
}

public sealed record CatalogueStatus(string Text, bool Failed)
{
    /// <summary>What llmfit's own cache text means, shown above it: no cache file yet, or a cache file llmfit
    /// could not read (it then reports the file with "Models: 0" and uses its built-in list).</summary>
    public string? Meaning => !Failed && Text.StartsWith("No cache found", StringComparison.Ordinal) ? NoUpdateMeaning
        : !Failed && HasUnreadableCache(Text) ? UnreadableMeaning : null;
    public const string NoUpdateMeaning =
        "llmfit found no downloaded update for your Windows account. It uses its built-in model list. Choose Update to fetch the latest models.";
    public const string UnreadableMeaning =
        "The saved model list could not be read, so llmfit uses its built-in list until you choose Update to fetch it again.";

    private static bool HasUnreadableCache(string text)
    {
        var hasCacheFile = false;
        var zeroModels = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("Cache file", StringComparison.Ordinal)) hasCacheFile = true;
            else if (line.StartsWith("Models", StringComparison.Ordinal))
            {
                var colon = line.IndexOf(':');
                zeroModels = colon >= 0 && line[(colon + 1)..].Trim() == "0";
            }
        }
        return hasCacheFile && zeroModels;
    }

    internal static CatalogueStatus FromResult(LlmFitResult<string> result)
    {
        // llmfit prints warnings on stderr on every start (for example for a bad OLLAMA_CONTEXT_LENGTH), beside
        // its answer on stdout. The answer counts as success and carries the warning as a note; stderr alone,
        // with no answer, is the failure text.
        if (result.IsOk && !string.IsNullOrWhiteSpace(result.Value))
        {
            var text = string.IsNullOrWhiteSpace(result.Stderr)
                ? result.Value
                : result.Value.TrimEnd() + "\n\n" + result.Stderr.Trim();
            return new(text, false);
        }
        return !string.IsNullOrWhiteSpace(result.Stderr) && string.IsNullOrWhiteSpace(result.Value)
            ? new(result.Stderr, true)
            : result.IsOk ? new(result.Value ?? "", false)
            : new(result.Message, true);
    }
}

public sealed record CatalogueResult(LongCommandState State, string Detail, string Progress)
{
    public static CatalogueResult FromOutcome(LongCommandOutcome outcome, bool clearing)
    {
        var stdout = string.Join('\n', outcome.StdoutLines);
        var stderr = string.Join('\n', outcome.StderrLines);
        if (outcome.State != LongCommandState.Done)
            return new(outcome.State, string.IsNullOrWhiteSpace(stderr) ? outcome.Message : stderr, stdout);

        if (clearing)
        {
            // llmfit --clear prints "Error: ..." on stderr and nothing on stdout when it fails. A warning on
            // stderr beside its stdout answer is a note, not a failure; no answer at all still counts as one.
            var failed = string.IsNullOrWhiteSpace(stdout)
                || outcome.StderrLines.Any(l => l.TrimStart().StartsWith("Error:", StringComparison.Ordinal));
            if (failed)
                return new(LongCommandState.Failed, string.IsNullOrWhiteSpace(stderr) ? outcome.Message : stderr, stdout);
            var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stdout + "\n\n" + stderr.Trim();
            return new(LongCommandState.Done, detail, "");
        }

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

    /// <summary>The token variable llmfit reads first (its order: <c>--token</c>, <c>HF_TOKEN</c>, <c>HUGGING_FACE_HUB_TOKEN</c>).</summary>
    public const string TokenVariable = "HF_TOKEN";

    /// <summary>Starts <c>update</c> through the shared long-command runner, waiting (without blocking) for the
    /// engine's version check. Refused with a plain reason when there is no network or another long task runs.
    /// A typed token goes to that llmfit process only, as <c>HF_TOKEN</c>, never on its command line (other programs
    /// can read command lines). A blank token adds nothing, so llmfit reads its own variables in its own order.</summary>
    public Task<LongStart> TryUpdateAsync(CatalogueUpdateOptions options, CancellationToken ct = default)
    {
        if (!HasNetwork) return Task.FromResult(new LongStart(false, null, NoNetworkMessage));

        var invocation = LlmFitCommands.Update(new UpdateOptions());
        if (!string.IsNullOrWhiteSpace(options.Token))
        {
            invocation = invocation with
            {
                Environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    [TokenVariable] = options.Token.Trim(),
                },
            };
        }
        // The x64 engine accepts usize counts, wider than UpdateOptions' signed int fields.
        var flags = new List<string>();
        if (options.Trending is { } trending) flags.Add("--trending=" + trending.ToString(CultureInfo.InvariantCulture));
        if (options.Downloads is { } downloads) flags.Add("--downloads=" + downloads.ToString(CultureInfo.InvariantCulture));
        flags.AddRange(invocation.Flags);
        // The enrichment phase fetches model configuration files sequentially.
        return host.Long.TryStartAsync(invocation with { Flags = flags, Timeout = TimeSpan.FromHours(1) }, ct: ct);
    }

    /// <summary>Starts <c>update --clear</c> through the shared long-command runner.</summary>
    public Task<LongStart> TryClearAsync(CancellationToken ct = default) =>
        host.Long.TryStartAsync(LlmFitCommands.Update(new UpdateOptions { Clear = true }) with { Timeout = TimeSpan.FromMinutes(2) },
            ct: ct);

    public static bool IsClear(LongCommand command) => command.Invocation.Flags is ["--clear"];
}
