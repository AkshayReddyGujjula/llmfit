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
    /// settings in memory and sets <see cref="Problem"/>; it never throws. <paramref name="clears"/> is true only for
    /// the Clear and Reset buttons, whose change can look like no change on a page that showed the defaults.</summary>
    void Update(Func<AppSettings, AppSettings> change, bool clears = false);
}

/// <summary>How a settings file read ended.</summary>
internal enum SettingsLoadStatus
{
    /// <summary>There is no file yet: the defaults, no problem.</summary>
    Missing,

    /// <summary>The file was read (it may still carry a migration-save problem).</summary>
    Loaded,

    /// <summary>The file could not be read now (locked, sharing or access error): the defaults for now.</summary>
    Unreadable,

    /// <summary>The file has broken content: the defaults, and the old file is copied before it is replaced.</summary>
    Broken,
}

internal readonly record struct SettingsLoadResult(AppSettings Settings, string? Problem, SettingsLoadStatus Status, string? ReadError = null);

/// <summary>settings.json in the <see cref="DataFolder"/>. A missing file means the defaults, and nothing is written
/// until a setting changes (so a fresh portable folder stays clean). A file that cannot be read now keeps the
/// defaults in memory and is read again before the next save; nothing on disk is replaced while it stays unreadable.
/// A broken file is copied once to <c>settings.broken.json</c> before the first save replaces it. Saves go to a unique
/// temp file first, then replace the old file. The LM Studio API key is encrypted for the current Windows user with
/// DPAPI and never written in plain text.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    /// <summary>Short retry pauses for a file that is briefly locked at start: 50 + 100 + 150 = 300 ms in all.</summary>
    private static readonly int[] ReadRetryDelaysMs = [50, 100, 150];

    private readonly object _gate = new();
    private readonly ISecretProtector _protector;
    private AppSettings _current;
    private string? _problem;
    /// <summary>True when the last save failed: the same save again then tries once more.</summary>
    private bool _unsaved;
    /// <summary>True when the file could not be read at start: each Update reads it again before saving.</summary>
    private bool _pendingReload;
    /// <summary>Changes made while the file could not be read, in order, kept to apply on top of the file once it
    /// can be read again. Fields the page only showed with their defaults stay as they are in the file.</summary>
    private readonly List<PendingEdit> _pendingEdits = new();
    /// <summary>True when load found broken content: copy it to settings.broken.json before the first save replaces it.</summary>
    private bool _brokenBackupPending;

    public JsonSettingsStore(string filePath)
        : this(filePath, DpapiSecretProtector.Instance)
    {
    }

    public JsonSettingsStore(string filePath, ISecretProtector protector)
    {
        ArgumentNullException.ThrowIfNull(protector);
        FilePath = Path.GetFullPath(filePath);
        _protector = protector;
        DeleteOldTempFiles();
        var loaded = LoadFile(FilePath, _protector);
        _current = loaded.Settings;
        _problem = loaded.Problem;
        _pendingReload = loaded.Status == SettingsLoadStatus.Unreadable;
        _brokenBackupPending = loaded.Status == SettingsLoadStatus.Broken;
    }

    public string FilePath { get; }

    public AppSettings Current { get { lock (_gate) return _current; } }

    public string? Problem { get { lock (_gate) return _problem; } }

    public event EventHandler<AppSettings>? Changed;

    public void Update(Func<AppSettings, AppSettings> change, bool clears = false)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings? changed = null;
        lock (_gate)
        {
            if (_pendingReload)
            {
                // Never save while the file stays unreadable, and never sleep here: Update runs on the window's thread.
                var reload = LoadFile(FilePath, _protector, retry: false);
                if (reload.Status == SettingsLoadStatus.Unreadable)
                {
                    var previous = _current;
                    var proposedNow = change(_current) ?? _current;
                    var inMemory = PrepareSecretForSave(_current, proposedNow, _protector, out var protectProblem);
                    if (clears) _pendingEdits.Add(PendingEdit.FromClear(change));
                    else if (inMemory != previous) _pendingEdits.Add(PendingEdit.FromFields(previous, inMemory));
                    _current = inMemory;
                    _problem = protectProblem is null
                        ? UnreadableChangeProblem(reload.ReadError)
                        : protectProblem + " The saved file was not changed.";
                    if (inMemory == previous) return;
                    changed = inMemory;
                }
                else
                {
                    _pendingReload = false;
                    var visibleBefore = _current;
                    var baseSettings = reload.Status == SettingsLoadStatus.Loaded ? reload.Settings : AppSettings.Default;
                    _brokenBackupPending = reload.Status == SettingsLoadStatus.Broken;
                    _current = baseSettings;
                    _unsaved = false;

                    // The page built its change from what it showed (the defaults after a failed read). Only the
                    // fields that change in that view are applied on top of the file, never its unseen values.
                    // Clear and Reset say so, and their change is applied to the file's own values.
                    var working = baseSettings;
                    foreach (var edit in _pendingEdits) working = edit.Apply(working);
                    _pendingEdits.Clear();
                    AppSettings proposed;
                    if (clears)
                    {
                        proposed = change(working) ?? working;
                    }
                    else
                    {
                        var proposedFromVisible = change(visibleBefore) ?? visibleBefore;
                        var changedFields = ChangedFields(visibleBefore, proposedFromVisible).ToHashSet(StringComparer.Ordinal);
                        proposed = CopyFields(working, proposedFromVisible, changedFields);
                    }
                    var next = PrepareSecretForSave(baseSettings, proposed, _protector, out var protectProblem);
                    _problem = Persist(next, protectProblem);
                    changed = next;
                }
            }
            else
            {
                var proposed = change(_current) ?? _current;
                if (proposed == _current && !_unsaved) return;
                var next = PrepareSecretForSave(_current, proposed, _protector, out var protectProblem);
                _problem = Persist(next, protectProblem);
                changed = next;
            }
        }
        if (changed is not null) Changed?.Invoke(this, changed);
    }

    /// <summary>Saves <paramref name="next"/> and gives the one problem to show, after the save has finished.</summary>
    private string? Persist(AppSettings next, string? protectProblem)
    {
        _current = next;
        if (protectProblem is not null)
        {
            _unsaved = false;
            return protectProblem;
        }
        BackupBrokenFileIfPending();
        var problem = Save(FilePath, next, _protector);
        _unsaved = problem is not null;
        if (problem is null) _brokenBackupPending = false;
        return problem;
    }

    private string UnreadableChangeProblem(string? readError) =>
        $"The settings file {FilePath} could not be read now ({readError}). The change lasts until the app closes and the saved file was not changed.";

    /// <summary>Reads a settings file. Missing: defaults, no problem. Unreadable or not valid JSON: defaults and the
    /// reason. Migrates a legacy plain-text <c>lmStudioApiKey</c> once to DPAPI and re-saves without the plain field.
    /// A briefly locked file is tried again for up to about 300 ms.</summary>
    public static AppSettings Load(string path, out string? problem, ISecretProtector? protector = null)
    {
        var result = LoadFile(path, protector ?? DpapiSecretProtector.Instance);
        problem = result.Problem;
        return result.Settings;
    }

    /// <summary>Reads the file and says what kind of read result it was, for the store's recover-before-save rule.</summary>
    internal static SettingsLoadResult LoadFile(string path, ISecretProtector protector, bool retry = true)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (!File.Exists(path)) return new(AppSettings.Default, null, SettingsLoadStatus.Missing);
            try
            {
                var json = File.ReadAllText(path);
                return ParseLoaded(path, json, protector);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new(AppSettings.Default, null, SettingsLoadStatus.Missing);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!retry || attempt >= ReadRetryDelaysMs.Length)
                {
                    return new(AppSettings.Default,
                        $"The settings file {path} could not be read now ({ex.Message}). Using the defaults for now.",
                        SettingsLoadStatus.Unreadable,
                        ex.Message);
                }
                Thread.Sleep(ReadRetryDelaysMs[attempt]);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return new(AppSettings.Default,
                    $"The settings file {path} could not be read ({ex.Message}). Using the defaults.",
                    SettingsLoadStatus.Broken);
            }
        }
    }

    private static SettingsLoadResult ParseLoaded(string path, string json, ISecretProtector secretProtector)
    {
        var dto = JsonSerializer.Deserialize(json, SettingsJson.Default.SettingsFileReadDto);
        if (dto is null)
        {
            return new(AppSettings.Default,
                $"The settings file {path} could not be read (the file is empty or not valid settings). Using the defaults.",
                SettingsLoadStatus.Broken);
        }

        string? plainKey = null;
        string? protectedKey = string.IsNullOrWhiteSpace(dto.LmStudioApiKeyProtected)
            ? null
            : dto.LmStudioApiKeyProtected.Trim();
        var unreadable = false;
        var needsMigrationSave = false;
        string? problem = null;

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
            ColourBlindFriendly = dto.ColourBlindFriendly is { ValueKind: JsonValueKind.True },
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
            ExtraFields = dto.ExtraFields,
        };

        if (needsMigrationSave)
        {
            problem = Save(path, loaded, secretProtector);
        }

        return new(loaded, problem, SettingsLoadStatus.Loaded);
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
            ColourBlindFriendly = settings.ColourBlindFriendly ? true : null,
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
            ExtraFields = settings.ExtraFields,
        };

        // A unique temp name means a leftover settings.json.tmp can never block a save.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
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

    /// <summary>At start, removes leftover temp files of an interrupted save that are older than a day: exactly
    /// <c>&lt;settings file name&gt;.&lt;32 lowercase hex digits&gt;.tmp</c> in the same folder.</summary>
    private void DeleteOldTempFiles()
    {
        try
        {
            var folder = Path.GetDirectoryName(FilePath);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            var prefix = Path.GetFileName(FilePath) + ".";
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (var file in Directory.EnumerateFiles(folder, prefix + "*.tmp"))
            {
                var name = Path.GetFileName(file);
                if (name.Length != prefix.Length + 32 + 4 || !name.StartsWith(prefix, StringComparison.Ordinal)
                    || !name.EndsWith(".tmp", StringComparison.Ordinal)) continue;
                var own = true;
                for (var i = prefix.Length; i < prefix.Length + 32; i++)
                {
                    var c = name[i];
                    if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) { own = false; break; }
                }
                if (!own) continue;
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or System.Security.SecurityException) { }
    }

    /// <summary>Where a broken settings file is copied before its first replacement: <c>settings.broken.json</c>
    /// beside <c>settings.json</c>.</summary>
    internal static string BrokenBackupPath(string path)
    {
        var folder = Path.GetDirectoryName(path);
        var name = Path.GetFileNameWithoutExtension(path) + ".broken.json";
        return string.IsNullOrEmpty(folder) ? name : Path.Combine(folder, name);
    }

    private void BackupBrokenFileIfPending()
    {
        if (!_brokenBackupPending) return;
        try
        {
            if (File.Exists(FilePath))
                File.Copy(FilePath, BrokenBackupPath(FilePath), overwrite: true);
            _brokenBackupPending = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The copy is only a courtesy: a failed copy must not stop the save.
        }
    }

    /// <summary>One change made while the file was unreadable: either its changed fields, or a Clear/Reset delegate
    /// that is applied to the file's own values.</summary>
    private sealed record PendingEdit(HashSet<string>? Fields, AppSettings? Source, Func<AppSettings, AppSettings>? Clear)
    {
        public static PendingEdit FromFields(AppSettings before, AppSettings after) =>
            new(ChangedFields(before, after).ToHashSet(StringComparer.Ordinal), after, null);

        public static PendingEdit FromClear(Func<AppSettings, AppSettings> change) => new(null, null, change);

        public AppSettings Apply(AppSettings settings) =>
            Clear is not null ? Clear(settings) ?? settings : CopyFields(settings, Source!, Fields!);
    }

    private static IEnumerable<string> ChangedFields(AppSettings before, AppSettings after)
    {
        if (before.Version != after.Version) yield return nameof(AppSettings.Version);
        if (before.Theme != after.Theme) yield return nameof(AppSettings.Theme);
        if (before.ColourBlindFriendly != after.ColourBlindFriendly) yield return nameof(AppSettings.ColourBlindFriendly);
        if (before.LlamaCppPath != after.LlamaCppPath) yield return nameof(AppSettings.LlamaCppPath);
        if (before.LlamaServerHost != after.LlamaServerHost) yield return nameof(AppSettings.LlamaServerHost);
        if (before.LlamaServerPort != after.LlamaServerPort) yield return nameof(AppSettings.LlamaServerPort);
        if (before.CustomModelsPath != after.CustomModelsPath) yield return nameof(AppSettings.CustomModelsPath);
        if (before.OllamaHost != after.OllamaHost) yield return nameof(AppSettings.OllamaHost);
        if (before.LmStudioHost != after.LmStudioHost) yield return nameof(AppSettings.LmStudioHost);
        if (before.LmStudioApiKey != after.LmStudioApiKey) yield return nameof(AppSettings.LmStudioApiKey);
        if (before.LmStudioApiKeyProtected != after.LmStudioApiKeyProtected) yield return nameof(AppSettings.LmStudioApiKeyProtected);
        if (before.LmStudioApiKeyUnreadable != after.LmStudioApiKeyUnreadable) yield return nameof(AppSettings.LmStudioApiKeyUnreadable);
        if (before.DockerModelRunnerHost != after.DockerModelRunnerHost) yield return nameof(AppSettings.DockerModelRunnerHost);
        if (before.VllmHost != after.VllmHost) yield return nameof(AppSettings.VllmHost);
        if (before.VllmPort != after.VllmPort) yield return nameof(AppSettings.VllmPort);
        if (before.MlxLmHost != after.MlxLmHost) yield return nameof(AppSettings.MlxLmHost);
        if (before.RamaLamaHost != after.RamaLamaHost) yield return nameof(AppSettings.RamaLamaHost);
        if (before.FerrumHost != after.FerrumHost) yield return nameof(AppSettings.FerrumHost);
        if (!ReferenceEquals(before.ExtraFields, after.ExtraFields)) yield return nameof(AppSettings.ExtraFields);
    }

    private static AppSettings CopyFields(AppSettings target, AppSettings source, HashSet<string> fields) => target with
    {
        Version = fields.Contains(nameof(AppSettings.Version)) ? source.Version : target.Version,
        Theme = fields.Contains(nameof(AppSettings.Theme)) ? source.Theme : target.Theme,
        ColourBlindFriendly = fields.Contains(nameof(AppSettings.ColourBlindFriendly)) ? source.ColourBlindFriendly : target.ColourBlindFriendly,
        LlamaCppPath = fields.Contains(nameof(AppSettings.LlamaCppPath)) ? source.LlamaCppPath : target.LlamaCppPath,
        LlamaServerHost = fields.Contains(nameof(AppSettings.LlamaServerHost)) ? source.LlamaServerHost : target.LlamaServerHost,
        LlamaServerPort = fields.Contains(nameof(AppSettings.LlamaServerPort)) ? source.LlamaServerPort : target.LlamaServerPort,
        CustomModelsPath = fields.Contains(nameof(AppSettings.CustomModelsPath)) ? source.CustomModelsPath : target.CustomModelsPath,
        OllamaHost = fields.Contains(nameof(AppSettings.OllamaHost)) ? source.OllamaHost : target.OllamaHost,
        LmStudioHost = fields.Contains(nameof(AppSettings.LmStudioHost)) ? source.LmStudioHost : target.LmStudioHost,
        LmStudioApiKey = fields.Contains(nameof(AppSettings.LmStudioApiKey)) ? source.LmStudioApiKey : target.LmStudioApiKey,
        LmStudioApiKeyProtected = fields.Contains(nameof(AppSettings.LmStudioApiKeyProtected)) ? source.LmStudioApiKeyProtected : target.LmStudioApiKeyProtected,
        LmStudioApiKeyUnreadable = fields.Contains(nameof(AppSettings.LmStudioApiKeyUnreadable)) ? source.LmStudioApiKeyUnreadable : target.LmStudioApiKeyUnreadable,
        DockerModelRunnerHost = fields.Contains(nameof(AppSettings.DockerModelRunnerHost)) ? source.DockerModelRunnerHost : target.DockerModelRunnerHost,
        VllmHost = fields.Contains(nameof(AppSettings.VllmHost)) ? source.VllmHost : target.VllmHost,
        VllmPort = fields.Contains(nameof(AppSettings.VllmPort)) ? source.VllmPort : target.VllmPort,
        MlxLmHost = fields.Contains(nameof(AppSettings.MlxLmHost)) ? source.MlxLmHost : target.MlxLmHost,
        RamaLamaHost = fields.Contains(nameof(AppSettings.RamaLamaHost)) ? source.RamaLamaHost : target.RamaLamaHost,
        FerrumHost = fields.Contains(nameof(AppSettings.FerrumHost)) ? source.FerrumHost : target.FerrumHost,
        ExtraFields = fields.Contains(nameof(AppSettings.ExtraFields)) ? source.ExtraFields : target.ExtraFields,
    };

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
