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

    [GeneratedRegex(@"(?<=[a-z0-9])([-_.]+(AWQ|GPTQ|INT\d+|W\d+A\d+|AutoRound|(unsloth[-_])?bnb|NF4|\d+-?bits?|FP8([-_]dynamic)?|quantized|MLX|GGUF))+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherFormats();
}
