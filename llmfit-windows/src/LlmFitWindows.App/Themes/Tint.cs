using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Themes;

/// <summary>Gives an element made in code a brush from Tokens.xaml that follows the theme chosen in the app's Settings,
/// as {ThemeResource} does in XAML. A plain Application.Current.Resources lookup follows the Windows theme instead, so it
/// is wrong as soon as the user picks the other theme in Settings. Set it again with another name to change the colour.</summary>
public static class Tint
{
    private static readonly DependencyProperty BackgroundKey = Register("BackgroundKey");
    private static readonly DependencyProperty BorderKey = Register("BorderKey");
    private static readonly DependencyProperty ForegroundKey = Register("ForegroundKey");
    private static readonly DependencyProperty WatchedKey = Register("Watched");

    /// <summary>The theme the window shows now, for elements that are not in the window yet.</summary>
    public static ElementTheme WindowTheme { get; set; } = ElementTheme.Default;

    public static Border Fill(this Border e, string brush) => Set(e, BackgroundKey, brush);
    public static Border Stroke(this Border e, string brush) => Set(e, BorderKey, brush);
    public static Grid Fill(this Grid e, string brush) => Set(e, BackgroundKey, brush);
    public static TextBlock Ink(this TextBlock e, string brush) => Set(e, ForegroundKey, brush);
    public static FontIcon Ink(this FontIcon e, string brush) => Set(e, ForegroundKey, brush);

    /// <summary>Adds <paramref name="run"/> to the text in its own colour.</summary>
    public static void AddRun(this TextBlock owner, Run run, string brush)
    {
        run.SetValue(ForegroundKey, brush);
        owner.Inlines.Add(run);
        Watch(owner);
        Paint(owner, owner.IsLoaded ? owner.ActualTheme : WindowTheme);
    }

    private static DependencyProperty Register(string name) =>
        DependencyProperty.RegisterAttached(name, typeof(string), typeof(Tint), new PropertyMetadata(null));

    private static T Set<T>(T e, DependencyProperty key, string brush) where T : FrameworkElement
    {
        e.SetValue(key, brush);
        Watch(e);
        Paint(e, e.IsLoaded ? e.ActualTheme : WindowTheme);
        return e;
    }

    private static void Watch(FrameworkElement e)
    {
        if (e.GetValue(WatchedKey) is string) return;
        e.SetValue(WatchedKey, "yes");
        e.ActualThemeChanged += (s, _) => Paint(s, s.ActualTheme);
        e.Loaded += (s, _) => { if (s is FrameworkElement f) Paint(f, f.ActualTheme); };
    }

    private static void Paint(FrameworkElement e, ElementTheme theme)
    {
        if (e.GetValue(BackgroundKey) is string back)
            e.SetValue(e is Border ? Border.BackgroundProperty : Panel.BackgroundProperty, Find(back, theme));
        if (e.GetValue(BorderKey) is string border) e.SetValue(Border.BorderBrushProperty, Find(border, theme));
        if (e.GetValue(ForegroundKey) is string ink)
            e.SetValue(e is TextBlock ? TextBlock.ForegroundProperty : IconElement.ForegroundProperty, Find(ink, theme));
        if (e is TextBlock text)
            foreach (var run in text.Inlines)
                if (run.GetValue(ForegroundKey) is string runInk) run.Foreground = Find(runInk, theme);
    }

    /// <summary>The brush "XBrush" is made from the theme's own colour "XColor": a brush read from the list of the other
    /// theme comes back with the Windows theme's colour in it. A Windows contrast theme, or no known theme yet: the brush
    /// Windows' own theme gives.</summary>
    private static Brush Find(string key, ElementTheme theme) =>
        theme == ElementTheme.Default || TokenColors.IsHighContrast
            ? (Brush)Application.Current.Resources[key]
            : Own(key, theme);

    /// <summary>One brush for each name and theme, so that <see cref="Recolour"/> reaches what is already on the screen.</summary>
    private static readonly Dictionary<(string Key, ElementTheme Theme), SolidColorBrush> s_own = [];

    private static SolidColorBrush Own(string key, ElementTheme theme)
    {
        if (!s_own.TryGetValue((key, theme), out var brush))
            s_own[(key, theme)] = brush = new SolidColorBrush(TokenColors.Get(ColorName(key), theme));
        return brush;
    }

    private static string ColorName(string brushKey) => brushKey[..^"Brush".Length] + "Color";

    /// <summary>Reads every colour again (the colour-blind friendly switch was used).</summary>
    internal static void Recolour()
    {
        foreach (var ((key, theme), brush) in s_own) brush.Color = TokenColors.Get(ColorName(key), theme);
    }
}
