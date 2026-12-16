using System.Globalization;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>
/// Parses optional numeric CLI fields against llmfit's clap types without rounding or clamping.
/// Blank text returns null so llmfit keeps its own default.
/// </summary>
public static class CliNumber
{
    /// <summary>Parses an unsigned integer in [<paramref name="min"/>, <paramref name="max"/>] (e.g. u16, u32, usize).
    /// Blank text returns true with <paramref name="value"/> null.</summary>
    public static bool TryParseUnsigned(string? text, ulong min, ulong max, out ulong? value, out string? error, string label)
    {
        value = null;
        error = null;
        var s = text?.Trim() ?? "";
        if (s.Length == 0) return true;
        if (s[0] == '-' || s.Any(c => c != '+' && !char.IsAsciiDigit(c))
            || !ulong.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
            || parsed < min || parsed > max)
        {
            error = $"{label} must be a whole number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}.";
            return false;
        }
        value = parsed;
        return true;
    }

    /// <summary>Parses a signed 32-bit integer (Rust <c>i32</c>). Blank text returns true with <paramref name="value"/> null.</summary>
    public static bool TryParseInt32(string? text, out int? value, out string? error, string label)
    {
        value = null;
        error = null;
        var s = text?.Trim() ?? "";
        if (s.Length == 0) return true;
        if (s.Any(c => c != '+' && c != '-' && !char.IsAsciiDigit(c))
            || !int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
        {
            error = $"{label} must be a whole number from {int.MinValue.ToString(CultureInfo.InvariantCulture)} to {int.MaxValue.ToString(CultureInfo.InvariantCulture)}.";
            return false;
        }
        value = parsed;
        return true;
    }

    /// <summary>Reads a number typed with a point, or with the decimal comma of the user's Windows language.</summary>
    public static bool TryReadDouble(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    /// <summary>Parses a finite floating-point number (Rust <c>f64</c>). Blank text returns true with <paramref name="value"/> null.</summary>
    public static bool TryParseDouble(string? text, out double? value, out string? error, string label)
    {
        value = null;
        error = null;
        var s = text?.Trim() ?? "";
        if (s.Length == 0) return true;
        if (!TryReadDouble(s, out var parsed) || !double.IsFinite(parsed))
        {
            error = $"{label} must be a valid number.";
            return false;
        }
        value = parsed;
        return true;
    }

    /// <summary>Sets or replaces <c>--flag=rawValue</c> on an existing invocation without touching <see cref="LlmFitCommands"/>.</summary>
    internal static LlmFitInvocation WithFlag(LlmFitInvocation invocation, string flag, string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return invocation;
        var prefix = flag + "=";
        var flags = invocation.Flags.ToList();
        var idx = flags.FindIndex(a => a.StartsWith(prefix, StringComparison.Ordinal));
        var arg = prefix + rawValue.Trim();
        if (idx < 0) flags.Add(arg);
        else flags[idx] = arg;
        return invocation with { Flags = flags };
    }
}
