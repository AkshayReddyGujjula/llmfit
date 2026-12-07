using LlmFitWindows.App.Pages;
using LlmFitWindows.Core;

namespace LlmFitWindows.App.Navigation;

/// <summary>Where a route's menu item sits.</summary>
public enum RouteGroup { Top, Footer, Hidden }

/// <summary>Whether a route takes a parameter after ':'. None: never. Optional: accepted when given (Get models,
/// Compare, Plan and Benchmark, opened with a model name from Model detail). Required: must be given (Model detail).</summary>
public enum RouteParameter { None, Optional, Required }

/// <summary>One route: an <see cref="AppPage"/>, its route key, its page class and its menu item (if any).</summary>
/// <param name="Page">The page.</param>
/// <param name="Key">Route key, the page name in lower case (models, modeldetail, thispc, ...).</param>
/// <param name="Title">Menu text and page title.</param>
/// <param name="PageType">The page class (an <see cref="AppPageBase"/>), or null for Help, which opens the browser.</param>
/// <param name="Group">Menu group; Hidden = no menu item (model detail).</param>
/// <param name="Glyph">Segoe Fluent Icons glyph for the menu item.</param>
/// <param name="MenuPage">The menu item to highlight (ModelDetail highlights Models).</param>
/// <param name="Parameter">Whether the route takes a parameter after ':' (ModelDetail: the model name, required).</param>
public sealed record RouteDef(
    AppPage Page, string Key, string Title, Type? PageType, RouteGroup Group, string? Glyph, AppPage MenuPage, RouteParameter Parameter)
{
    /// <summary>True when <paramref name="parameter"/> fits this route. White space around it is ignored, and a
    /// parameter that is only white space counts as none (see <see cref="Routes.Clean"/>).</summary>
    public bool Accepts(string? parameter) => Parameter switch
    {
        RouteParameter.None => Routes.Clean(parameter) is null,
        RouteParameter.Required => Routes.Clean(parameter) is not null,
        _ => true,
    };
}

