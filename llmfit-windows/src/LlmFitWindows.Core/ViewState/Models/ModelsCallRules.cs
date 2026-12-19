namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>Where the page's search stands against the words in the box.</summary>
public enum SearchStanding
{
    /// <summary>No search, or the hits on screen are for the words in the box.</summary>
    Current,

    /// <summary>The hits on screen are for older words.</summary>
    Older,

    /// <summary>No search has finished for these words, and no hits are on screen: the rows are not narrowed.</summary>
    NotRun,
}

/// <summary>
/// When the Models table runs llmfit again, and when what is on screen belongs to other options. Rows, hits and picks
/// from a call that was replaced or stopped stay on screen, dimmed and labelled, until a matching result arrives.
/// </summary>
public static class ModelsCallRules
{
    /// <summary>True when the table must start a llmfit call for <paramref name="next"/>.</summary>
    /// <param name="next">The new query.</param>
    /// <param name="current">The query before this change.</param>
    /// <param name="running">The query of the table call still running, or null.</param>
    /// <param name="rowsFor">The query behind the rows on screen, or null when no rows are ready.</param>
    /// <remarks>
    /// No provider selected never runs llmfit. While a call runs, only a different call replaces it. A change that
    /// keeps the current call (a filter, the order, the search) never runs llmfit, so a stopped call stays stopped
    /// until Refresh. Otherwise llmfit runs unless the rows on screen are already for that call (going back to them
    /// after a stop, or after the no-provider state).
    /// </remarks>
    public static bool NeedsTableCall(ModelsQuery next, ModelsQuery current, ModelsQuery? running, ModelsQuery? rowsFor)
    {
        if (SkipsCall(next)) return false;
        if (running is not null) return !next.SameCall(running);
        if (!SkipsCall(current) && next.SameCall(current)) return false;
        return rowsFor is null || !next.SameCall(rowsFor);
    }

    /// <summary>What a visit must ask llmfit for, given what it kept for the same options: what is missing, and what was
    /// read before a download finished. The old rows may stay on screen meanwhile, only their Installed marks are old.</summary>
    public static (bool Table, bool Picks) ToRead(ModelsLoad? table, PicksLoad? picks) =>
        (table is null or { IsBeforeDownload: true }, picks is null or { Load.IsBeforeDownload: true });

    /// <summary>True for a query that runs no llmfit call: no provider selected in the fit table.</summary>
    public static bool SkipsCall(ModelsQuery q) => q.Source == ModelsSource.Fit && q.NoProviders;

    /// <summary>True when the rows on screen came from a different llmfit call than <paramref name="query"/>.</summary>
    public static bool TableStale(ModelsQuery query, ModelsQuery? rowsFor) =>
        !SkipsCall(query) && rowsFor is not null && !rowsFor.SameCall(query);

    public static string TableNote(ModelsSource source, bool running)
    {
        var command = source == ModelsSource.Catalogue ? "list" : "fit";
        return running
            ? $"These rows are from the previous llmfit {command} call. It is running again with the new options."
            : $"Stopped. These rows are from the previous llmfit {command} call, not the options shown. Refresh (F5) runs it with them.";
    }

    /// <summary>The search's standing. <paramref name="hitsFor"/> is the words behind the ready hits on screen, or
    /// null when none are ready; <paramref name="attempted"/> is true when a search for some words finished without
    /// hits (failed or stopped after it started), which the count line reports instead.</summary>
    public static SearchStanding Search(ModelsQuery query, string? hitsFor, bool attempted)
    {
        if (!query.HasSearch) return SearchStanding.Current;
        if (hitsFor is not null) return hitsFor == query.Search.Trim() ? SearchStanding.Current : SearchStanding.Older;
        return attempted ? SearchStanding.Current : SearchStanding.NotRun;
    }

    public static string? SearchNote(SearchStanding standing, string words, string? hitsFor, bool waiting) => standing switch
    {
        SearchStanding.Older => waiting
            ? $"These rows are for the search '{hitsFor}'. llmfit search for '{words}' has not finished."
            : $"Stopped. These rows are for the search '{hitsFor}'. llmfit search for '{words}' did not run. Press Enter or Refresh (F5) to run it.",
        SearchStanding.NotRun => waiting
            ? $"llmfit search for '{words}' has not finished. Until then these rows are not narrowed by it."
            : $"Stopped. llmfit search for '{words}' did not run, so these rows are not narrowed by it. Press Enter or Refresh (F5) to run it.",
        _ => null,
    };

    /// <summary>True when the ready picks on screen are for other options than <paramref name="query"/>.</summary>
    public static bool PicksStale(PicksLoad? picks, PicksQuery query, PicksQuery? picksFor) =>
        picks is { Load.IsReady: true } && !query.SameCall(picksFor);

    /// <summary>The note when the picks on screen are for other options and nothing is running. While llmfit runs, the
    /// heading's spinner and the dimmed cards say it.</summary>
    public const string PicksStoppedNote = "Stopped. These picks are for the previous choice. Refresh (F5) gets the new ones.";

    /// <summary>The note under the Catalogue tab. llmfit <c>list</c> has no provider flag, so the makers switch does nothing
    /// there.</summary>
    public static string CatalogueNote(bool knownMakers) =>
        "llmfit list shows the catalogue, including your custom entries, with no scores for this PC. Fit, memory and speed show as -."
        + (knownMakers ? " It always lists every maker. Well-known makers changes only the top picks and Fit for this PC." : "");
}
