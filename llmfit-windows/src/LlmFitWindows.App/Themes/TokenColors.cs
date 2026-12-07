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
        var themeKey = theme == ElementTheme.Dark ? "Dark" : "Light";
        foreach (var dict in Walk(Application.Current.Resources))
        {
            if (dict.ThemeDictionaries.TryGetValue(themeKey, out var td) && td is ResourceDictionary rd
                && rd.TryGetValue(key, out var v) && v is Color c)
                return c;
        }
        throw new KeyNotFoundException($"Colour token {key} ({themeKey}) not found in Tokens.xaml.");
    }

    private static IEnumerable<ResourceDictionary> Walk(ResourceDictionary d)
    {
        yield return d;
        foreach (var m in d.MergedDictionaries)
            foreach (var x in Walk(m)) yield return x;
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

    /// <summary>The words for each choice, in menu order.</summary>
    public static IReadOnlyList<(ThemeChoice Choice, string Label)> Choices { get; } =
    [
        (ThemeChoice.System, "Use the Windows setting"),
        (ThemeChoice.Light, "Light"),
        (ThemeChoice.Dark, "Dark"),
    ];
}
