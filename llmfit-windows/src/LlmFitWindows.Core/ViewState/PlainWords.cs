namespace LlmFitWindows.Core.ViewState;

/// <summary>One llmfit word with its explanation in plain words.</summary>
public sealed record PlainWord(string Term, string Text);

/// <summary>
/// Plain explanations of llmfit's own words, for the (i) buttons and the column tooltips. The one place they are
/// written. Each was checked against llmfit's docs and code: the score's four parts and 0 to 100 range
/// (docs/how-it-works.md "Multi-dimensional scoring"), the fit levels' 60, 85 and 98 percent limits and the cap at Good
/// off the graphics chip (how-it-works.md "Fit analysis", fit.rs score_fit), the two context numbers (fit.rs:1677
/// context_display), the estimate labels (how-it-works.md "Confidence") and the run modes ("Run modes").
/// </summary>
public static class PlainWords
{
    public static PlainWord Score { get; } = new("Score",
        "llmfit's overall mark for this model on this PC, from 0 to 100. Higher is better. It mixes quality, speed, "
        + "how well the model uses the memory, and how much text it can handle.");

    public static PlainWord Speed { get; } = new("Speed (tok/s)",
        "How fast the model writes. A token is a small piece of a word, so 10 tok/s is roughly 7 or 8 words each second. "
        + "\"Estimated\" means llmfit worked it out from this PC's parts. \"Measured\" means it comes from a real test.");

    public static PlainWord Fit { get; } = new("How well it fits",
        "How much of this PC's memory for models the model fills.\n"
        + "Perfect: up to 60%, and it runs on the graphics chip.\n"
        + "Good: up to 85%, or it fits well but does not run fully on the graphics chip.\n"
        + "Marginal: up to 98%. It should run, with almost no memory to spare.\n"
        + "Too Tight: it does not fit.");

    public static PlainWord Quant { get; } = new("Quant",
        "How much the model is compressed. Q8_0 is the largest and closest to the original. Q4 and Q2 are smaller and "
        + "lighter, and lose some quality. llmfit picks the best one that fits this PC.");

    public static PlainWord Context { get; } = new("Context",
        "How much text the model can keep in mind at once, in tokens (pieces of words). 130k means about 130,000. "
        + "With two numbers, the first is the model's own limit and the second is what fits on this PC.");

    public static PlainWord Mode { get; } = new("Mode",
        "Which chip does the work. GPU is the graphics chip, which is fastest. CPU is the main processor, which is slower. "
        + "CPU+GPU and MoE share the work between the two.");

    public static PlainWord Size { get; } = new("Size",
        "How big the model is. 8.2B means 8.2 billion parameters, the numbers the model learned. Bigger models often answer "
        + "better, and need more memory.");

    public static PlainWord Memory { get; } = new("Memory",
        "How much memory the model needs while it runs, and how much this PC has for it.");

    public static PlainWord MemoryPercent { get; } = new("Memory used",
        "The part of that memory the model fills. llmfit's fit level comes from this number.");

    public static PlainWord Runtime { get; } = new("Runtime",
        "The separate program that runs the model, for example llama.cpp.");

    public static PlainWord Disk { get; } = new("Disk space",
        "About how much space the model's file takes on your drive.");

    /// <summary>Every word, in the order the explanations are listed.</summary>
    public static IReadOnlyList<PlainWord> All { get; } =
        [Score, Speed, Fit, Memory, MemoryPercent, Mode, Quant, Context, Size, Runtime, Disk];
}
