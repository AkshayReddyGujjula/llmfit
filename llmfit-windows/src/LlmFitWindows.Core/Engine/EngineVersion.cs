using System.Globalization;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Core.Engine;

/// <summary>A dotted llmfit version such as 1.1.22. Compared numerically, part by part. A suffix such as
/// <c>-dev</c> or <c>+abc123</c> is kept as text and ignored when comparing.</summary>
public sealed partial record EngineVersion(int Major, int Minor, int Patch, string Suffix) : IComparable<EngineVersion>
{
    /// <summary>Reads the first version number in a line such as <c>llmfit 1.1.22</c>. Null if there is none.</summary>
    public static EngineVersion? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = VersionPattern().Match(text);
        if (!m.Success) return null;
        static int Part(Group g) => g.Success && g.Value.Length > 0
            ? int.Parse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture) : 0;
        try
        {
            return new EngineVersion(Part(m.Groups[1]), Part(m.Groups[2]), Part(m.Groups[3]), m.Groups[4].Value);
        }
        catch (OverflowException)
        {
            return null;
        }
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

    [GeneratedRegex(@"(\d+)\.(\d+)(?:\.(\d+))?([-+][0-9A-Za-z.\-+]*)?")]
    private static partial Regex VersionPattern();
}
