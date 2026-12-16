using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>
/// Reads a UI walk state's <c>data</c> for the Get models page. The object has the shape of
/// <see cref="GetModelsViewState"/> in camelCase (<c>search</c>, <c>files</c>, <c>download</c>, <c>server</c>,
/// <c>chat</c>, <c>modelsDir</c>, <c>busy</c>, <c>networkAvailable</c>), enums as their names. Two extras keep
/// llmfit's own text in the state file: <c>hfSearchText</c> (hf-search stdout, parsed with
/// <see cref="HfSearchResult.Parse"/>) and <c>downloadListText</c> (<c>download --list</c> stdout). Missing or
/// unreadable data gives the idle page.
/// </summary>
public static class GetModelsStateData
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static GetModelsViewState FromJson(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } d) return new GetModelsViewState();
        GetModelsViewState s;
        try
        {
            s = d.Deserialize<GetModelsViewState>(Options) ?? new GetModelsViewState();
        }
        catch (JsonException)
        {
            return new GetModelsViewState();
        }
        if (d.TryGetProperty("hfSearchText", out var hf) && hf.ValueKind == JsonValueKind.String)
            s = s with { Search = FromSearchText(s.Search, hf.GetString()!) };
        if (d.TryGetProperty("downloadListText", out var list) && list.ValueKind == JsonValueKind.String)
        {
            var (repo, rows) = GgufFileList.Parse(list.GetString()!.Replace("\r\n", "\n").Split('\n'));
            s = s with { Files = s.Files with { Phase = TaskPhase.Done, Repo = repo ?? s.Files.Repo, Rows = rows } };
        }
        return s;
    }

    /// <summary>The search part from llmfit's hf-search text, as <see cref="GetModelsSession.SearchAsync"/> builds it.</summary>
    public static SearchState FromSearchText(SearchState s, string text)
    {
        var r = HfSearchResult.Parse(text);
        return r.NoResults
            ? s with { Phase = SearchPhase.NoResults, Query = r.Query ?? s.Query, Message = SearchState.NoResultsMessage, Rows = [] }
            : s with { Phase = SearchPhase.Results, Query = r.Query ?? s.Query, Rows = r.Rows };
    }
}
