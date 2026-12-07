using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>
/// The numbers llmfit prints in its text <c>info</c> report (llmfit-tui/src/display.rs display_model_detail and
/// display_estimate_basis), kept exactly as printed. <c>info --json</c> rounds the same values first
/// (serve_shared.rs fit_to_json: round1 or round2), so formatting the JSON again can print a different digit
/// (raw quality 81.49 is 81.5 in JSON, which formats as 82, while llmfit prints 81). The page shows these printed
/// values, and the JSON value unchanged only when llmfit's text report is not available.
/// Each value is null when its line is missing or not a plain number.
/// </summary>
public sealed partial record InfoPrintedNumbers
{
    public string? Score { get; init; }
    public string? Quality { get; init; }
    public string? Speed { get; init; }
    public string? Fit { get; init; }
    public string? Context { get; init; }
    public string? EstimatedTps { get; init; }
    public string? DiskSizeGb { get; init; }
    public string? UtilizationPct { get; init; }
    public string? MemoryRequiredGb { get; init; }
    public string? MemoryAvailableGb { get; init; }
    public string? MoeOffloadedGb { get; init; }
    public string? PrefillTps { get; init; }
    public string? TtftMs { get; init; }

    /// <summary>Reads llmfit's text report for <paramref name="modelName"/>. Null when there is no text, or its
    /// <c>=== name ===</c> heading names a different model (so a value is never shown for the wrong model).</summary>
    public static InfoPrintedNumbers? Parse(string? text, string? modelName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(modelName)) return null;

        var splitter = new TerminalLineSplitter();
        var lines = new List<string>(splitter.Feed(text));
        if (splitter.Flush() is { } last) lines.Add(last);
        var trimmed = lines.Select(l => l.Trim()).ToList();

        var heading = trimmed.FirstOrDefault(l => l.StartsWith("=== ", StringComparison.Ordinal)
            && l.EndsWith(" ===", StringComparison.Ordinal) && l.Length > 8);
        if (heading is null || !string.Equals(heading[4..^4], modelName.Trim(), StringComparison.Ordinal)) return null;

        var result = new InfoPrintedNumbers();
        foreach (var line in trimmed)
        {
            Match match;
            if ((match = ScoreLine().Match(line)).Success)
                result = result with { Score = Num(match, 1) };
            else if ((match = ComponentsLine().Match(line)).Success)
                result = result with
                {
                    Quality = Num(match, 1),
                    Speed = Num(match, 2),
                    Fit = Num(match, 3),
                    Context = Num(match, 4),
                };
            else if ((match = SpeedLine().Match(line)).Success)
                result = result with { EstimatedTps = Num(match, 1) };
            else if ((match = DiskLine().Match(line)).Success)
                result = result with { DiskSizeGb = Num(match, 1) };
            else if ((match = MemoryLine().Match(line)).Success)
                result = result with
                {
                    UtilizationPct = Num(match, 1),
                    MemoryRequiredGb = Num(match, 2),
                    MemoryAvailableGb = Num(match, 3),
                };
            else if ((match = OffloadedLine().Match(line)).Success)
                result = result with { MoeOffloadedGb = Num(match, 1) };
            else if ((match = PrefillLine().Match(line)).Success)
                result = result with { PrefillTps = Num(match, 1), TtftMs = Num(match, 2) };
        }
        return result;
    }

    private static string? Num(Match m, int group)
    {
        var v = m.Groups[group].Value;
        return PlainNumber().IsMatch(v) ? v : null;
    }

    [GeneratedRegex(@"^-?\d+(\.\d+)?$")]
    private static partial Regex PlainNumber();

    // display.rs: "  Overall Score: {:.1} / 100"
    [GeneratedRegex(@"^Overall Score: (\S+) / 100$")]
    private static partial Regex ScoreLine();

    // display.rs: "  Quality: {:.0}  Speed: {:.0}  Fit: {:.0}  Context: {:.0}"
    [GeneratedRegex(@"^Quality: (\S+)\s+Speed: (\S+)\s+Fit: (\S+)\s+Context: (\S+)$")]
    private static partial Regex ComponentsLine();

    // display.rs: "  Baseline Est. Speed: {:.1} tok/s"
    [GeneratedRegex(@"^Baseline Est\. Speed: (\S+) tok/s$")]
    private static partial Regex SpeedLine();

    // display.rs: "  Disk (est): {:.1} GB (at <quant>)"
    [GeneratedRegex(@"^Disk \(est\): (\S+) GB\b")]
    private static partial Regex DiskLine();

    // display.rs: "  Memory Utilization: {:.1}% ({:.1} / {:.1} GB)"
    [GeneratedRegex(@"^Memory Utilization: (\S+)% \((\S+) / (\S+) GB\)$")]
    private static partial Regex MemoryLine();

    // display.rs: "  Offloaded: {:.1} GB inactive experts in RAM"
    [GeneratedRegex(@"^Offloaded: (\S+) GB inactive experts in RAM$")]
    private static partial Regex OffloadedLine();

    // display.rs: "  Prefill (est.): ~{:.0} tok/s -> ~{:.0} ms time-to-first-token at <n> prompt tokens"
    [GeneratedRegex(@"^Prefill \(est\.\): ~(\S+) tok/s -> ~(\S+) ms\b")]
    private static partial Regex PrefillLine();
}
