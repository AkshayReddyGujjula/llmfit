using System.Text;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>A portable folder used on two PCs (or by two Windows users): the LM Studio key saved on PC A cannot be
/// read on PC B. Saving other settings on PC B must keep it, and PC B must say plainly that it cannot read it.</summary>
public sealed class SettingsKeyFromOtherPcTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "llmfit-settings-otherpc-" + Guid.NewGuid().ToString("N")[..8]);

    public SettingsKeyFromOtherPcTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    /// <summary>Stands in for DPAPI on one PC: it reads only what it wrote itself.</summary>
    private sealed class PcProtector(string pc) : ISecretProtector
    {
        public string Protect(string plainText) => pc + ":" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));

        public bool TryUnprotect(string protectedBase64, out string? plainText)
        {
            plainText = null;
            if (!protectedBase64.StartsWith(pc + ":", StringComparison.Ordinal)) return false;
            plainText = Encoding.UTF8.GetString(Convert.FromBase64String(protectedBase64[(pc.Length + 1)..]));
            return true;
        }
    }

    private static readonly PcProtector PcA = new("A");
    private static readonly PcProtector PcB = new("B");

    private void SaveKeyOnPcA(string key)
    {
        var a = new JsonSettingsStore(SettingsPath, PcA);
        a.Update(s => s.WithLmStudioKeyFromBox(key));
        Assert.Equal(key, new JsonSettingsStore(SettingsPath, PcA).Current.LmStudioApiKey);
    }

    [Fact]
    public void SavingProvidersWithABlankKeyBoxOnAnotherPc_KeepsTheKeyForThePcThatSavedIt()
    {
        SaveKeyOnPcA("key-from-pc-a");

        var b = new JsonSettingsStore(SettingsPath, PcB);
        Assert.True(b.Current.LmStudioApiKeyUnreadable);
        Assert.Null(b.Current.LmStudioApiKey);

        // The Settings page's provider save: only the Ollama host changes; the key box is blank on PC B.
        b.Update(s => s.WithLmStudioKeyFromBox("") with { OllamaHost = "http://box:11434" });
        Assert.Null(b.Problem);
        Assert.True(b.Current.LmStudioApiKeyUnreadable);
        Assert.Equal("http://box:11434", b.Current.OllamaHost);
        Assert.False(b.Current.ToEngineDefaults().Environment.ContainsKey("LMSTUDIO_API_KEY"));

        // PC B still tells the user plainly after the save.
        var view = SettingsViewStateBuilder.FromStores(new DataFolder(_dir, DataFolderKind.Portable), b);
        Assert.Equal(SettingsViewState.UnreadableLmStudioKeyMessage, view.LmStudioApiKeyNote);
        var reopenedOnB = new JsonSettingsStore(SettingsPath, PcB);
        Assert.True(reopenedOnB.Current.LmStudioApiKeyUnreadable);

        // Back on PC A, the key is still there and the new host was saved.
        var backOnA = new JsonSettingsStore(SettingsPath, PcA);
        Assert.Equal("key-from-pc-a", backOnA.Current.LmStudioApiKey);
        Assert.False(backOnA.Current.LmStudioApiKeyUnreadable);
        Assert.Equal("http://box:11434", backOnA.Current.OllamaHost);
    }

    [Fact]
    public void OlderCallersThatOnlyResetTheUnreadableFlag_StillKeepTheKey()
    {
        SaveKeyOnPcA("key-from-pc-a");
        var b = new JsonSettingsStore(SettingsPath, PcB);

        b.Update(s => s with { VllmPort = "8001", LmStudioApiKey = null, LmStudioApiKeyUnreadable = false });

        Assert.True(b.Current.LmStudioApiKeyUnreadable);
        Assert.Equal("key-from-pc-a", new JsonSettingsStore(SettingsPath, PcA).Current.LmStudioApiKey);
    }

    [Fact]
    public void TypingANewKeyOnAnotherPc_ReplacesTheUnreadableKey()
    {
        SaveKeyOnPcA("key-from-pc-a");
        var b = new JsonSettingsStore(SettingsPath, PcB);

        b.Update(s => s.WithLmStudioKeyFromBox("  key-from-pc-b  "));

        Assert.False(b.Current.LmStudioApiKeyUnreadable);
        Assert.Equal("key-from-pc-b", new JsonSettingsStore(SettingsPath, PcB).Current.LmStudioApiKey);
        Assert.DoesNotContain("key-from-pc-b", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
        Assert.True(new JsonSettingsStore(SettingsPath, PcA).Current.LmStudioApiKeyUnreadable);
    }

    [Fact]
    public void ClearProvidersAndResetAll_RemoveTheUnreadableKeyOnPurpose()
    {
        SaveKeyOnPcA("key-from-pc-a");
        var b = new JsonSettingsStore(SettingsPath, PcB);

        // The Clear providers button sets the encrypted value to null on purpose.
        b.Update(s => s with { LmStudioApiKey = null, LmStudioApiKeyProtected = null, LmStudioApiKeyUnreadable = false });
        Assert.False(b.Current.LmStudioApiKeyUnreadable);
        Assert.DoesNotContain("lmStudioApiKeyProtected", File.ReadAllText(SettingsPath), StringComparison.Ordinal);

        SaveKeyOnPcA("key-from-pc-a");
        var b2 = new JsonSettingsStore(SettingsPath, PcB);
        b2.Update(s => EngineOptions.Default.ApplyTo(s));
        Assert.Null(new JsonSettingsStore(SettingsPath, PcA).Current.LmStudioApiKey);
    }

    [Fact]
    public void ABlankKeyBoxStillClearsAKeyThisPcCanRead()
    {
        SaveKeyOnPcA("key-from-pc-a");
        var a = new JsonSettingsStore(SettingsPath, PcA);

        a.Update(s => s.WithLmStudioKeyFromBox(null));

        Assert.Null(a.Current.LmStudioApiKey);
        Assert.Null(new JsonSettingsStore(SettingsPath, PcA).Current.LmStudioApiKey);
    }
}
