using System.Security.Cryptography;
using System.Text.Json;

namespace LlmFitWindows.Core.Settings;

/// <summary>Loads and saves <see cref="AppSettings"/>. One class behind one interface, so where and how settings are
/// kept can change without touching the pages.</summary>
public interface ISettingsStore
{
    /// <summary>The settings now in use.</summary>
    AppSettings Current { get; }

    /// <summary>Why the file could not be read or written last time, or null.</summary>
    string? Problem { get; }

    /// <summary>Raised after <see cref="Update"/> changed the settings (on the caller's thread).</summary>
    event EventHandler<AppSettings>? Changed;

    /// <summary>Applies <paramref name="change"/> to the current settings and saves them. A failed save keeps the new
    /// settings in memory and sets <see cref="Problem"/>; it never throws.</summary>
    void Update(Func<AppSettings, AppSettings> change);
}

/// <summary>settings.json in the <see cref="DataFolder"/>. A missing file means the defaults, and nothing is written
/// until a setting changes (so a fresh portable folder stays clean). A broken file is kept as it is and the defaults
/// are used. Saves go to a temp file first, then replace the old file. The LM Studio API key is encrypted for the
/// current Windows user with DPAPI and never written in plain text.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly object _gate = new();
    private readonly ISecretProtector _protector;
    private AppSettings _current;
    /// <summary>True when the last save failed: the same save again then tries once more.</summary>
    private bool _unsaved;

    public JsonSettingsStore(string filePath)
        : this(filePath, DpapiSecretProtector.Instance)
    {
    }

    public JsonSettingsStore(string filePath, ISecretProtector protector)
    {
        ArgumentNullException.ThrowIfNull(protector);
        FilePath = Path.GetFullPath(filePath);
        _protector = protector;
        _current = Load(FilePath, out var problem, _protector);
        Problem = problem;
    }

    public string FilePath { get; }

    public AppSettings Current { get { lock (_gate) return _current; } }

    public string? Problem { get; private set; }

    public event EventHandler<AppSettings>? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings next;
        lock (_gate)
        {
            var proposed = change(_current) ?? _current;
            if (proposed == _current && !_unsaved) return;
            next = PrepareSecretForSave(_current, proposed, _protector, out var protectProblem);
            _current = next;
            Problem = protectProblem ?? Save(FilePath, next, _protector);
            _unsaved = protectProblem is null && Problem is not null;
        }
        Changed?.Invoke(this, next);
    }

    /// <summary>Reads a settings file. Missing: defaults, no problem. Unreadable or not valid JSON: defaults and the
    /// reason. Migrates a legacy plain-text <c>lmStudioApiKey</c> once to DPAPI and re-saves without the plain field.</summary>
    public static AppSettings Load(string path, out string? problem, ISecretProtector? protector = null)
    {
        problem = null;
        var secretProtector = protector ?? DpapiSecretProtector.Instance;
        try
        {
            if (!File.Exists(path)) return AppSettings.Default;
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize(json, SettingsJson.Default.SettingsFileReadDto);
            if (dto is null) return AppSettings.Default;

            string? plainKey = null;
            string? protectedKey = string.IsNullOrWhiteSpace(dto.LmStudioApiKeyProtected)
                ? null
                : dto.LmStudioApiKeyProtected.Trim();
            var unreadable = false;
            var needsMigrationSave = false;

            if (protectedKey is not null)
            {
                if (secretProtector.TryUnprotect(protectedKey, out var decrypted))
                {
                    plainKey = decrypted;
                }
                else
                {
                    plainKey = null;
                    unreadable = true;
                }
                if (!string.IsNullOrWhiteSpace(dto.LmStudioApiKey))
                {
                    // Drop any lingering plain-text field even when an encrypted value is already present.
                    needsMigrationSave = true;
                }
            }
            else if (!string.IsNullOrWhiteSpace(dto.LmStudioApiKey))
            {
                plainKey = dto.LmStudioApiKey.Trim();
                try
                {
                    protectedKey = secretProtector.Protect(plainKey);
                    needsMigrationSave = true;
                }
                catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
                {
                    problem = "The saved LM Studio API key could not be encrypted on this PC.";
                    protectedKey = null;
                }
            }

            var loaded = new AppSettings
            {
                Version = dto.Version,
                Theme = dto.Theme,
                LlamaCppPath = dto.LlamaCppPath,
                LlamaServerHost = dto.LlamaServerHost,
                LlamaServerPort = dto.LlamaServerPort,
                CustomModelsPath = dto.CustomModelsPath,
                OllamaHost = dto.OllamaHost,
                LmStudioHost = dto.LmStudioHost,
                LmStudioApiKey = plainKey,
                LmStudioApiKeyProtected = protectedKey,
                LmStudioApiKeyUnreadable = unreadable,
                DockerModelRunnerHost = dto.DockerModelRunnerHost,
                VllmHost = dto.VllmHost,
                VllmPort = dto.VllmPort,
                MlxLmHost = dto.MlxLmHost,
                RamaLamaHost = dto.RamaLamaHost,
                FerrumHost = dto.FerrumHost,
            };

            if (needsMigrationSave)
            {
                problem = Save(path, loaded, secretProtector);
            }

            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            problem = $"The settings file {path} could not be read ({ex.Message}). Using the defaults.";
            return AppSettings.Default;
        }
    }

    /// <summary>Writes the file without any plain-text API key. Returns null when saved, else the reason.</summary>
    public static string? Save(string path, AppSettings settings, ISecretProtector? protector = null)
    {
        var secretProtector = protector ?? DpapiSecretProtector.Instance;
        string? protectedKey = settings.LmStudioApiKeyProtected;
        if (!string.IsNullOrWhiteSpace(settings.LmStudioApiKey))
        {
            if (string.IsNullOrWhiteSpace(protectedKey))
            {
                try
                {
                    protectedKey = secretProtector.Protect(settings.LmStudioApiKey.Trim());
                }
                catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
                {
                    return $"The LM Studio API key could not be encrypted ({ex.Message}). Settings were not saved.";
                }
            }
        }
        else if (!settings.LmStudioApiKeyUnreadable)
        {
            protectedKey = null;
        }

        var dto = new SettingsFileWriteDto
        {
            Version = settings.Version,
            Theme = settings.Theme,
            LlamaCppPath = settings.LlamaCppPath,
            LlamaServerHost = settings.LlamaServerHost,
            LlamaServerPort = settings.LlamaServerPort,
            CustomModelsPath = settings.CustomModelsPath,
            OllamaHost = settings.OllamaHost,
            LmStudioHost = settings.LmStudioHost,
            LmStudioApiKeyProtected = protectedKey,
            DockerModelRunnerHost = settings.DockerModelRunnerHost,
            VllmHost = settings.VllmHost,
            VllmPort = settings.VllmPort,
            MlxLmHost = settings.MlxLmHost,
            RamaLamaHost = settings.RamaLamaHost,
            FerrumHost = settings.FerrumHost,
        };

        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(dto, SettingsJson.Default.SettingsFileWriteDto));
            File.Move(temp, path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return $"The settings could not be saved to {path} ({ex.Message}). They last until the app closes.";
        }
    }

    private static AppSettings PrepareSecretForSave(
        AppSettings previous,
        AppSettings proposed,
        ISecretProtector protector,
        out string? problem)
    {
        problem = null;
        var prevKey = string.IsNullOrWhiteSpace(previous.LmStudioApiKey) ? null : previous.LmStudioApiKey.Trim();
        var nextKey = string.IsNullOrWhiteSpace(proposed.LmStudioApiKey) ? null : proposed.LmStudioApiKey.Trim();

        // If the API key itself did not change and the caller did not explicitly clear an unreadable key, keep the
        // existing protected blob and unreadable flag intact (for example when saving only Theme).
        if (string.Equals(prevKey, nextKey, StringComparison.Ordinal)
            && proposed.LmStudioApiKeyUnreadable == previous.LmStudioApiKeyUnreadable
            && string.Equals(proposed.LmStudioApiKeyProtected, previous.LmStudioApiKeyProtected, StringComparison.Ordinal))
        {
            return proposed;
        }

        // A saved key this PC cannot read is cleared only on purpose (its encrypted value set to null). Any other
        // change with a blank key keeps it, so a save on one PC never erases the key another PC still uses.
        if (nextKey is null
            && previous.LmStudioApiKeyUnreadable
            && !string.IsNullOrWhiteSpace(previous.LmStudioApiKeyProtected)
            && string.Equals(proposed.LmStudioApiKeyProtected, previous.LmStudioApiKeyProtected, StringComparison.Ordinal))
        {
            return proposed with { LmStudioApiKey = null, LmStudioApiKeyUnreadable = true };
        }

        if (nextKey is null)
        {
            return proposed with
            {
                LmStudioApiKey = null,
                LmStudioApiKeyProtected = null,
                LmStudioApiKeyUnreadable = false,
            };
        }

        try
        {
            var blob = protector.Protect(nextKey);
            return proposed with
            {
                LmStudioApiKey = nextKey,
                LmStudioApiKeyProtected = blob,
                LmStudioApiKeyUnreadable = false,
            };
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            problem = $"The LM Studio API key could not be encrypted ({ex.Message}). It lasts until the app closes.";
            return proposed with
            {
                LmStudioApiKey = nextKey,
                LmStudioApiKeyProtected = null,
                LmStudioApiKeyUnreadable = false,
            };
        }
    }
}
