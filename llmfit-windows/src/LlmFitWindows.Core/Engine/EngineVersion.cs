using System.Globalization;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Core.Engine;

/// <summary>A dotted llmfit version such as 1.1.22. Compared numerically, part by part. A suffix such as
/// <c>-dev</c> or <c>+abc123</c> is kept as text and ignored when comparing.</summary>
public sealed partial record EngineVersion(int Major, int Minor, int Patch, string Suffix) : IComparable<EngineVersion>
{
    /// <summary>Reads a version written as <c>1.1.22</c> or as llmfit prints it, <c>llmfit 1.1.22</c> (a suffix
    /// such as <c>-dev</c> is allowed). The whole trimmed text must be that; only ASCII digits count. Null otherwise.</summary>
    public static EngineVersion? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = VersionPattern().Match(text.Trim());
        return m.Success ? FromMatch(m) : null;
    }

    /// <summary>Reads llmfit's <c>--version</c> output: the first line that is exactly <c>llmfit X.Y.Z</c> (with an
    /// optional suffix). Any other text, such as a helper printing "diagnostic 9.9.9", is not a version.</summary>
    public static EngineVersion? TryParseEngineOutput(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            var m = EngineLinePattern().Match(line.Trim());
            if (m.Success) return FromMatch(m);
        }
        return null;
    }

    private static EngineVersion? FromMatch(Match m)
    {
        static bool Part(Group g, out int value)
        {
            value = 0;
            return !g.Success || int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }
        return Part(m.Groups[1], out var major) && Part(m.Groups[2], out var minor) && Part(m.Groups[3], out var patch)
            ? new EngineVersion(major, minor, patch, m.Groups[4].Value)
            : null;
    }
    public int CompareTo(EngineVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        return c;
    }

    public static bool operator <(EngineVersion a, EngineVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(EngineVersion a, EngineVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(EngineVersion a, EngineVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(EngineVersion a, EngineVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}{Suffix}";

    [GeneratedRegex(@"^(?:llmfit[ \t]+)?v?([0-9]{1,9})\.([0-9]{1,9})(?:\.([0-9]{1,9}))?([-+][0-9A-Za-z.\-+]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^llmfit[ \t]+v?([0-9]{1,9})\.([0-9]{1,9})(?:\.([0-9]{1,9}))?([-+][0-9A-Za-z.\-+]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex EngineLinePattern();
}
