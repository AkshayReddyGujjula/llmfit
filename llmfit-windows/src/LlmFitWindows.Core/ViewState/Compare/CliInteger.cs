using System.Globalization;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Compare;

/// <summary>An unsigned integer argument, with its original CLI spelling.</summary>
public readonly record struct CliInteger
{
    private CliInteger(string text) => Text = text;

    public string Text { get; }

    /// <summary>The largest value the app passes. Larger values llmfit accepts are not offered yet.</summary>
    public const ulong Int32Max = int.MaxValue;

    public static bool TryRead(string text, ulong minimum, ulong maximum, out CliInteger? integer)
    {
        integer = null;
        text = text.Trim();
        if (text.Length == 0) return true;
        // Rust unsigned integers accept a leading plus and leading zeroes.
        if (!ulong.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ||
            text[0] == '-' || text.Any(c => c != '+' && !char.IsAsciiDigit(c)) ||
            value < minimum || value > maximum)
            return false;
        integer = new CliInteger(text);
        return true;
    }

    /// <summary>What is wrong with a text <see cref="TryRead"/> refused, starting with the box's own label.</summary>
    public static string Refusal(string text, string box, ulong minimum, ulong maximum)
    {
        if (maximum < Int32Max) return $"{box}: enter a whole number from {minimum} to {maximum}.";
        var digits = text.Trim();
        if (digits.StartsWith('+')) digits = digits[1..];
        return digits.Length > 0 && digits.All(char.IsAsciiDigit) && digits.Any(c => c != '0')
            ? $"{box}: this number is too large."
            : $"{box}: enter a whole number of {minimum} or more.";
    }

    public static implicit operator CliInteger(int value) => new(value.ToString(CultureInfo.InvariantCulture));

    public int? ExactInt32 =>
        int.TryParse(Text, CultureInfo.InvariantCulture, out var value) &&
        value.ToString(CultureInfo.InvariantCulture) == Text ? value : null;

    /// <summary>Set an integer flag on an existing invocation without changing the entered digits.</summary>
    internal static LlmFitInvocation WithFlag(LlmFitInvocation invocation, string flag, CliInteger? value)
    {
        if (value is not { } integer) return invocation;
        var prefix = flag + "=";
        var flags = invocation.Flags.ToList();
        var index = flags.FindIndex(arg => arg.StartsWith(prefix, StringComparison.Ordinal));
        if (index < 0) flags.Add(prefix + integer.Text);
        else flags[index] = prefix + integer.Text;
        return invocation with { Flags = flags };
    }
}
