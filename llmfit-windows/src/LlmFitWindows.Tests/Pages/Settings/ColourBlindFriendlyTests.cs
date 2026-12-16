using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>The "Colour-blind friendly colours" switch: how it is saved, and the contrast of its colours, worked out from
/// the values in Tokens.xaml.</summary>
public sealed class ColourBlindFriendlyTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-colours-" + Guid.NewGuid().ToString("N")[..8]);

    public ColourBlindFriendlyTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string SettingsPath => Path.Combine(_tempDir, "settings.json");

    [Fact]
    public void Switch_is_off_by_default_and_survives_a_restart()
    {
        var store = new JsonSettingsStore(SettingsPath);
        Assert.False(store.Current.ColourBlindFriendly);
        AppSettings? told = null;
        store.Changed += (_, s) => told = s;

        store.Update(s => s with { ColourBlindFriendly = true });
        Assert.True(told?.ColourBlindFriendly);
        Assert.Null(store.Problem);
        var restarted = new JsonSettingsStore(SettingsPath);
        Assert.Null(restarted.Problem);
        Assert.True(restarted.Current.ColourBlindFriendly);

        restarted.Update(s => s with { ColourBlindFriendly = false });
        Assert.False(new JsonSettingsStore(SettingsPath).Current.ColourBlindFriendly);
    }

    [Fact]
    public void Old_file_without_the_value_means_off_and_stays_without_it()
    {
        File.WriteAllText(SettingsPath, """{ "version": 1, "theme": "Dark", "ollamaHost": "http://localhost:11434" }""");
        var store = new JsonSettingsStore(SettingsPath);
        Assert.Null(store.Problem);
        Assert.False(store.Current.ColourBlindFriendly);
        Assert.Equal(ThemeChoice.Dark, store.Current.Theme);

        store.Update(s => s with { Theme = ThemeChoice.Light });
        Assert.DoesNotContain("colourBlindFriendly", File.ReadAllText(SettingsPath), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("[true]")]
    [InlineData("{ \"on\": true }")]
    public void Wrong_value_only_means_off_and_loses_nothing_else(string value)
    {
        File.WriteAllText(SettingsPath, $$"""
            {
              "version": 1,
              "theme": "Dark",
              "colourBlindFriendly": {{value}},
              "llamaServerPort": "8081",
              "ollamaHost": "http://localhost:11434",
              "someFutureSetting": { "a": [1, 2] }
            }
            """);

        var store = new JsonSettingsStore(SettingsPath);
        Assert.Null(store.Problem);
        Assert.False(store.Current.ColourBlindFriendly);
        Assert.Equal(ThemeChoice.Dark, store.Current.Theme);

        // A save keeps all the rest too, and turning the switch on then works.
        store.Update(s => s with { ColourBlindFriendly = true });
        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.True(reloaded.Current.ColourBlindFriendly);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
        Assert.Equal("8081", reloaded.Current.LlamaServerPort);
        Assert.Equal("http://localhost:11434", reloaded.Current.OllamaHost);
        using var saved = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        Assert.Equal(2, saved.RootElement.GetProperty("someFutureSetting").GetProperty("a").GetArrayLength());
        Assert.False(File.Exists(Path.Combine(_tempDir, "settings.broken.json")));
    }

    [Fact]
    public void Reset_and_clear_leave_it_alone_as_they_leave_the_theme()
    {
        var store = new JsonSettingsStore(SettingsPath);
        store.Update(s => s with { Theme = ThemeChoice.Dark, ColourBlindFriendly = true, OllamaHost = "http://localhost:11434" });

        store.Update(s => EngineOptions.Default.ApplyTo(s)); // what "Reset llmfit options" does

        Assert.Null(store.Current.OllamaHost);
        Assert.Equal(ThemeChoice.Dark, store.Current.Theme);
        Assert.True(store.Current.ColourBlindFriendly);
    }

    [Fact]
    public void Settings_page_state_carries_the_switch()
    {
        var folder = new DataFolder(_tempDir, DataFolderKind.Given);
        var store = new JsonSettingsStore(folder.SettingsFile);
        Assert.False(SettingsViewStateBuilder.FromStores(folder, store).ColourBlindFriendly);
        store.Update(s => s with { ColourBlindFriendly = true });
        Assert.True(SettingsViewStateBuilder.FromStores(folder, store).ColourBlindFriendly);

        Assert.False(SettingsViewStateBuilder.FromStateData(null).ColourBlindFriendly);
        using var doc = JsonDocument.Parse("""{ "theme": "Dark", "colourBlindFriendly": true }""");
        Assert.True(SettingsViewStateBuilder.FromStateData(doc.RootElement).ColourBlindFriendly);
    }

    // ---- The colours ----

    private const string Prefix = "ColourBlind";

    private static readonly string[] Meanings =
    [
        "PositiveSolid", "OnPositiveSolid", "PositiveFill", "PositiveText", "CautionFill", "CautionText",
        "CriticalFill", "CriticalText", "FitPerfectBar", "FitGoodBar", "FitMarginalBar", "FitTooTightBar",
    ];

    private static Dictionary<string, string> Colours(string theme)
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation", x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Tokens.xaml"));
        return doc.Descendants(xaml + "ResourceDictionary").Single(d => (string?)d.Attribute(x + "Key") == theme)
            .Elements(xaml + "Color").ToDictionary(c => (string)c.Attribute(x + "Key")!, c => c.Value);
    }

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var v = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        Assert.Equal(7, hex.Length); // #RRGGBB, no see-through colours
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    private static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Every_colour_with_a_meaning_has_a_friendly_one_and_nothing_else_does(string theme)
    {
        var colours = Colours(theme);
        Assert.Equal(Meanings.Select(m => Prefix + m + "Color").Order(StringComparer.Ordinal),
            colours.Keys.Where(k => k.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.All(Meanings, m => Assert.True(colours.ContainsKey(m + "Color"), m));
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Friendly_text_has_at_least_4_5_to_1_on_everything_it_is_drawn_on(string theme)
    {
        var c = Colours(theme);
        string New(string name) => c[Prefix + name + "Color"];

        Assert.True(Contrast(New("OnPositiveSolid"), New("PositiveSolid")) >= 4.5);
        foreach (var tone in new[] { "Positive", "Caution", "Critical" })
        {
            // The messages in the banners are in the ordinary text colours.
            Assert.True(Contrast(c["TextSecondaryColor"], New(tone + "Fill")) >= 4.5, tone);
            foreach (var (name, back) in new[]
                     {
                         ("its own fill", New(tone + "Fill")), ("card", c["CardFillColor"]), ("page", c["ContentLayerColor"]),
                         ("grey surface", c["SurfaceAltColor"]), ("selected", c["SelectedFillColor"]),
                     })
            {
                var ratio = Contrast(New(tone + "Text"), back);
                Assert.True(ratio >= 4.5, $"{theme}: {tone} text on {name} is {ratio:0.00}");
            }
        }
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Friendly_perfect_stands_out_from_good_and_from_the_accent(string theme)
    {
        var c = Colours(theme);
        // The other neighbours in the fit bar are kept apart by its 2 px gap.
        Assert.True(Contrast(c[Prefix + "FitPerfectBarColor"], c[Prefix + "FitGoodBarColor"]) >= 3);
        Assert.True(Contrast(c[Prefix + "FitPerfectBarColor"], c["CardFillColor"]) >= 3);
        Assert.True(Contrast(c[Prefix + "PositiveSolidColor"], c["AccentFillColor"]) >= 2);
    }
}
