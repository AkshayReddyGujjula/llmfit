namespace LlmFitWindows.Core;

/// <summary>
/// Every page of the app. The side menu, the routes, the feature inventory test and the UI walk all use these
/// names, so a page has one name everywhere.
/// </summary>
public enum AppPage
{
    /// <summary>Home: llmfit's model fit table with its search, filters, sorting and top picks.</summary>
    Models,

    /// <summary>One model: llmfit <c>info</c>. Reached from Models and Compare, not from the side menu.</summary>
    ModelDetail,

    /// <summary>llmfit <c>diff</c>.</summary>
    Compare,

    /// <summary>llmfit <c>plan</c>, <c>concurrency</c>, <c>storage</c> and the hardware what-if flags.</summary>
    Plan,

    /// <summary>llmfit <c>system</c>, <c>hardware</c> and <c>doctor</c>.</summary>
    ThisPc,

    /// <summary>llmfit <c>hf-search</c>, <c>download</c>, provider pulls and <c>run</c>.</summary>
    GetModels,

    /// <summary>llmfit <c>bench</c> and its saved local results.</summary>
    Benchmark,

    /// <summary>llmfit <c>update</c>, the catalogue date, engine and app versions.</summary>
    Updates,

    /// <summary>Opens the app's own page (<see cref="ProductInfo.HelpUrl"/>) in the browser.</summary>
    Help,

    /// <summary>Versions, llmfit's licence and credit, third-party notices.</summary>
    About,

    /// <summary>Only llmfit options that exist, plus the light/dark theme.</summary>
    Settings,
}
