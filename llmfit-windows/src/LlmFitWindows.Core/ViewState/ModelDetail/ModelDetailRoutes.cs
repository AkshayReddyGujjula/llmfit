namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>
/// The route text Model detail sends when it opens another page for the shown model. The app's route registry
/// (<c>Routes</c>: "plan" with an optional model parameter) parses it with the first ':' as the split, so a model
/// name may itself contain ':' and '/'. Kept here so the text can be tested without loading the WinUI assembly.
/// </summary>
public static class ModelDetailRoutes
{
    /// <summary>Plan for one model: <c>plan:&lt;model name&gt;</c> (Plan page route parameter).</summary>
    public static string Plan(string modelName) => "plan:" + modelName.Trim();
}
