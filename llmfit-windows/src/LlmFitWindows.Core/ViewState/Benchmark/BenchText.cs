using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Benchmark;

/// <summary>
/// Benchmark numbers in the rounding of llmfit's own text output. <c>llmfit bench --json</c> gives every digit
/// (<c>37.20882013844375</c>); <c>llmfit bench</c> without <c>--json</c> prints <c>37.2</c>. The page shows the second.
/// Speed, quality and composite have one decimal, milliseconds and average tokens have none:
/// llmfit-core/src/bench.rs (<c>BenchResult::display</c>, <c>format_run_row</c>) and llmfit-core/src/quality.rs
/// (<c>ModelQualityResult::display</c>, <c>RoutingRecommendation::display_row</c>). Counts are whole numbers already.
/// </summary>
public static class BenchText
{
    /// <summary>Speed, quality, composite and seconds: one decimal, or "-" when llmfit gave no number.</summary>
    public static string OneDecimal(LlmNumber? number) => LlmNumberText.Fixed(number, 1);

    /// <summary>Milliseconds and average tokens: no decimals, or "-" when llmfit gave no number.</summary>
    public static string Whole(LlmNumber? number) => LlmNumberText.Fixed(number, 0);
}
