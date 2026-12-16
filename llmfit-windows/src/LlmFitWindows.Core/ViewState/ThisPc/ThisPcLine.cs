using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.ThisPc;

/// <summary>This PC in one line for the top of Models: llmfit's own processor, memory and graphics values.</summary>
public sealed record ThisPcLine(string Processor, string Memory, string Graphics)
{
    private const string Missing = LlmNumber.Missing;

    /// <summary>llmfit found no graphics it works with. It leaves out some built-in chips on purpose (Intel HD and UHD on
    /// Windows), so "none found" would be wrong; these words are also true when the search itself failed.</summary>
    public const string NoGraphics = "None that llmfit can use";

    public static ThisPcLine From(SystemSpecs s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new ThisPcLine(
            string.IsNullOrWhiteSpace(s.CpuName) ? Missing : s.CpuName.Trim(),
            s.TotalRamGb is { } ram ? ram.Text + " GB" : Missing,
            GraphicsText(s));
    }

    private static string GraphicsText(SystemSpecs s)
    {
        if (s.HasGpu == false) return NoGraphics;
        // gpus[] holds one entry per group of identical cards, the main group first; its memory is per card.
        var main = s.Gpus is { Count: > 0 } groups ? groups[0] : null;
        var name = main?.Name ?? s.GpuName;
        if (string.IsNullOrWhiteSpace(name)) return Missing;
        var count = (main?.Count ?? s.GpuCount)?.AsLong ?? 1;
        var vram = main?.VramGb ?? s.GpuVramGb;
        var text = count > 1 ? $"{count} x {name.Trim()}" : name.Trim();
        if (vram is { } v)
            text += $", {v.Text} GB " + ((main?.UnifiedMemory ?? s.UnifiedMemory) == true ? "shared memory" : count > 1 ? "each" : "memory");
        if (s.Gpus is { Count: > 1 } all) text += $", and {all.Count - 1} more";
        return text;
    }
}

/// <summary>
/// The last <c>system</c> object llmfit printed, shared by This PC and Models so that Models does not start a second
/// process when one already answered. Kept per engine stamp (the engine file and the settings every call gets): a
/// reading from another engine or other settings is not used.
/// </summary>
public sealed class SystemReading
{
    public static SystemReading Shared { get; } = new();

    private sealed record Entry(string Stamp, SystemSpecs Specs);

    private volatile Entry? _last;

    public SystemSpecs? For(string stamp) => _last is { } e && string.Equals(e.Stamp, stamp, StringComparison.Ordinal) ? e.Specs : null;

    public void Store(string stamp, SystemSpecs? specs)
    {
        if (specs is not null) _last = new Entry(stamp, specs);
    }
}
