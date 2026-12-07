using LlmFitWindows.App.Pages;
using LlmFitWindows.Core;

namespace LlmFitWindows.App.Navigation;

/// <summary>Where a route's menu item sits.</summary>
public enum RouteGroup { Top, Footer, Hidden }

/// <summary>One route: an <see cref="AppPage"/>, its route key, its page class and its menu item (if any).</summary>
/// <param name="Page">The page.</param>
/// <param name="Key">Route key, the page name in lower case (models, modeldetail, thispc, ...).</param>
/// <param name="Title">Menu text and page title.</param>
/// <param name="PageType">The page class (an <see cref="AppPageBase"/>), or null for Help, which opens the browser.</param>
/// <param name="Group">Menu group; Hidden = no menu item (model detail).</param>
/// <param name="Glyph">Segoe Fluent Icons glyph for the menu item.</param>
/// <param name="MenuPage">The menu item to highlight (ModelDetail highlights Models).</param>
/// <param name="NeedsParameter">True when the route needs a parameter after ':' (ModelDetail: the model name).</param>
public sealed record RouteDef(
    AppPage Page, string Key, string Title, Type? PageType, RouteGroup Group, string? Glyph, AppPage MenuPage, bool NeedsParameter);

/// <summary>A resolved route: the definition plus its parameter (the model name for ModelDetail).</summary>
public sealed record RouteArgs(RouteDef Def, string? Parameter)
{
    /// <summary>The full route text, for example "thispc" or "modeldetail:Qwen/Qwen2.5-7B-Instruct".</summary>
    public string Route => Parameter is null ? Def.Key : $"{Def.Key}:{Parameter}";
}

/// <summary>The route registry. The menu, navigation, the snapshot tool and the walk all read it. One entry per
/// <see cref="AppPage"/>; a page lane changes only its own page file, never this list.</summary>
public static class Routes
{
    public const AppPage Start = AppPage.Models;

    public static readonly IReadOnlyList<RouteDef> All =
    [
        new(AppPage.Models, "models", "Models", typeof(ModelsPage), RouteGroup.Top, "", AppPage.Models, false),
        new(AppPage.Compare, "compare", "Compare", typeof(ComparePage), RouteGroup.Top, "", AppPage.Compare, false),
        new(AppPage.Plan, "plan", "Plan", typeof(PlanPage), RouteGroup.Top, "", AppPage.Plan, false),
        new(AppPage.ThisPc, "thispc", "This PC", typeof(ThisPcPage), RouteGroup.Top, "", AppPage.ThisPc, false),
        new(AppPage.GetModels, "getmodels", "Get models", typeof(GetModelsPage), RouteGroup.Top, "", AppPage.GetModels, false),
        new(AppPage.Benchmark, "benchmark", "Benchmark", typeof(BenchmarkPage), RouteGroup.Top, "", AppPage.Benchmark, false),
        new(AppPage.Updates, "updates", "Updates", typeof(UpdatesPage), RouteGroup.Footer, "", AppPage.Updates, false),
        new(AppPage.Help, "help", "Help", null, RouteGroup.Footer, "", AppPage.Help, false),
        new(AppPage.About, "about", "About", typeof(AboutPage), RouteGroup.Footer, "", AppPage.About, false),
        new(AppPage.Settings, "settings", "Settings", typeof(SettingsPage), RouteGroup.Footer, "", AppPage.Settings, false),
        // Not in the menu: opened from Models and Compare with a model name.
        new(AppPage.ModelDetail, "modeldetail", "Model", typeof(ModelDetailPage), RouteGroup.Hidden, null, AppPage.Models, true),
    ];

    /// <summary>The menu, in order, for one group.</summary>
    public static IEnumerable<RouteDef> InGroup(RouteGroup g) => All.Where(r => r.Group == g);

    /// <summary>The route for a page that has a page class (null for Help).</summary>
    public static RouteDef? Find(AppPage page) => All.FirstOrDefault(r => r.Page == page && r.PageType is not null);

    public static RouteDef? Find(string key) =>
        All.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));

    public static string KeyFor(AppPage page) => All.First(r => r.Page == page).Key;

    /// <summary>Parses "thispc" or "modeldetail:&lt;model name&gt;". Only the first ':' splits, so a model name may contain
    /// ':' and '/'. False for an unknown route, for Help (no page), or a missing or unwanted parameter.</summary>
    public static bool TryParse(string? route, out RouteArgs? args)
    {
        args = null;
        if (string.IsNullOrWhiteSpace(route)) return false;
        var text = route.Trim();
        var colon = text.IndexOf(':');
        var key = colon < 0 ? text : text[..colon];
        var parameter = colon < 0 ? null : text[(colon + 1)..];
        var def = Find(key);
        if (def?.PageType is null) return false;
        if (def.NeedsParameter != !string.IsNullOrEmpty(parameter)) return false;
        args = new RouteArgs(def, def.NeedsParameter ? parameter : null);
        return true;
    }

    /// <summary>The route for <paramref name="page"/> with an optional parameter. Null when it does not fit (Help, a
    /// missing model name).</summary>
    public static RouteArgs? For(AppPage page, string? parameter = null) =>
        Find(page) is { } def && def.NeedsParameter == !string.IsNullOrEmpty(parameter)
            ? new RouteArgs(def, def.NeedsParameter ? parameter : null)
            : null;
}
