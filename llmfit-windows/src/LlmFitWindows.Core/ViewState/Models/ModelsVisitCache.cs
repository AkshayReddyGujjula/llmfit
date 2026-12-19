namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// The Models page's finished llmfit results, kept between visits so coming back from Model detail does not run
/// llmfit again. Only Ready results are kept: a stopped, failed or timed-out call runs again on the next visit.
/// <para>Each visit gets a <see cref="Visit"/>. A result is stored only while its visit is the current one and the
/// engine stamp it started under is still the cache's stamp, so a page that has left (or a call that started under
/// another engine or llama.cpp folder) can never write into a later visit.</para>
/// </summary>
public sealed class ModelsVisitCache
{
    /// <summary>One visit of the page, with the engine stamp it started under.</summary>
    public sealed record Visit(int Id, string Stamp);

    private int _current;
    private string? _stamp;

    public ModelsQuery? TableFor { get; private set; }
    public ModelsLoad? Table { get; private set; }
    public string? HitsFor { get; private set; }
    public ModelsLoad? Hits { get; private set; }
    public PicksQuery? PicksFor { get; private set; }
    public PicksLoad? Picks { get; private set; }
    public RawParams? RawParams { get; private set; }

    // The table over every model and the one for the well-known makers, kept beside each other so the switch between them
    // is instant. Any other table replaces both: two big tables are never held at once.
    private ModelsLoad? _everyModel;
    private ModelsLoad? _knownMakers;

    /// <summary>Starts a visit. A different engine stamp (another engine or llama.cpp folder) forgets every result.</summary>
    public Visit Begin(string engineStamp)
    {
        if (!string.Equals(_stamp, engineStamp, StringComparison.Ordinal)) Forget();
        _stamp = engineStamp;
        return new Visit(++_current, engineStamp);
    }

    /// <summary>Ends a visit: nothing it started may be stored any more.</summary>
    public void End(Visit visit)
    {
        if (visit.Id == _current) _current++;
    }

    /// <summary>The graphics the kept tables and picks are for (<c>SystemReading.Graphics</c>).</summary>
    public int Graphics { get; private set; }

    /// <summary>Takes the graphics llmfit read last. Other graphics than before forget every table and the picks: their fit,
    /// speeds and order are for the old ones. Returns true then.</summary>
    public bool TakeGraphics(int graphics)
    {
        if (graphics == Graphics) return false;
        Graphics = graphics;
        ForgetTablesAndPicks();
        return true;
    }

    public bool IsActive(Visit visit) => visit.Id == _current && string.Equals(visit.Stamp, _stamp, StringComparison.Ordinal);

    /// <summary>Wait for fit's own hardware reading. If it ends without one, try system once for this visit, but not
    /// after Stop and not when llmfit cannot run at all.</summary>
    public bool NeedsSystem(Visit visit, ModelsQuery? pendingTable, bool hasReading, bool alreadyRequested,
        ModelsOutcome table = ModelsOutcome.Loading) =>
        IsActive(visit) && !hasReading && !alreadyRequested &&
        table != ModelsOutcome.Cancelled && !ModelsLoad.IsEngineProblem(table) &&
        (pendingTable is not { Source: ModelsSource.Fit } || ModelsCallRules.SkipsCall(pendingTable));

    /// <summary>Forgets every llmfit result.</summary>
    public void Forget()
    {
        ForgetTablesAndPicks();
        Hits = null; HitsFor = null; RawParams = null;
    }

    /// <summary>The kept table for <paramref name="query"/>'s llmfit call, or null.</summary>
    public ModelsLoad? TableMatching(ModelsQuery query) =>
        Table is { IsReady: true } t && TableFor is { } f && f.SameCall(query) ? t
        : !query.IsPlainFit ? null
        : query.Providers is null ? _everyModel
        : !KnownMakers.IsChoice(query.Providers) ? null
        : _knownMakers ??= _everyModel is { } every ? KnownMakers.From(every) : null;

    /// <summary>Forgets the two tables kept for the makers switch.</summary>
    private void ForgetKeptTables() => _everyModel = _knownMakers = null;

    /// <summary>Forgets every table and the picks (Refresh: all of them are old).</summary>
    public void ForgetTablesAndPicks()
    {
        ForgetKeptTables();
        Table = null;
        TableFor = null;
        Picks = null;
        PicksFor = null;
    }

    /// <summary>The kept search hits for <paramref name="text"/>, or null.</summary>
    public ModelsLoad? HitsMatching(string text) =>
        Hits is { IsReady: true } h && string.Equals(HitsFor, text.Trim(), StringComparison.Ordinal) ? h : null;

    /// <summary>The kept top picks for <paramref name="query"/>, or null.</summary>
    public PicksLoad? PicksMatching(PicksQuery query) =>
        Picks is { Load.IsReady: true } p && query.SameCall(PicksFor) ? p : null;

    /// <summary>Keeps a table result. Returns false (and keeps nothing) when the visit is over or the result is not Ready.</summary>
    public bool StoreTable(Visit visit, ModelsQuery query, ModelsLoad load)
    {
        if (!IsActive(visit) || !load.IsReady) return false;
        Table = load;
        TableFor = query;
        if (query.IsPlainFit && query.Providers is null) _everyModel = load;
        else if (query.IsPlainFit && KnownMakers.IsChoice(query.Providers)) _knownMakers = load;
        else ForgetKeptTables();
        return true;
    }

    public bool StoreHits(Visit visit, string text, ModelsLoad load)
    {
        if (!IsActive(visit) || !load.IsReady) return false;
        Hits = load;
        HitsFor = text.Trim();
        return true;
    }

    public bool StorePicks(Visit visit, PicksQuery query, PicksLoad load)
    {
        if (!IsActive(visit) || !load.Load.IsReady) return false;
        Picks = load;
        PicksFor = query;
        return true;
    }

    public bool StoreRawParams(Visit visit, RawParams raw)
    {
        if (!IsActive(visit)) return false;
        RawParams = raw;
        return true;
    }
}
