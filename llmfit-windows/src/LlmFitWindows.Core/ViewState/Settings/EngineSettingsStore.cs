using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>
/// Translates saved settings into <see cref="EngineDefaults"/> for <see cref="EngineHost"/>
/// (<c>--llama-cpp-path</c> via <see cref="LlamaCppLocation"/> and child-process environment variables).
/// </summary>
public static class EngineSettingsApplier
{
    public static EngineDefaults ToEngineDefaults(AppSettings settings) => settings.ToEngineDefaults();

    public static EngineDefaults ToEngineDefaults(EngineOptions options) =>
        options.ApplyTo(AppSettings.Default).ToEngineDefaults();

    public static GlobalOptions ApplyTo(GlobalOptions? existing, EngineOptions options) =>
        LlamaCppSetting.ApplyTo(existing, options.LlamaCppPath);

    public static IReadOnlyDictionary<string, string> ToEnvironmentVariables(EngineOptions options)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        LlamaCppSetting.ApplyToEnvironment(map, options.LlamaCppPath);
        Add(map, EngineOptionMetadata.EnvLlamaServerHost, options.LlamaServerHost);
        Add(map, EngineOptionMetadata.EnvLlamaServerPort, options.LlamaServerPort);
        Add(map, EngineOptionMetadata.EnvCustomModels, options.CustomModelsPath);
        Add(map, EngineOptionMetadata.EnvOllamaHost, options.OllamaHost);
        Add(map, EngineOptionMetadata.EnvLmStudioHost, options.LmStudioHost);
        Add(map, EngineOptionMetadata.EnvLmStudioApiKey, options.LmStudioApiKey);
        Add(map, EngineOptionMetadata.EnvDockerModelRunnerHost, options.DockerModelRunnerHost);
        Add(map, EngineOptionMetadata.EnvVllmHost, options.VllmHost);
        Add(map, EngineOptionMetadata.EnvVllmPort, options.VllmPort);
        Add(map, EngineOptionMetadata.EnvMlxLmHost, options.MlxLmHost);
        Add(map, EngineOptionMetadata.EnvRamaLamaHost, options.RamaLamaHost);
        Add(map, EngineOptionMetadata.EnvFerrumHost, options.FerrumHost);
        return map;
    }

    private static void Add(IDictionary<string, string> map, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) map[key] = value.Trim();
    }
}

/// <summary>
/// Connects <see cref="ISettingsStore"/> to <see cref="EngineHost"/> via <see cref="EngineHost.UseDefaults"/>
/// and reads inherited llmfit environment variables (read-only) for the Settings UI.
/// </summary>
public static class EngineSettingsRuntime
{
    /// <summary>Wires <paramref name="host"/> (defaulting to <see cref="EngineHost.Shared"/>) to read
    /// <paramref name="store"/> on every llmfit call.</summary>
    public static void AttachToHost(ISettingsStore store, EngineHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        (host ?? EngineHost.Shared).UseDefaults(() => store.Current.ToEngineDefaults());
    }

    /// <summary>Reads any managed llmfit environment variables already inherited by this process (read-only).</summary>
    public static IReadOnlyDictionary<string, string> ReadInheritedEnvironment()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in EngineOptionMetadata.ManagedEnvironmentVariables)
        {
            var val = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrWhiteSpace(val)) result[key] = val;
        }
        return result;
    }
}
