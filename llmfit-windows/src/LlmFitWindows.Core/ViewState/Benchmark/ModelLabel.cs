namespace LlmFitWindows.Core.ViewState.Benchmark;

/// <summary>
/// The model name a benchmark result shows. A llama.cpp server may name its model by the full path of the file, which
/// is long and holds the Windows user name, so a local path shows as its file name. Every other name stays as it is.
/// </summary>
public static class ModelLabel
{
    public static string? Short(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        var m = model.Trim();
        var local = m is [_, ':', '\\' or '/', ..] || m.StartsWith('\\') || m.StartsWith('/') || m.Contains('\\');
        if (!local) return m;
        var name = m[(m.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length == 0 ? m : name;
    }
}
