using System.Globalization;
using System.Numerics;
using System.Text;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Compare;

/// <summary>
/// llmfit's own text rules for the Compare and Plan pages. <c>diff</c>, <c>plan</c>, <c>concurrency</c> and
/// <c>storage</c> print unrounded floats in their JSON; llmfit's terminal output rounds the same values. These
/// helpers give exactly the text llmfit prints for a value, with the source line of each rule. They never make a
/// new number: every input is a value llmfit printed.
/// <para>Rust's <c>{:.N}</c> rounds the exact binary value and breaks exact ties to even (1.125 gives "1.12",
/// 0.25 gives "0.2"), which .NET's "F" format does not do, so <see cref="Fixed(double, int)"/> works on the exact
/// decimal expansion of the double.</para>
/// </summary>
public static class LlmFitCliFormat
{
    /// <summary>GpuBackend::label in llmfit-core/src/hardware.rs.</summary>
    public static string Backend(string? backend) => backend switch
    {
        "Cuda" => "CUDA",
        "Rocm" => "ROCm",
        "Sycl" => "SYCL",
        "CpuArm" => "CPU (ARM)",
        "CpuX86" => "CPU (x86)",
        "Ascend" => "NPU (Ascend)",
        _ => string.IsNullOrWhiteSpace(backend) ? LlmNumber.Missing : backend,
    };

    /// <summary>Rust's <c>format!("{:.N}", v)</c>.</summary>
    public static string Fixed(double v, int decimals)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        if (double.IsNaN(v)) return "NaN";
        if (double.IsInfinity(v)) return v > 0 ? "inf" : "-inf";
        var negative = double.IsNegative(v);
        var digits = ExactRounded(Math.Abs(v), decimals);
        var sb = new StringBuilder();
        if (negative) sb.Append('-');
        if (decimals == 0)
        {
            sb.Append(digits);
            return sb.ToString();
        }
        var text = digits.PadLeft(decimals + 1, '0');
        sb.Append(text, 0, text.Length - decimals).Append('.').Append(text, text.Length - decimals, decimals);
        return sb.ToString();
    }

    /// <summary>Rust's <c>format!("{:+.N}", v)</c>: always signed.</summary>
    public static string Signed(double v, int decimals)
    {
        var s = Fixed(v, decimals);
        return s.StartsWith('-') ? s : "+" + s;
    }

    /// <summary><see cref="Fixed(double, int)"/> for a value llmfit printed, or "-" when it printed none.</summary>
    public static string Fixed(LlmNumber? n, int decimals) => n is { } v ? Fixed(v.Value, decimals) : LlmNumber.Missing;

    /// <summary><c>display.rs:484-489</c> <c>format_with_delta</c>: the value, then " (+x.x)" when the difference from
    /// the first model (M1) is 0.05 or more. The difference is between two values llmfit printed.</summary>
    public static string WithDelta(string value, double delta) =>
        Math.Abs(delta) < 0.05 ? value : $"{value} ({Signed(delta, 1)})";

    /// <summary>The " (+x.x)" part of <see cref="WithDelta"/> alone, or null when llmfit prints none.</summary>
    public static string? DeltaText(double delta) => Math.Abs(delta) < 0.05 ? null : $"({Signed(delta, 1)})";

    /// <summary><c>main.rs:3331-3337</c> <c>fmt_context_short</c>: "4k" when divisible by 1024, else the number.</summary>
    public static string ContextShort(long tokens) =>
        tokens % 1024 == 0 ? (tokens / 1024).ToString(CultureInfo.InvariantCulture) + "k" : tokens.ToString(CultureInfo.InvariantCulture);

    /// <summary><see cref="ContextShort(long)"/> for a value llmfit printed.</summary>
    public static string ContextShort(LlmNumber? n) =>
        n?.AsLong is long t ? ContextShort(t) : LlmNumber.Show(n);

    /// <summary><c>main.rs:3343-3349</c> <c>fmt_gb_per_session</c>: GB at two decimals from 0.01 GB, MiB below.</summary>
    public static string GbPerSession(double gb) =>
        gb >= 0.01 ? $"{Fixed(gb, 2)} GB" : $"{Fixed(gb * 1024.0, 1)} MiB";

    /// <summary><c>serve_shared.rs:212-218</c> <c>round1</c>/<c>round2</c> as llmfit's <c>fit --json</c> prints them
    /// (serde's shortest form, "84.0" for a whole number). Used for <c>diff</c> fields that the diff text does not
    /// print but <c>fit</c> rounds this way (<c>serve_shared.rs:60-77, 118-123</c>).</summary>
    public static string Rounded(double v, int decimals)
    {
        if (!double.IsFinite(v)) return LlmNumber.Missing;
        var scale = decimals == 1 ? 10.0 : decimals == 2 ? 100.0 : Math.Pow(10, decimals);
        var scaled = v * scale;
        if (!double.IsFinite(scaled)) return LlmNumber.Missing;
        var r = Math.Round(scaled, MidpointRounding.AwayFromZero) / scale;
        var s = r.ToString("R", CultureInfo.InvariantCulture);
        if (s.Contains('E', StringComparison.Ordinal) || s.Contains('.', StringComparison.Ordinal)) return s;
        return s + ".0";
    }

    /// <summary><see cref="Rounded(double, int)"/> for a value llmfit printed, or "-".</summary>
    public static string Rounded(LlmNumber? n, int decimals) => n is { } v ? Rounded(v.Value, decimals) : LlmNumber.Missing;

    /// <summary>llmfit's runtime label (<c>fit.rs:147-157</c>) for any spelling, including the Rust variant
    /// "BitNet" that diff and storage print and <see cref="LlmFitTerms.ParseRuntime"/> does not read yet.</summary>
    public static string Runtime(string? s) =>
        string.Equals(s?.Trim(), "BitNet", StringComparison.OrdinalIgnoreCase) ? LlmFitTerms.Display(Wire.Runtime.BitnetCpp) : LlmFitTerms.ShowRuntime(s);

    /// <summary>A whole number llmfit printed (cores, counts, tokens), or "-".</summary>
    public static string Whole(LlmNumber? n) => LlmNumber.Show(n);

    /// <summary>The digits of round(v * 10^decimals), rounding the exact binary value with ties to even.</summary>
    private static string ExactRounded(double v, int decimals)
    {
        if (v == 0) return "0";
        var bits = BitConverter.DoubleToInt64Bits(v);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0) exponent = 1; else mantissa |= 1L << 52;
        exponent -= 1075; // v = mantissa * 2^exponent

        // v * 10^d = mantissa * 2^exponent * 10^d = num / den.
        var num = new BigInteger(mantissa) * BigInteger.Pow(10, decimals);
        var den = BigInteger.One;
        if (exponent >= 0) num <<= exponent; else den <<= -exponent;

        var q = BigInteger.DivRem(num, den, out var rem);
        var twice = rem * 2;
        var cmp = twice.CompareTo(den);
        if (cmp > 0 || (cmp == 0 && !q.IsEven)) q += 1;
        return q.ToString(CultureInfo.InvariantCulture);
    }
}
