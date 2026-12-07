using System.Text.Json;
using LlmFitWindows.Core;

namespace LlmFitWindows.App.Snapshots;

/// <summary>One UI walk state: a JSON file in llmfit-windows\tests\ui-states\ (copied beside the exe as ui-states\ in
/// the build output only, never published). The file names the page to open and carries the page's own made-up data,
/// so a page can be drawn in that state without running llmfit.
/// <code>
/// {
///   "name": "models-nothing-fits",          // the file name without .json
///   "page": "Models",                        // an AppPage name
///   "parameter": null,                       // optional route parameter (for ModelDetail: the model name)
///   "description": "One line: what this state shows.",
///   "data": { ... }                          // optional; read by the page with AppPageBase.StateData
/// }
/// </code>
/// Every file in the folder is walked at four sizes in light and dark. Add a state by adding a file; nothing else.</summary>
public sealed class UiState
{
    public required string Name { get; init; }
    public required AppPage Page { get; init; }
    public string? Parameter { get; init; }
    public string? Description { get; init; }

    /// <summary>The page's own data, or null.</summary>
    public JsonElement? Data { get; init; }

    /// <summary>The route the walk opens for this state.</summary>
    public string Route => Parameter is null ? Navigation.Routes.KeyFor(Page) : $"{Navigation.Routes.KeyFor(Page)}:{Parameter}";

    /// <summary>The folder beside the exe that holds the state files (build output only).</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "ui-states");

    /// <summary>The file for a --state value: a name in <see cref="Folder"/>, or a path to a .json file.</summary>
    public static string FileFor(string nameOrPath) =>
        nameOrPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(nameOrPath)
            : Path.Combine(Folder, nameOrPath + ".json");

    /// <summary>Reads and checks one state file. Throws <see cref="InvalidDataException"/> with a plain reason when the
    /// file is missing or wrong, so a snapshot of a broken state fails (exit 2) instead of drawing something else.</summary>
    public static UiState Load(string file)
    {
        if (!File.Exists(file)) throw new InvalidDataException($"No UI state file {file}.");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new InvalidDataException($"UI state file {file} is not valid JSON: {ex.Message}"); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"UI state file {file} is not a JSON object.");
            var name = Path.GetFileNameWithoutExtension(file);
            if (root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() != name)
                throw new InvalidDataException($"UI state file {file}: \"name\" must be \"{name}\" (the file name).");
            if (!root.TryGetProperty("page", out var p) || p.ValueKind != JsonValueKind.String
                || !Enum.TryParse<AppPage>(p.GetString(), ignoreCase: false, out var page) || int.TryParse(p.GetString(), out _))
                throw new InvalidDataException($"UI state file {file}: \"page\" must be an AppPage name ({string.Join(", ", Enum.GetNames<AppPage>())}).");
            if (Navigation.Routes.Find(page) is null)
                throw new InvalidDataException($"UI state file {file}: the {page} entry opens a browser and has no page to draw.");
            string? parameter = null;
            if (root.TryGetProperty("parameter", out var par) && par.ValueKind == JsonValueKind.String) parameter = par.GetString();
            if (Navigation.Routes.For(page, parameter) is null)
                throw new InvalidDataException(Navigation.Routes.Find(page)!.Parameter == Navigation.RouteParameter.Required
                    ? $"UI state file {file}: {page} needs a \"parameter\" (the model name)."
                    : $"UI state file {file}: {page} takes no \"parameter\".");
            string? description = null;
            if (root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String) description = d.GetString();
            JsonElement? data = root.TryGetProperty("data", out var dt) && dt.ValueKind != JsonValueKind.Null ? dt.Clone() : null;
            return new UiState { Name = name, Page = page, Parameter = parameter, Description = description, Data = data };
        }
    }

    /// <summary>Every state file in <paramref name="folder"/>, sorted by name.</summary>
    public static IReadOnlyList<string> Files(string folder) =>
        Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase)]
            : [];
}
