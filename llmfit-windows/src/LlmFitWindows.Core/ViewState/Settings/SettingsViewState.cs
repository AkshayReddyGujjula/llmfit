using System.Text.Json;
using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>Immutable view state for the Settings page.</summary>
public sealed record SettingsViewState
{
    public const string UnreadableLmStudioKeyMessage = "The saved key can't be read on this PC. Type it again.";

    public required ThemeChoice Theme { get; init; }
    public bool ColourBlindFriendly { get; init; }
    public required EngineOptions Options { get; init; }
    public required DataFolderKind StorageKind { get; init; }
    public required string StoragePath { get; init; }

    /// <summary>Short heading and note shown when the settings folder is not beside the exe: the per-user fallback or
    /// the Store package's own folder.</summary>
    public string? StorageFallbackTitle { get; init; }
    public string? StorageFallbackNote { get; init; }

    public const string PerUserFallbackTitle = "Using per-user settings folder";
    public const string PackageFallbackTitle = "Settings for the installed app";

    /// <summary>Warning shown when settings.json could not be read or written.</summary>
    public string? StorageProblem { get; init; }

    /// <summary>Short note shown under the LM Studio API key box when the DPAPI-protected key cannot be decrypted
    /// on this PC or Windows user account.</summary>
    public string? LmStudioApiKeyNote { get; init; }

    /// <summary>Shown under the llama.cpp folder box when the saved folder is not there now. The live page asks
    /// <see cref="Engine.EngineHost.LlamaCppFolderProblemAsync"/> afterwards, so this comes from UI walk files only.</summary>
    public string? LlamaCppFolderNote { get; init; }

    /// <summary>Confirmation or status message shown at the top of the page.</summary>
    public string? NoticeMessage { get; init; }

    /// <summary>Per-field inline validation errors (keyed by <see cref="EngineOptions"/> property name).</summary>
    public IReadOnlyDictionary<string, string> FieldErrors { get; init; } = new Dictionary<string, string>();

    /// <summary>Inherited process environment variables for llmfit options that are unset in the app.</summary>
    public IReadOnlyDictionary<string, string> InheritedEnvironment { get; init; } = new Dictionary<string, string>();

    public string? ErrorFor(string fieldName) =>
        FieldErrors.TryGetValue(fieldName, out var err) ? err : null;

    public string? InheritedFor(string envName) =>
        InheritedEnvironment.TryGetValue(envName, out var val) ? val : null;

    /// <summary>Formats the inherited Windows environment note for <paramref name="envName"/>, or null when not
    /// inherited or overridden by <paramref name="configuredValue"/>. Never prints a secret token value.</summary>
    public string? InheritedNoteFor(string envName, string? configuredValue, bool isSecret = false)
    {
        if (!string.IsNullOrWhiteSpace(configuredValue)) return null;
        var inherited = InheritedFor(envName);
        if (string.IsNullOrWhiteSpace(inherited)) return null;
        return isSecret
            ? $"Inherited from {envName} (set in Windows environment)"
            : $"Inherited from {envName}: {inherited}";
    }
}

/// <summary>Builds <see cref="SettingsViewState"/> from live stores or UI walk JSON files.</summary>
public static class SettingsViewStateBuilder
{
    public static SettingsViewState FromStores(
        DataFolder dataFolder,
        ISettingsStore appSettings,
        IReadOnlyDictionary<string, string>? inheritedEnv = null,
        IReadOnlyDictionary<string, string>? fieldErrors = null,
        string? notice = null)
    {
        var (fallbackTitle, fallbackNote) = dataFolder.Kind switch
        {
            DataFolderKind.PerUser => (SettingsViewState.PerUserFallbackTitle,
                $"Settings cannot stay beside the app here. They are saved in {dataFolder.Path}."),
            DataFolderKind.Package => (SettingsViewState.PackageFallbackTitle,
                $"Settings are saved in {dataFolder.Path}. Windows removes this folder together with the app."),
            _ => ((string?)null, (string?)null),
        };

        return new SettingsViewState
        {
            Theme = appSettings.Current.Theme,
            ColourBlindFriendly = appSettings.Current.ColourBlindFriendly,
            Options = EngineOptions.FromAppSettings(appSettings.Current),
            StorageKind = dataFolder.Kind,
            StoragePath = dataFolder.Path,
            StorageFallbackTitle = fallbackTitle,
            StorageFallbackNote = fallbackNote,
            StorageProblem = string.IsNullOrWhiteSpace(appSettings.Problem) ? null : appSettings.Problem,
            LmStudioApiKeyNote = appSettings.Current.LmStudioApiKeyUnreadable
                ? SettingsViewState.UnreadableLmStudioKeyMessage
                : null,
            NoticeMessage = notice,
            FieldErrors = fieldErrors ?? new Dictionary<string, string>(),
            InheritedEnvironment = inheritedEnv ?? new Dictionary<string, string>(),
        };
    }

