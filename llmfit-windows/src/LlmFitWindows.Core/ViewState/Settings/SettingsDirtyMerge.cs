namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>
/// Preserves unsaved edits in Settings input boxes when another setting (such as App theme or another group)
/// is saved. An input keeps the user's current text if it differs from the previously applied saved value AND
/// the stored value for that specific field did not change.
/// </summary>
public static class SettingsDirtyMerge
{
    public static string MergeField(string currentBoxText, string? previousSaved, string? nextSaved)
    {
        var prev = previousSaved ?? "";
        var next = nextSaved ?? "";
        var box = currentBoxText ?? "";

        // If the stored value for this field itself changed (saved, cleared or reset), show the new stored value.
        if (!string.Equals(prev, next, StringComparison.Ordinal))
        {
            return next;
        }

        // Otherwise, if the user has unsaved edits in this box, keep them untouched.
        return !string.Equals(box, prev, StringComparison.Ordinal) ? box : next;
    }

    public static EngineOptions MergeAll(EngineOptions currentBoxes, EngineOptions previousSaved, EngineOptions nextSaved) => new()
    {
        Version = nextSaved.Version,
        LlamaCppPath = MergeField(currentBoxes.LlamaCppPath ?? "", previousSaved.LlamaCppPath, nextSaved.LlamaCppPath),
        LlamaServerHost = MergeField(currentBoxes.LlamaServerHost ?? "", previousSaved.LlamaServerHost, nextSaved.LlamaServerHost),
        LlamaServerPort = MergeField(currentBoxes.LlamaServerPort ?? "", previousSaved.LlamaServerPort, nextSaved.LlamaServerPort),
        CustomModelsPath = MergeField(currentBoxes.CustomModelsPath ?? "", previousSaved.CustomModelsPath, nextSaved.CustomModelsPath),
        OllamaHost = MergeField(currentBoxes.OllamaHost ?? "", previousSaved.OllamaHost, nextSaved.OllamaHost),
        LmStudioHost = MergeField(currentBoxes.LmStudioHost ?? "", previousSaved.LmStudioHost, nextSaved.LmStudioHost),
        LmStudioApiKey = MergeField(currentBoxes.LmStudioApiKey ?? "", previousSaved.LmStudioApiKey, nextSaved.LmStudioApiKey),
        DockerModelRunnerHost = MergeField(currentBoxes.DockerModelRunnerHost ?? "", previousSaved.DockerModelRunnerHost, nextSaved.DockerModelRunnerHost),
        VllmHost = MergeField(currentBoxes.VllmHost ?? "", previousSaved.VllmHost, nextSaved.VllmHost),
        VllmPort = MergeField(currentBoxes.VllmPort ?? "", previousSaved.VllmPort, nextSaved.VllmPort),
        MlxLmHost = MergeField(currentBoxes.MlxLmHost ?? "", previousSaved.MlxLmHost, nextSaved.MlxLmHost),
        RamaLamaHost = MergeField(currentBoxes.RamaLamaHost ?? "", previousSaved.RamaLamaHost, nextSaved.RamaLamaHost),
        FerrumHost = MergeField(currentBoxes.FerrumHost ?? "", previousSaved.FerrumHost, nextSaved.FerrumHost),
    };
}
