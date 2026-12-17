using System.Globalization;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>
/// What the page asks before a download that llmfit would simply do: put a file over one with the same name, fetch a
/// model bigger than the memory budget, or fetch only the helper file for pictures. llmfit says what it is about to
/// download first (<see cref="DownloadPlan"/>); it is stopped there, and Yes starts the same download again.
/// </summary>
public sealed partial record DownloadQuestion
{
    public string Title { get; init; } = "";
    public string Text { get; init; } = "";
    public string Yes { get; init; } = "";
    public string No { get; init; } = "";

    /// <summary>The download to start again after Yes.</summary>
    internal DownloadRequest? Request { get; init; }

    /// <summary>Everything answered with Yes when this one is too, so only something new is asked again.</summary>
    internal IReadOnlySet<string> Answers { get; init; } = None;

    internal static readonly IReadOnlySet<string> None = new HashSet<string>();

    /// <summary>The question about this plan, or null: the normal case.</summary>
    /// <param name="exists">Whether a full path is a file.</param>
    internal static DownloadQuestion? For(DownloadPlan plan, DownloadRequest request, IReadOnlySet<string> answered, Func<string, bool> exists)
    {
        var first = plan.Files[0];
        var there = plan.Files.Where(file => Path.Combine(plan.Folder, file) is var path && !answered.Contains(path) && exists(path)).ToList();
        var tooBig = plan.OverBudget is not null && !answered.Contains(TooBig(first));
        var helper = ModelFiles.IsHelper(first) && !ModelFiles.IsHelper(request.Quant) && !ModelFiles.IsHelper(request.Model) && !answered.Contains(Helper(first));
        if (there.Count == 0 && !tooBig && !helper) return null;

        var what = plan.Files.Count > 1 ? $"{first} ({plan.Size} in {plan.Files.Count} parts)" : $"{first} ({plan.Size})";
        var text = new List<string>();
        if (tooBig) text.Add($"llmfit found no file that fits a memory budget of {request.Budget?.ToString(CultureInfo.InvariantCulture) ?? plan.OverBudget} GB. It would download {what}.");
        else if (helper) text.Add($"llmfit chose {what}.");
        if (helper) text.Add("This is only the helper file for pictures, it cannot run on its own. To get the model, type a quantization, for example Q4_K_M.");
        if (there.Count == 1) text.Add($"{there[0]} is already in {plan.Folder}.");
        else if (there.Count > 1) text.Add($"The download has {plan.Files.Count} files, and {there.Count} files with the same names are already in {plan.Folder}, for example {there[0]}.");
        text.Add(there.Count switch
        {
            0 => "Download it anyway?",
            1 => "Download it again and replace it?",
            _ => "Download them again and replace them?",
        });
        return new DownloadQuestion
        {
            Title = there.Count switch { 0 => "Download this file?", 1 => "Replace this file?", _ => "Replace these files?" },
            Text = string.Join(" ", text),
            Yes = there.Count > 0 ? "Replace" : "Download",
            No = there.Count switch { 0 => "Do not download", 1 => "Keep the file", _ => "Keep the files" },
            Request = request,
            Answers = new HashSet<string>(
                [.. answered, .. there.Select(file => Path.Combine(plan.Folder, file)), .. tooBig ? [TooBig(first)] : Array.Empty<string>(), .. helper ? [Helper(first)] : Array.Empty<string>()],
                StringComparer.OrdinalIgnoreCase),
        };
    }

    private static string TooBig(string file) => "too big|" + file;
    private static string Helper(string file) => "helper|" + file;

    /// <summary>What <c>download --quant</c> would fetch, when the page has the list of the repository's files already:
    /// the first file with the quantization in its name, with all its parts (main.rs:2825-2835). Else null.</summary>
    internal static DownloadPlan? KnownPlan(FileListState files, string model, string? quant, string folder)
    {
        if (quant is null || files.Phase != TaskPhase.Done || !model.Equals(files.Repo, StringComparison.OrdinalIgnoreCase)) return null;
        if (files.Rows.FirstOrDefault(row => row.Filename.Contains(quant, StringComparison.OrdinalIgnoreCase)) is not { } hit) return null;
        var names = new List<string> { hit.Filename };
        if (Part().Match(hit.Filename) is { Success: true } part)
            names = files.Rows.Select(row => row.Filename)
                .Where(name => Part().Match(name) is { Success: true } other && other.Groups[1].Value == part.Groups[1].Value && other.Groups[2].Value == part.Groups[2].Value)
                .Order(StringComparer.Ordinal).ToList();
        return new DownloadPlan(names.Select(DownloadText.LocalName).ToList(), hit.Size, folder);
    }

    [GeneratedRegex(@"^(.*-)\d+(-of-\d+\.gguf)$")]
    private static partial Regex Part();
}
