namespace LlmFitWindows.Core.ViewState.Benchmark;

/// <summary>
/// Turns the server address typed on Benchmark into the base URL llmfit takes in <c>--url</c>: trailing slashes
/// and one last <c>/v1</c> come off, and a missing scheme becomes <c>http://</c>.
/// </summary>
public static class BenchmarkAddress
{
    public const string Refusal =
        "Server address: enter a host and port, like localhost:1234 or http://192.168.1.5:8080.";

    /// <summary>The cleaned base URL, or null when the text is blank. Throws <see cref="FormatException"/> with
    /// <see cref="Refusal"/> when the text cannot be an address.</summary>
    public static string? Clean(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return null;
        var text = typed.Trim();
        if (text.Any(char.IsWhiteSpace)) throw new FormatException(Refusal);

        string scheme, rest;
        var sep = text.IndexOf("://", StringComparison.Ordinal);
        if (sep >= 0)
        {
            scheme = text[..sep].ToLowerInvariant();
            rest = text[(sep + 3)..];
            if (scheme is not ("http" or "https")) throw new FormatException(Refusal);
        }
        else
        {
            scheme = "http";
            rest = text;
        }

        if (rest.Length == 0 || rest.Contains('?') || rest.Contains('#')) throw new FormatException(Refusal);
        // Without a scheme the user types host:port, as server docs give it.
        if (sep < 0 && !HasExplicitPort(rest)) throw new FormatException(Refusal);

        rest = rest.TrimEnd('/');
        if (rest.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) rest = rest[..^3];
        if (rest.Length == 0) throw new FormatException(Refusal);

        var cleaned = scheme + "://" + rest;
        if (!Uri.TryCreate(cleaned, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new FormatException(Refusal);
        return cleaned;
    }

    private static bool HasExplicitPort(string rest)
    {
        var authority = rest.Split('/', 2)[0];
        if (authority.StartsWith('['))
        {
            var end = authority.IndexOf(']');
            return end > 0 && end + 1 < authority.Length && authority[end + 1] == ':';
        }
        var colon = authority.LastIndexOf(':');
        return colon > 0 && colon < authority.Length - 1;
    }
}
