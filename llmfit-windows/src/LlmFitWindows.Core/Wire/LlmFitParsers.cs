using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.Wire;

/// <summary>
/// The stream parsers for every quick command's stdout. Each reads while llmfit is still writing (the full
/// <c>fit</c> output is over 30 MB), ignores unknown keys, leaves missing keys null and keeps numbers as printed.
/// A parser throws <see cref="JsonException"/> or <see cref="LlmFitFormatException"/> when the document is not
/// the expected shape, including a null entry inside any list (pages treat list entries as rows that are always
/// there); the runner turns that into <see cref="LlmFitStatus.BadOutput"/>.
/// </summary>
public static class LlmFitParsers
{
    /// <summary>The serializer settings for llmfit's JSON: exact key names, unknown keys skipped, a 64 KB buffer.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        DefaultBufferSize = 64 * 1024,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    public static readonly OutputParser<SystemDocument> System =
        Object<SystemDocument>(d => d.System is null ? "there is no \"system\" object" : null);

    public static readonly OutputParser<FitDocument> Fit =
        Object<FitDocument>(d => d.Models is null ? "there is no \"models\" list" : null);

    public static readonly OutputParser<HardwareListDocument> HardwareList =
        Object<HardwareListDocument>(d => d.Profiles is null ? "there is no \"profiles\" list" : null);

    public static readonly OutputParser<HardwareShowDocument> HardwareShow =
        Object<HardwareShowDocument>(d => d.Profile is null ? "there is no \"profile\" object" : null);

    public static readonly OutputParser<HardwarePathDocument> HardwarePath =
        Object<HardwarePathDocument>(d => d.Path is null ? "there is no \"path\"" : null);

    public static readonly OutputParser<DiffDocument> Diff =
        Object<DiffDocument>(d => d.Models is null ? "there is no \"models\" list" : null);

    public static readonly OutputParser<PlanDocument> Plan =
        Object<PlanDocument>(d => d.ModelName is null && d.RunPaths is null ? "this is not a plan" : null);

    public static readonly OutputParser<ConcurrencyDocument> Concurrency =
        Object<ConcurrencyDocument>(d => d.Estimate is null ? "there is no \"estimate\" object" : null);

    public static readonly OutputParser<StorageDocument> Storage =
        Object<StorageDocument>(d => d.Storage is null ? "there is no \"storage\" object" : null);

    /// <summary><c>hf-search</c>: llmfit's text table (it ignores --json).</summary>
    public static readonly OutputParser<HfSearchResult> HfSearch = async (stream, ct) =>
        HfSearchResult.Parse(await Text(stream, ct).ConfigureAwait(false));

    /// <summary><c>list</c> and <c>search</c>: a bare array of catalogue entries, read one entry at a time.</summary>
    public static readonly OutputParser<IReadOnlyList<CatalogModel>> Catalog = async (stream, ct) =>
    {
        var rows = new List<CatalogModel>();
        await foreach (var row in JsonSerializer.DeserializeAsyncEnumerable<CatalogModel>(stream, topLevelValues: false,
                           Options, ct).ConfigureAwait(false))
        {
            if (row is null) throw new LlmFitFormatException("the list holds a null entry");
            if (NullRows.Find(row, $"$[{rows.Count}]") is { } at)
                throw new LlmFitFormatException($"the output holds an empty entry at {at}");
            rows.Add(row);
        }
        return rows;
    };

    /// <summary><c>doctor</c>: Markdown text, kept exactly.</summary>
    public static readonly OutputParser<DoctorReport> Doctor = async (stream, ct) =>
    {
        var text = await Text(stream, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) throw new LlmFitFormatException("the doctor report is empty");
        return new DoctorReport(text);
    };

    /// <summary>Reads the whole stream as UTF-8 text.</summary>
    public static async ValueTask<string> Text(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, throwOnInvalidBytes: false),
            detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    /// <summary>A parser for one JSON object document, with a check that names what is missing.</summary>
    public static OutputParser<T> Object<T>(Func<T, string?> check) where T : class => async (stream, ct) =>
    {
        var doc = await JsonSerializer.DeserializeAsync<T>(stream, Options, ct).ConfigureAwait(false)
                  ?? throw new LlmFitFormatException("the document is null");
        var problem = check(doc);
        if (problem is not null) throw new LlmFitFormatException(problem);
        if (NullRows.Find(doc) is { } at) throw new LlmFitFormatException($"the output holds an empty entry at {at}");
        return doc;
    };

    /// <summary>Runs a parser over bytes already in memory (fixtures, the UI walk's state files).</summary>
    public static T ParseBytes<T>(OutputParser<T> parser, byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        return parser(ms, CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Runs a parser over a file (fixtures, full-size captures).</summary>
    public static async Task<T> ParseFileAsync<T>(OutputParser<T> parser, string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        return await parser(fs, ct).ConfigureAwait(false);
    }
}
