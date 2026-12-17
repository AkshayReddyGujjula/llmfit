namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// The models llmfit found installed, from the <c>fit</c> calls of this run. Each answer belongs to the
/// <see cref="InstalledRevision"/> its call started under. After a download "installed" still holds, but "not installed"
/// is no answer any more until llmfit was asked again.
/// </summary>
public sealed class InstalledNames
{
    private IReadOnlySet<string> _names = new HashSet<string>();
    /// <summary>The revision of the last <c>fit</c> over every model, or -1 when there was none.</summary>
    private int _everyAt = -1;
    /// <summary>The models that calls for some models only told something about, and the revision they did it under.</summary>
    private readonly HashSet<string> _some = new(StringComparer.Ordinal);
    private int _someAt = -1;

    /// <summary>Takes a finished <c>fit</c>. An answer from before a download never replaces one from after it.</summary>
    public void Take(TableFacts facts, int at, bool everyModel)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (at < Math.Max(_everyAt, _someAt)) return;
        _names = everyModel ? facts.Installed : facts.InstalledAfter(_names);
        if (everyModel) _everyAt = at;
        else if (_everyAt != at) Tell(facts.Names, at);
    }

    /// <summary>Takes llmfit's answer for one model.</summary>
    public void Take(string name, bool installed, int at)
    {
        if (at < Math.Max(_everyAt, _someAt)) return;
        _names = (installed ? _names.Append(name) : _names.Where(n => n != name)).ToHashSet(StringComparer.Ordinal);
        Tell([name], at);
    }

    private void Tell(IEnumerable<string> names, int at)
    {
        if (_someAt != at) _some.Clear();
        _someAt = at;
        _some.UnionWith(names);
    }

    /// <summary>Whether the model is installed, or null when no answer of now tells.</summary>
    public bool? Has(string name) =>
        _names.Contains(name) ? true
        : _everyAt == InstalledRevision.Current || (_someAt == InstalledRevision.Current && _some.Contains(name)) ? false
        : null;

    /// <summary>True when a download finished and llmfit has not said since whether this model is installed.</summary>
    public bool NeedsAsking(string name) => InstalledRevision.Current > 0 && Has(name) is null;
}
