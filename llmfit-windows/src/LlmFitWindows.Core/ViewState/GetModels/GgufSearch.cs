using System.Text.RegularExpressions;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>Helps from a model that has no GGUF file to a GGUF version of it: Get models runs only GGUF files.</summary>
public static partial class GgufSearch
{
    /// <summary>The words for hf-search: the model's name without its owner and without the marks of other formats at
    /// its end ("Qwen/X-GPTQ-Int4" gives "X GGUF"). With the word GGUF, Hugging Face returns GGUF repositories.</summary>
    public static string Words(string modelName)
    {
        var whole = modelName.Trim().TrimEnd('/');
        var name = whole[(whole.LastIndexOf('/') + 1)..].TrimStart('-', '_', '.', ' ');
        return $"{OtherFormats().Replace(name, "")} GGUF".TrimStart();
    }

    /// <summary>True when the name itself (not the owner) says GGUF.</summary>
    public static bool NamesGguf(string repository) =>
        repository[(repository.LastIndexOf('/') + 1)..].Contains("GGUF", StringComparison.OrdinalIgnoreCase);

    /// <summary>The small line of a search result: llmfit's type, and a warning when the name does not say GGUF.</summary>
    public static string RowLine(HfSearchRow row)
    {
        var type = row.Type.Length > 0 ? row.Type : "-";
        return NamesGguf(row.Repository) ? type : type + "  |  May hold no GGUF file. List files shows it.";
    }

    /// <summary>What to do about a repository without GGUF files. llmfit's own line follows below it.</summary>
    public const string NoFileHelp =
        "Get models needs a GGUF file. Search for a GGUF version of this model. llmfit says the same when it " +
        "cannot read the repository, so check the name and your internet connection too. llmfit said:";

    /// <summary>The line above a list of files: how to get one of them. llmfit takes the first file whose name contains
    /// the quantization, in capitals or not (main.rs run_download).</summary>
    public const string OneOfTheseHelp =
        "To download one of these, type a part of its file name into Quantization above, for example Q4_K_M. " +
        "llmfit takes the first file whose name contains it.";

    /// <summary>The repository in llmfit's "No GGUF files found in repository '...'." (main.rs run_download), or null when
    /// it ended with anything else.</summary>
    public static string? RepositoryWithoutGguf(IReadOnlyList<string> errorLines)
    {
        const string start = "No GGUF files found in repository '", end = "'.";
        return errorLines.FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal) && l.EndsWith(end, StringComparison.Ordinal)
            && l.Length > start.Length + end.Length)?[start.Length..^end.Length];
    }

    [GeneratedRegex(@"(?<=[a-z0-9])([-_.]+(AWQ|GPTQ|INT\d+|W\d+A\d+|AutoRound|(unsloth[-_])?bnb|NF4|\d+-?bits?|FP8([-_]dynamic)?|quantized|MLX|GGUF))+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherFormats();
}
