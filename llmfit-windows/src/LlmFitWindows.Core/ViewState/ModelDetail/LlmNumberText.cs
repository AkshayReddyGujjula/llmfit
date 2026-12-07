using System.Globalization;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState;

/// <summary>
/// Numbers in the rounding llmfit itself prints them with. llmfit formats f64 values with Rust's <c>{:.N}</c>,
/// which rounds the exact binary value half to even; the app shows the same digits instead of the raw JSON token
/// (for example <c>17.98202751159668</c> is shown as <c>17.98</c>, as <c>llmfit hardware show</c> prints it).
/// The decimal count per field is llmfit's own: see <c>llmfit-tui/src/display.rs</c> for <c>info</c> and
/// <c>llmfit-tui/src/main.rs</c> for <c>hardware list</c> and <c>hardware show</c>.
/// </summary>
public static class LlmNumberText
{
    /// <summary>The number at llmfit's rounding, or "-" when llmfit gave none.</summary>
    public static string Fixed(LlmNumber? number, int decimals) =>
        number is { } n ? Fixed(n.Value, decimals) : LlmNumber.Missing;

    /// <summary>The value at llmfit's rounding, with <paramref name="decimals"/> digits after the point.</summary>
    public static string Fixed(double value, int decimals)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return LlmNumber.Missing;
        var rounded = Math.Round(value, decimals, MidpointRounding.ToEven);
        return rounded.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    /// <summary>The text with its unit, or just "-" when llmfit gave no value (never "- GB").</summary>
    public static string WithUnit(string text, string unit) =>
        text == LlmNumber.Missing ? LlmNumber.Missing : text + unit;
}

/// <summary>
/// llmfit's own GPU description. <c>llmfit system</c> prints the primary group as
/// <c>name x2 (24.00 GB VRAM each = 48 GB total, CUDA)</c> or <c>name (17.98 GB VRAM, SYCL)</c>, and a unified
/// memory GPU as <c>name (unified memory, 17.98 GB shared, SYCL)</c>
/// (llmfit-core/src/hardware.rs, SystemSpecs::display). The TUI system bar says the same thing with 1 dp
/// (llmfit-tui/src/tui_ui.rs, draw_system_bar). Using this one helper everywhere keeps a per-card figure from
/// reading as a pool.
/// </summary>
public static class LlmSystemText
{
    public static string GpuSummary(
        string? name,
        LlmNumber? vramGb,
        LlmNumber? count,
        string? backend,
        bool? unifiedMemory,
        LlmNumber? gpuAvailableGb = null,
        LlmNumber? freeVramGb = null)
    {
        var n = string.IsNullOrWhiteSpace(name) ? LlmNumber.Missing : name.Trim();
        var b = string.IsNullOrWhiteSpace(backend) ? LlmNumber.Missing : backend.Trim();

        if (unifiedMemory == true)
        {
            var shared = LlmNumberText.Fixed(vramGb, 2);
            if (gpuAvailableGb is { } available)
            {
                return $"{n} (unified memory, {LlmNumberText.Fixed(available, 2)} GB GPU-available of {shared} GB shared, {b})";
            }
            return $"{n} (unified memory, {shared} GB shared, {b})";
        }

        if (vramGb is { } vram && vram.Value > 0)
        {
            var free = freeVramGb is { } f ? $", {LlmNumberText.Fixed(f, 2)} GB free" : "";
            var cards = count?.AsLong ?? 1;
            if (cards > 1)
            {
                // llmfit's own line, hardware.rs: "{name} x{count} ({:.2} GB VRAM each = {:.0} GB total, {backend})".
                var total = LlmNumberText.Fixed(vram.Value * cards, 0);
                return $"{n} x{cards} ({LlmNumberText.Fixed(vram, 2)} GB VRAM each = {total} GB total{free}, {b})";
            }
            return $"{n} ({LlmNumberText.Fixed(vram, 2)} GB VRAM{free}, {b})";
        }

        if (vramGb is not null) return $"{n} (shared system memory, {b})";
        return $"{n} (VRAM unknown, {b})";
    }
}
