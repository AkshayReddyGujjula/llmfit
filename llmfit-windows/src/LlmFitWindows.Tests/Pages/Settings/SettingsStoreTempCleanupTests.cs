using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>An old temp file of an interrupted settings save is removed at the next start, and nothing else is.</summary>
public sealed class SettingsStoreTempCleanupTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-temp-cleanup-" + Guid.NewGuid().ToString("N")[..8]);

    public SettingsStoreTempCleanupTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string Own(string name, DateTime writtenUtc)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, "leftover");
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    [Fact]
    public void Startup_deletes_only_old_temp_files_with_exactly_our_name_pattern()
    {
        var settings = Path.Combine(_tempDir, "settings.json");
        var old = DateTime.UtcNow.AddDays(-2);
        var fresh = DateTime.UtcNow.AddHours(-23);
        var id = Guid.NewGuid().ToString("N");

        var oldOwn = Own($"settings.json.{id}.tmp", old);
        var freshOwn = Own($"settings.json.{Guid.NewGuid():N}.tmp", fresh);
        var oldUpper = Own($"settings.json.{Guid.NewGuid().ToString("N").ToUpperInvariant()}.tmp", old);
        var oldHyphen = Own($"settings.json.{Guid.NewGuid():D}.tmp", old);
        var oldShort = Own("settings.json.abc123.tmp", old);
        var oldOther = Own($"other.json.{Guid.NewGuid():N}.tmp", old);
        var oldPlain = Own("settings.json.tmp", old);
        var oldLog = Own("app-20261215.log", old);

        var store = new JsonSettingsStore(settings);

        Assert.Null(store.Problem);
        Assert.False(File.Exists(oldOwn));
        Assert.True(File.Exists(freshOwn));
        Assert.True(File.Exists(oldUpper));
        Assert.True(File.Exists(oldHyphen));
        Assert.True(File.Exists(oldShort));
        Assert.True(File.Exists(oldOther));
        Assert.True(File.Exists(oldPlain));
        Assert.True(File.Exists(oldLog));
    }
}
