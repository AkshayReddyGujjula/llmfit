using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.ThisPc;

/// <summary>Loads This PC data from <c>llmfit system</c>, <c>hardware</c> and <c>doctor</c>.</summary>
public static class ThisPcLoader
{
    public const string HardwareProfilesEnvVar = "LLMFIT_HARDWARE_PROFILES";

    public static async Task<ThisPcViewState> LoadSystemAsync(
        LlmFitClient client,
        GlobalOptions? globals = null,
        CancellationToken ct = default,
        Action<SystemSpecs>? read = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        var sysResult = await client.SystemAsync(globals, ct).ConfigureAwait(false);
        // The page shares the reading with Models (SystemReading).
        if (sysResult.IsOk && sysResult.Value?.System is { } specs) read?.Invoke(specs);
        return ThisPcViewStateBuilder.FromSystemResult(sysResult);
    }

    public static async Task<HardwareProfilesView> LoadProfilesAsync(
        LlmFitClient client,
        GlobalOptions? globals = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var listTask = client.HardwareListAsync(globals, ct);
        var pathTask = client.HardwarePathAsync(globals, ct);
        await Task.WhenAll(listTask, pathTask).ConfigureAwait(false);
        var env = Environment.GetEnvironmentVariable(HardwareProfilesEnvVar);
        return ThisPcViewStateBuilder.BuildProfiles(listTask.Result, pathTask.Result, env);
    }

    public static async Task<(ThisPcSectionState State, HardwareProfileDetailView? Detail, string? Error)> LoadProfileDetailAsync(
        LlmFitClient client,
        string nameOrPath,
        GlobalOptions? globals = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var trimmed = nameOrPath?.Trim() ?? "";
        if (string.IsNullOrEmpty(trimmed))
        {
            return (ThisPcSectionState.Error, null, "Choose a hardware profile to inspect.");
        }

        var result = await client.HardwareShowAsync(trimmed, globals, ct).ConfigureAwait(false);
        if (result.IsOk && result.Value is not null)
        {
            return (ThisPcSectionState.Ready, ThisPcViewStateBuilder.BuildProfileDetailFromDocument(result.Value), null);
        }

        if (result.Status == LlmFitStatus.Cancelled)
        {
            return (ThisPcSectionState.Cancelled, null, "Stopped before llmfit finished reading this profile.");
        }

        return (ThisPcSectionState.Error, null, result.Message);
    }

    /// <summary>Runs <c>llmfit hardware validate &lt;path&gt; --json --no-dashboard</c>. llmfit emits the JSON
    /// validation report on stdout even when validation fails (exit 1), so the parser captures it either way.</summary>
    public static async Task<HardwareValidationView> ValidateProfileAsync(
        LlmFitClient client,
        string path,
        GlobalOptions? globals = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var trimmed = path?.Trim().Trim('"') ?? "";
        if (string.IsNullOrEmpty(trimmed))
        {
            return new HardwareValidationView
            {
                Ok = false,
                Summary = "Enter a path to a hardware profile JSON file.",
                Results = [],
            };
        }

        HardwareValidateDocument? captured = null;
        var invocation = new LlmFitInvocation
        {
            Kind = LlmFitCommandKind.HardwareShow,
            Command = ["hardware", "validate"],
            Positionals = [trimmed],
            Globals = globals ?? GlobalOptions.None,
        };

        var result = await client.Runner.RunAsync(invocation, async (stream, token) =>
        {
            var doc = await JsonSerializer.DeserializeAsync<HardwareValidateDocument>(stream, LlmFitParsers.Options, token)
                      ?? throw new LlmFitFormatException("the validation document is null");
            captured = doc;
            return doc;
        }, ct).ConfigureAwait(false);

        return ThisPcViewStateBuilder.BuildValidation(captured, result);
    }

    public static async Task<DoctorView> LoadDoctorAsync(
        LlmFitClient client,
        GlobalOptions? globals = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        // doctor rejects --profile, so pass GlobalOptions without Profile.
        var safeGlobals = globals is null ? null : globals with { Profile = null };
        var result = await client.DoctorAsync(safeGlobals, ct).ConfigureAwait(false);
        return ThisPcViewStateBuilder.BuildDoctor(result);
    }
}
