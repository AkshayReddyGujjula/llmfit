using System.Text.Json;

namespace LlmFitWindows.Core.ViewState.About;

/// <summary>
/// Metadata from <c>engine\engine.json</c> written by <c>tools\build-engine.ps1</c>.
/// Unknown fields are ignored; missing fields stay null.
/// </summary>
public sealed record EngineManifest
{
    public string? Version { get; init; }
    public string? Commit { get; init; }
    public string? BaseTag { get; init; }
    public string? BaseCommit { get; init; }
    public IReadOnlyList<string> FixCommits { get; init; } = [];
    public string? Sha256 { get; init; }
    public string? Cargo { get; init; }
    public string? Rustc { get; init; }

    /// <summary>Short 8-character form of <see cref="Commit"/>, or null when unset.</summary>
    public string? ShortCommit => string.IsNullOrWhiteSpace(Commit)
        ? null
        : Commit.Trim().Length <= 8 ? Commit.Trim() : Commit.Trim()[..8];
}

/// <summary>Reads <c>engine\engine.json</c> without throwing on missing or broken files.</summary>
public static class EngineManifestReader
{
    public sealed record ReadResult(EngineManifest? Manifest, string? Path, string? Problem)
    {
        public bool IsFound => Manifest is not null;
    }

    public static ReadResult ReadFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new ReadResult(null, path, $"Engine metadata file was not found at {path}.");
        }

        try
        {
            var json = File.ReadAllText(path);
            var manifest = Parse(json, out var error);
            if (manifest is null)
            {
                return new ReadResult(null, path, $"Engine metadata file could not be read: {error}");
            }
            return new ReadResult(manifest, path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new ReadResult(null, path, $"Engine metadata file could not be read ({ex.Message}).");
        }
    }

    public static EngineManifest? Parse(string json, out string? error)
    {
        error = null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "expected a JSON object.";
                return null;
            }
            return FromElement(doc.RootElement);
        }
        catch (JsonException ex)
        {
            error = ex.Message.Split('\n')[0];
            return null;
        }
    }

    public static EngineManifest FromElement(JsonElement root)
    {
        string? Str(string name) =>
            root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
                ? NullIfBlank(el.GetString())
                : null;

        var fixes = new List<string>();
        if (root.TryGetProperty("fixCommits", out var fc) && fc.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in fc.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && NullIfBlank(item.GetString()) is { } s)
                {
                    fixes.Add(s);
                }
            }
        }

        return new EngineManifest
        {
            Version = Str("version"),
            Commit = Str("commit"),
            BaseTag = Str("baseTag"),
            BaseCommit = Str("baseCommit"),
            FixCommits = fixes,
            Sha256 = Str("sha256"),
            Cargo = Str("cargo"),
            Rustc = Str("rustc"),
        };
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