/// <summary>A resolved route: the definition plus its parameter (a model name, or null when none was given). The
/// parameter is one opaque string: a page that takes two model names (Compare) chooses how to join them.</summary>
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
        new(AppPage.Models, "models", "Models", typeof(ModelsPage), RouteGroup.Top, "", AppPage.Models, RouteParameter.None),
        new(AppPage.Compare, "compare", "Compare", typeof(ComparePage), RouteGroup.Top, "", AppPage.Compare, RouteParameter.Optional),
        new(AppPage.Plan, "plan", "Plan", typeof(PlanPage), RouteGroup.Top, "", AppPage.Plan, RouteParameter.Optional),
        new(AppPage.ThisPc, "thispc", "This PC", typeof(ThisPcPage), RouteGroup.Top, "", AppPage.ThisPc, RouteParameter.None),
        new(AppPage.GetModels, "getmodels", "Get models", typeof(GetModelsPage), RouteGroup.Top, "", AppPage.GetModels, RouteParameter.Optional),
        new(AppPage.Benchmark, "benchmark", "Benchmark", typeof(BenchmarkPage), RouteGroup.Top, "", AppPage.Benchmark, RouteParameter.Optional),
        new(AppPage.Updates, "updates", "Updates", typeof(UpdatesPage), RouteGroup.Footer, "", AppPage.Updates, RouteParameter.None),
        new(AppPage.Help, "help", "Help", null, RouteGroup.Footer, "", AppPage.Help, RouteParameter.None),
        new(AppPage.About, "about", "About", typeof(AboutPage), RouteGroup.Footer, "", AppPage.About, RouteParameter.None),
        new(AppPage.Settings, "settings", "Settings", typeof(SettingsPage), RouteGroup.Footer, "", AppPage.Settings, RouteParameter.None),
        // Not in the menu: opened from Models and Compare with a model name.
        new(AppPage.ModelDetail, "modeldetail", "Model", typeof(ModelDetailPage), RouteGroup.Hidden, null, AppPage.Models, RouteParameter.Required),
    ];

    /// <summary>The menu, in order, for one group.</summary>
    public static IEnumerable<RouteDef> InGroup(RouteGroup g) => All.Where(r => r.Group == g);

    /// <summary>The route for a page that has a page class (null for Help).</summary>
    public static RouteDef? Find(AppPage page) => All.FirstOrDefault(r => r.Page == page && r.PageType is not null);

    public static RouteDef? Find(string key) =>
        All.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));

    public static string KeyFor(AppPage page) => All.First(r => r.Page == page).Key;

    /// <summary>Parses "thispc", "getmodels:&lt;model name&gt;" or "modeldetail:&lt;model name&gt;". Only the first ':' splits,
    /// so a model name may contain ':' and '/'. False for an unknown route, for Help (no page), or a parameter the route
    /// does not accept (see <see cref="RouteParameter"/>). An empty parameter ("getmodels:") counts as none.</summary>
    public static bool TryParse(string? route, out RouteArgs? args)
    {
        args = null;
        if (string.IsNullOrWhiteSpace(route)) return false;
        var text = route.Trim();
        var colon = text.IndexOf(':');
        var key = colon < 0 ? text : text[..colon];
        var parameter = colon < 0 ? null : text[(colon + 1)..];
        var def = Find(key.Trim());
        if (def?.PageType is null) return false;
        if (!def.Accepts(parameter)) return false;
        args = new RouteArgs(def, Clean(parameter));
        return true;
    }

    /// <summary>A route parameter without white space around it; null when it is null, empty or only white space.</summary>
    public static string? Clean(string? parameter) => string.IsNullOrWhiteSpace(parameter) ? null : parameter.Trim();

    /// <summary>The route for <paramref name="page"/> with an optional parameter. Null when it does not fit (Help, a
    /// missing model name for ModelDetail, a parameter for a page that takes none).</summary>
    public static RouteArgs? For(AppPage page, string? parameter = null) =>
        Find(page) is { } def && def.Accepts(parameter)
            ? new RouteArgs(def, Clean(parameter))
            : null;

    /// <summary>Checks the parameter rules end to end (<see cref="For"/> and <see cref="TryParse"/>). The walk runs it
    /// on every start and fails on any problem, since the test project cannot load this WinUI assembly.</summary>
    public static IReadOnlyList<string> SelfCheck()
    {
        var problems = new List<string>();
        const string model = "meta-llama/Llama-3.1-8B-Instruct:Q4_K_M";
        void Expect(bool ok, string what) { if (!ok) problems.Add(what); }
        foreach (var page in new[] { AppPage.GetModels, AppPage.Compare, AppPage.Plan, AppPage.Benchmark })
        {
            Expect(For(page)?.Parameter is null && For(page) is not null, $"{page} must open with no parameter");
            Expect(For(page, model)?.Parameter == model, $"{page} must accept a model name");
            Expect(TryParse($"{KeyFor(page)}:{model}", out var a) && a?.Def.Page == page && a.Parameter == model,
                $"route \"{KeyFor(page)}:<model>\" must parse with the model name (split on the first ':')");
            Expect(TryParse(KeyFor(page), out var b) && b?.Parameter is null, $"route \"{KeyFor(page)}\" must parse");
        }
        Expect(For(AppPage.ModelDetail) is null, "ModelDetail must refuse a missing model name");
        Expect(!TryParse("modeldetail", out _) && !TryParse("modeldetail:", out _), "route \"modeldetail\" must need a model name");
        Expect(For(AppPage.ModelDetail, model)?.Parameter == model, "ModelDetail must accept a model name");
        Expect(For(AppPage.ModelDetail, "   ") is null && !TryParse("modeldetail:   ", out _), "ModelDetail must refuse a parameter that is only white space");
        Expect(For(AppPage.ModelDetail, "  " + model + " ")?.Parameter == model, "a parameter must be trimmed");
        Expect(TryParse("modeldetail:  " + model, out var trimmed) && trimmed?.Parameter == model, "a parsed parameter must be trimmed");
        Expect(For(AppPage.GetModels, "  ")?.Parameter is null, "an optional parameter of white space counts as none");
        Expect(For(AppPage.ThisPc, " ") is not null, "white space is no parameter, so a page that takes none still opens");
        foreach (var page in new[] { AppPage.Models, AppPage.ThisPc, AppPage.Updates, AppPage.About, AppPage.Settings })
            Expect(For(page, model) is null && !TryParse($"{KeyFor(page)}:{model}", out _), $"{page} must refuse a parameter");
        Expect(For(AppPage.Help) is null && !TryParse("help", out _), "Help has no page route");
        foreach (var r in All)
            Expect(r.Parameter == (r.Page switch
            {
                AppPage.ModelDetail => RouteParameter.Required,
                AppPage.GetModels or AppPage.Compare or AppPage.Plan or AppPage.Benchmark => RouteParameter.Optional,
                _ => RouteParameter.None,
            }), $"{r.Page} has the wrong parameter rule ({r.Parameter})");
        return problems;
    }
}
