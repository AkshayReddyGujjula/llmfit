using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState;

/// <summary>
/// The processor count of llmfit in words. llmfit counts what Windows schedules on: a processor with 6 cores and 12
/// threads gives 12 (llmfit-core/src/hardware.rs, <c>sys.cpus().len()</c>). So the app says "12 logical cores".
/// Only for the PC's own processor, not for the CPU cores a model needs or a user types on Plan.
/// </summary>
public static class LogicalCores
{
    /// <summary>"12 logical cores", "1 logical core", or "- cores" when llmfit gave no number.</summary>
    public static string Text(LlmNumber? count) => Text(LlmNumber.Show(count));

    /// <summary>The same for a count that is already a text.</summary>
    public static string Text(string count) => count switch
    {
        LlmNumber.Missing => "- cores",
        "1" => "1 logical core",
        _ => count + " logical cores",
    };
}
