using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>One labelled value under a pick card's Details, with the plain words for its label when it has any.</summary>
public sealed record PickFact(string Label, string Value, PlainWord? Help = null);

/// <summary>
/// What a top pick card shows: the model's own name big, its owner small, the fit, the speed and the memory bar, and
/// every other llmfit value under Details. All values are the row's text, exactly as llmfit printed it; the only number
/// made here is the bar's length (<see cref="MemoryNeeded"/> of <see cref="MemoryAvailable"/>, both llmfit's).
/// </summary>
public sealed record PickCardView
{
    private const string Missing = ModelRowView.Missing;

    /// <summary>The row behind the card.</summary>
    public required ModelRowView Row { get; init; }

    /// <summary>The name after the owner: "DeepSeek-R1-0528-Qwen3-8B" of "deepseek-ai/DeepSeek-R1-0528-Qwen3-8B".</summary>
    public required string Title { get; init; }

    /// <summary>The owner part of the name, or llmfit's provider when the name has none.</summary>
    public required string Owner { get; init; }

    /// <summary>The line under the title: owner, use case, the runtime when it is not llama.cpp, and llmfit's installed mark.</summary>
    public required string SubLine { get; init; }

    /// <summary>The speed with its unit ("10.7 tok/s"), or "-".</summary>
    public required string Speed { get; init; }

    /// <summary>Where the speed comes from, as llmfit says it, once ("estimated", "measured (this machine)"); empty when
    /// llmfit gave none.</summary>
    public required string SpeedBasis { get; init; }

    /// <summary>"Needs 10.23 of 17.98 GB memory", or for a MoE model partly in RAM "Needs 1.64 of 8.0 GB graphics memory and
    /// 12.16 GB RAM".</summary>
    public required string MemoryText { get; init; }

    /// <summary>The bar's length parts; null when llmfit gave no usable pair, and then there is no bar.</summary>
    public double? MemoryNeeded { get; init; }
    public double? MemoryAvailable { get; init; }

    /// <summary>Everything llmfit says about the pick, for Details.</summary>
    public required IReadOnlyList<PickFact> Facts { get; init; }

    /// <summary>The screen reader's name for the card: the full name and the facts on its face.</summary>
    public required string AccessibleName { get; init; }

    public bool HasBar => MemoryNeeded is not null && MemoryAvailable is not null;

    public static PickCardView From(ModelRowView r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var (owner, title) = Split(r.Name);
        if (owner.Length == 0) owner = r.Provider;
        // Get models runs models with llama.cpp. A pick for something else says so on its face, not only under Details.
        var needs = r.Source?.RuntimeKind is null or Runtime.LlamaCpp or Runtime.Unsupported ? Missing : "Needs " + r.Runtime;
        var sub = new[] { owner, r.UseCase, needs, r.Installed ? "Installed " + ModelRowView.MeasuredMark : Missing }
            .Where(s => s != Missing && s.Length > 0).ToList();
        var speed = r.Tps == Missing ? Missing : r.Tps + " tok/s" + (r.TpsMeasured ? " " + ModelRowView.MeasuredMark : "");
        var basis = r.Tps == Missing || r.Confidence == Missing ? "" : r.Confidence;
        var memory = r.MemoryGb == Missing ? Missing
            : r.AvailableGb == Missing ? $"Needs {r.MemoryGb} GB of memory" : $"Needs {r.MemoryGb} of {r.AvailableGb} GB memory";
        // A MoE model beside the graphics memory needs RAM too: the two are named, and the bar is the graphics memory.
        if (r.RamBesideGb != Missing && r.MemoryGb != Missing && r.AvailableGb != Missing)
            memory = $"Needs {r.MemoryGb} of {r.AvailableGb} GB graphics memory and {r.RamBesideGb}\u00A0GB\u00A0RAM";
        var need = r.Source?.MemoryRequiredGb?.Value;
        var have = r.Source?.MemoryAvailableGb?.Value;
        var bar = need is >= 0 && have is > 0;

        return new PickCardView
        {
            Row = r,
            Title = title,
            Owner = owner,
            SubLine = sub.Count == 0 ? Missing : string.Join(" · ", sub),
            Speed = speed,
            SpeedBasis = basis,
            MemoryText = memory,
            MemoryNeeded = bar ? need : null,
            MemoryAvailable = bar ? have : null,
            Facts = FactsOf(r),
            AccessibleName = string.Join(", ", new[] { r.Name, r.FitText, speed, basis, memory, needs }.Where(s => s.Length > 0 && s != Missing)),
        };
    }

    /// <summary>The owner and the rest of a name like "owner/model". A name with no owner is all title.</summary>
    public static (string Owner, string Title) Split(string name)
    {
        var cut = name.IndexOf('/', StringComparison.Ordinal);
        return cut > 0 && cut < name.Length - 1 ? (name[..cut], name[(cut + 1)..]) : ("", name);
    }

    private static List<PickFact> FactsOf(ModelRowView r) =>
    [
        new("Full name", r.Name),
        new("Score", r.Score, PlainWords.Score),
        new("Size", r.Params, PlainWords.Size),
        new("Mode", r.Mode, PlainWords.Mode),
        new("Memory used", r.MemPct == Missing ? Missing : r.MemPct + "%", PlainWords.MemoryPercent),
        new("Quant", r.Quant, PlainWords.Quant),
        new("Context", r.Context, PlainWords.Context),
        new("Runtime", r.Runtime, PlainWords.Runtime),
        new("Disk space", r.DiskGb == Missing ? Missing : r.DiskGb + " GB", PlainWords.Disk),
        new("Maker", r.Provider),
        new("Released", r.Date),
    ];
}
