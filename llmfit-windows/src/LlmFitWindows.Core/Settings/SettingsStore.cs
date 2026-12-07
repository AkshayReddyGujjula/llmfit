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
/// are used. Saves go to a temp file first, then replace the old file.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly object _gate = new();
    private AppSettings _current;

    public JsonSettingsStore(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        _current = Load(FilePath, out var problem);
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
            next = change(_current) ?? _current;
            if (next == _current) return;
            _current = next;
            Problem = Save(FilePath, next);
        }
        Changed?.Invoke(this, next);
    }

    /// <summary>Reads a settings file. Missing: defaults, no problem. Unreadable or not valid JSON: defaults and the reason.</summary>
    public static AppSettings Load(string path, out string? problem)
    {
        problem = null;
        try
        {
            if (!File.Exists(path)) return AppSettings.Default;
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, SettingsJson.Default.AppSettings) ?? AppSettings.Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            problem = $"The settings file {path} could not be read ({ex.Message}). Using the defaults.";
            return AppSettings.Default;
        }
    }

    /// <summary>Writes the file. Returns null when saved, else the reason.</summary>
    public static string? Save(string path, AppSettings settings)
    {
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
            File.Move(temp, path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return $"The settings could not be saved to {path} ({ex.Message}). They last until the app closes.";
        }
    }
}