    /// <summary>Builds a deterministic state for UI walk JSON files. Null data
    /// produces a clean default state.</summary>
    public static SettingsViewState FromStateData(JsonElement? data)
    {
        if (data is null || data.Value.ValueKind != JsonValueKind.Object)
        {
            return new SettingsViewState
            {
                Theme = ThemeChoice.System,
                Options = EngineOptions.Default,
                StorageKind = DataFolderKind.Portable,
                StoragePath = "portable",
            };
        }

        var root = data.Value;
        var theme = ThemeChoice.System;
        if (GetString(root, "theme") is { } t && Enum.TryParse<ThemeChoice>(t, ignoreCase: true, out var parsedTheme))
        {
            theme = parsedTheme;
        }

        var kind = DataFolderKind.Portable;
        if (GetString(root, "storageKind") is { } k && Enum.TryParse<DataFolderKind>(k, ignoreCase: true, out var parsedKind))
        {
            kind = parsedKind;
        }

        var storagePath = GetString(root, "storagePath") ?? "portable";
        var fallbackTitle = GetString(root, "storageFallbackTitle")
            ?? (kind switch
            {
                DataFolderKind.PerUser => SettingsViewState.PerUserFallbackTitle,
                DataFolderKind.Package => SettingsViewState.PackageFallbackTitle,
                _ => null,
            });
        var fallbackNote = GetString(root, "storageFallbackNote")
            ?? (kind switch
            {
                DataFolderKind.PerUser => $"Settings cannot stay beside the app here. They are saved in {storagePath}.",
                DataFolderKind.Package => $"Settings are saved in {storagePath}. Windows removes this folder together with the app.",
                _ => null,
            });

        EngineOptions options = EngineOptions.Default;
        if (root.TryGetProperty("options", out var optEl) && optEl.ValueKind == JsonValueKind.Object)
        {
            options = new EngineOptions
            {
                LlamaCppPath = GetString(optEl, "llamaCppPath"),
                LlamaServerHost = GetString(optEl, "llamaServerHost"),
                LlamaServerPort = GetString(optEl, "llamaServerPort"),
                CustomModelsPath = GetString(optEl, "customModelsPath"),
                OllamaHost = GetString(optEl, "ollamaHost"),
                LmStudioHost = GetString(optEl, "lmStudioHost"),
                LmStudioApiKey = GetString(optEl, "lmStudioApiKey"),
                DockerModelRunnerHost = GetString(optEl, "dockerModelRunnerHost"),
                VllmHost = GetString(optEl, "vllmHost"),
                VllmPort = GetString(optEl, "vllmPort"),
                MlxLmHost = GetString(optEl, "mlxLmHost"),
                RamaLamaHost = GetString(optEl, "ramaLamaHost"),
                FerrumHost = GetString(optEl, "ferrumHost"),
            };
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("fieldErrors", out var errEl) && errEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in errEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { Length: > 0 } msg)
                {
                    errors[prop.Name] = msg;
                }
            }
        }

        var inherited = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("inheritedEnvironment", out var envEl) && envEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in envEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { Length: > 0 } val)
                {
                    inherited[prop.Name] = val;
                }
            }
        }

        var keyUnreadable = root.TryGetProperty("lmStudioApiKeyUnreadable", out var ku)
            && ku.ValueKind == JsonValueKind.True;
        var keyNote = GetString(root, "lmStudioApiKeyNote")
            ?? (keyUnreadable ? SettingsViewState.UnreadableLmStudioKeyMessage : null);

        return new SettingsViewState
        {
            Theme = theme,
            ColourBlindFriendly = root.TryGetProperty("colourBlindFriendly", out var cb) && cb.ValueKind == JsonValueKind.True,
            Options = options,
            StorageKind = kind,
            StoragePath = storagePath,
            StorageFallbackTitle = fallbackTitle,
            StorageFallbackNote = fallbackNote,
            StorageProblem = GetString(root, "storageProblem"),
            LmStudioApiKeyNote = keyNote,
            LlamaCppFolderNote = GetString(root, "llamaCppFolderNote"),
            NoticeMessage = GetString(root, "noticeMessage"),
            FieldErrors = errors,
            InheritedEnvironment = inherited,
        };
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
}
