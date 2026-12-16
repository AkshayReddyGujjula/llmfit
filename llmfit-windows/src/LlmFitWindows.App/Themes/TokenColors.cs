using LlmFitWindows.Core.Settings;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace LlmFitWindows.App.Themes;

/// <summary>Reads a colour token (for example "TextPrimaryColor") from Tokens.xaml for a given theme, for the few
/// places that need a Color in code (the window's own buttons, the PNG background). Pages and controls use
/// {ThemeResource ...Brush} in XAML instead, which follows the theme by itself.</summary>
public static class TokenColors
{
    /// <summary>True while Windows uses a contrast theme.</summary>
    public static bool IsHighContrast
    {
        get
        {
            try { return new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        }
    }

    /// <summary>A colour for code that paints outside XAML (the caption buttons): in a contrast theme the Windows system
    /// colour <paramref name="highContrast"/>; otherwise the token, as <see cref="Get"/>.</summary>
    public static Color GetForShell(string key, ElementTheme theme, Windows.UI.ViewManagement.UIElementType highContrast)
    {
        if (!IsHighContrast) return Get(key, theme);
        try { return new Windows.UI.ViewManagement.UISettings().UIElementColor(highContrast); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Get(key, theme); }
    }

    public static Color Get(string key, ElementTheme theme)
    {
        if (ColourBlindColors.On && Find(ColourBlindColors.Prefix + key, theme) is { } friendly) return friendly;
        return Find(key, theme)
            ?? throw new KeyNotFoundException($"Colour token {key} ({ThemeKey(theme)}) not found in Tokens.xaml.");
    }

    private static Color? Find(string key, ElementTheme theme)
    {
        foreach (var rd in Dictionaries(theme))
            if (rd.TryGetValue(key, out var v) && v is Color c) return c;
        return null;
    }

    private static string ThemeKey(ElementTheme theme) => theme == ElementTheme.Dark ? "Dark" : "Light";

    /// <summary>The app's resource lists for one theme.</summary>
    internal static IEnumerable<ResourceDictionary> Dictionaries(ElementTheme theme)
    {
        foreach (var dict in Walk(Application.Current.Resources))
            if (dict.ThemeDictionaries.TryGetValue(ThemeKey(theme), out var td) && td is ResourceDictionary rd) yield return rd;
    }

    private static IEnumerable<ResourceDictionary> Walk(ResourceDictionary d)
    {
        yield return d;
        foreach (var m in d.MergedDictionaries)
            foreach (var x in Walk(m)) yield return x;
    }
}

/// <summary>The colours with a meaning (fit levels, saved, warning, error) in blue and orange instead of green and red. The
/// colours are the "ColourBlind..." ones in Tokens.xaml. Every page, dialog and tooltip draws with the same few brushes, so
/// changing the colour inside those brushes changes all of them at once. Until the switch is used for the first time
/// nothing is touched, and the High contrast list never is.</summary>
public static class ColourBlindColors
{
    public const string Prefix = "ColourBlind";

    // By name, never by going through the list: that makes WinUI create every brush in it, and the brushes of the theme
    // that Windows does not use then get the colours of the other theme.
    private static readonly string[] s_names =
    [
        "PositiveSolid", "OnPositiveSolid", "PositiveFill", "PositiveText", "CautionFill", "CautionText",
        "CriticalFill", "CriticalText", "FitPerfectBar", "FitGoodBar", "FitMarginalBar", "FitTooTightBar",
    ];

    public static bool On { get; private set; }

    public static void Use(bool on)
    {
        if (On == on) return;
        On = on;
        foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            foreach (var list in TokenColors.Dictionaries(theme))
                foreach (var name in s_names)
                    if (list.TryGetValue(name + "Brush", out var found) && found is Microsoft.UI.Xaml.Media.SolidColorBrush brush)
                        brush.Color = TokenColors.Get(name + "Color", theme);
        Tint.Recolour();
    }
}

/// <summary>Re-points a built-in control's own theme resources (InfoBar backgrounds, for example) at the colour tokens,
/// per theme, on one element. Light and Dark get the token colours; High contrast keeps the system ones.</summary>
public static class TokenResources
{
    public static void Apply(FrameworkElement element, params (string Key, string ColorToken)[] map)
    {
        ArgumentNullException.ThrowIfNull(element);
        foreach (var (name, theme) in new[] { ("Light", ElementTheme.Light), ("Dark", ElementTheme.Dark) })
        {
            var d = new ResourceDictionary();
            foreach (var (key, token) in map) d[key] = new Microsoft.UI.Xaml.Media.SolidColorBrush(TokenColors.Get(token, theme));
            element.Resources.ThemeDictionaries[name] = d;
        }
        element.Resources.ThemeDictionaries["HighContrast"] = new ResourceDictionary();
    }
}

/// <summary>The light and dark switch. The Settings page shows <see cref="Current"/> and calls <see cref="Set"/>; the
/// window follows at once and the choice is saved in settings.json. <see cref="ThemeChoice.System"/> follows Windows.</summary>
public static class Appearance
{
    public static ThemeChoice Current => App.Settings?.Current.Theme ?? ThemeChoice.System;

    public static void Set(ThemeChoice theme) => App.Settings.Update(s => s with { Theme = theme });

    public static bool ColourBlindFriendly => App.Settings?.Current.ColourBlindFriendly ?? false;

    public static void SetColourBlindFriendly(bool on) => App.Settings.Update(s => s with { ColourBlindFriendly = on });

    /// <summary>The words for each choice, in menu order.</summary>
    public static IReadOnlyList<(ThemeChoice Choice, string Label)> Choices { get; } =
    [
        (ThemeChoice.System, "Use the Windows setting"),
        (ThemeChoice.Light, "Light"),
        (ThemeChoice.Dark, "Dark"),
    ];
}
