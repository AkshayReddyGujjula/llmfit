using System.Text.Json;

namespace LlmFitWindows.Core.ViewState.About;

/// <summary>
/// Metadata from <c>engine\engine.json</c> written by <c>tools\fetch-official-engine.ps1</c>.
/// Unknown fields are ignored; missing fields stay null.
/// </summary>
public sealed record EngineManifest
{
    public string? Version { get; init; }
    /// <summary>The release tag, for example "v1.1.24".</summary>
    public string? Tag { get; init; }
    /// <summary>The full commit the release tag points at.</summary>
    public string? Commit { get; init; }
    /// <summary>Where the engine comes from: <see cref="OfficialRelease"/> for llmfit's own release.</summary>
    public string? Source { get; init; }
    public string? AssetUrl { get; init; }
    public string? ArchiveSha256 { get; init; }
    /// <summary>SHA-256 of llmfit.exe.</summary>
    public string? Sha256 { get; init; }
    /// <summary>Who signed llmfit.exe, checked when the engine was fetched.</summary>
    public string? Signer { get; init; }

    public const string OfficialRelease = "official release";
    public bool IsOfficialRelease => string.Equals(Source, OfficialRelease, StringComparison.OrdinalIgnoreCase);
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

        return new EngineManifest
        {
            Version = Str("version"),
            Commit = Str("commit"),
            Tag = Str("tag"),
            Source = Str("source"),
            AssetUrl = Str("assetUrl"),
            ArchiveSha256 = Str("archiveSha256"),
            Sha256 = Str("sha256"),
            Signer = Str("signer"),
        };
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
