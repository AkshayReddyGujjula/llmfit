using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>A downloaded model. <see cref="Name"/> is its path inside the models folder: just the file name for a
/// file llmfit downloaded.</summary>
public sealed record ModelFile(string Path, string Name);

/// <summary>
/// The GGUF files in llmfit's models folder, and the one a typed name means. llmfit only takes a path or a part of the
/// file name without ".gguf", so the name of a download ("owner/Model-GGUF") and the full file name both fail there.
/// The app finds the file itself and gives llmfit the full path.
/// </summary>
public static partial class ModelFiles
{
    /// <summary>Why nothing starts with a models folder like "models": the app and llmfit would each look for it in a
    /// folder of their own.</summary>
    public const string FullFolder = @"Type the full path of the models folder, for example D:\models.";

    /// <summary>The same for Save to folder.</summary>
    public const string FullSaveFolder = @"Type the full path of the folder to save to, for example D:\models.";

    /// <summary>A typed path as the app uses it from then on: without the quotes that "Copy as path" in File Explorer
    /// puts around it, and with %VARIABLES% filled in. Empty for a blank text.</summary>
    public static string CleanPath(string? typed) => Environment.ExpandEnvironmentVariables((typed ?? "").Trim().Trim('"').Trim());

    /// <summary>One spelling for a folder, so that paths in it can be compared: "C:/m" and "C:\m\sub\.." are "C:\m".
    /// Does not look at the disk.</summary>
    internal static string OneSpelling(string folder) =>
        Path.IsPathFullyQualified(folder) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) : folder;

    /// <summary>The models folder llmfit uses: the page's, else <c>LLMFIT_MODELS_DIR</c>, else its own default.</summary>
    public static string Folder(string? modelsDir)
    {
        if (!string.IsNullOrWhiteSpace(modelsDir)) return modelsDir.Trim();
        return Environment.GetEnvironmentVariable("LLMFIT_MODELS_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "llmfit", "models");
    }

    /// <summary>The models in the folder and two levels below it, where llmfit looks too, by name. Without the later
    /// parts of a model in several files and without "mmproj" files, which cannot run on their own. A folder that is
    /// missing, cannot be read or is no full path gives an empty list.</summary>
    public static IReadOnlyList<ModelFile> List(string? modelsDir) => List(modelsDir, out _);

    /// <param name="answered">False when nothing is known about the folder: its drive or network place is not there.</param>
    public static IReadOnlyList<ModelFile> List(string? modelsDir, out bool answered)
    {
        answered = true;
        var folder = Folder(modelsDir);
        if (!Path.IsPathFullyQualified(folder)) return [];
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = 0 };
        try
        {
            return new FileSystemEnumerable<string>(folder, (ref FileSystemEntry e) => e.ToFullPath(), options)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && ModelPattern().IsMatch(e.FileName),
                    ShouldRecursePredicate = (ref FileSystemEntry e) => e.ToFileSystemInfo().LinkTarget is null,
                }
                .Select(path => new ModelFile(path, Path.GetRelativePath(folder, path)))
                .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A folder that is only missing is an answer: llmfit makes it with the first download. A file in its place is one too.
            answered = ex is not IOException || File.Exists(folder) || (ex is DirectoryNotFoundException && Directory.Exists(Path.GetPathRoot(folder)));
            return [];
        }
    }

    /// <summary>The files a typed text can mean: the one with exactly that name, else every file whose name holds it,
    /// else whose folder holds it. The owner ("bartowski/") and the ending ("-GGUF", ".gguf") of a download name do not
    /// count, and "-", "_" and "." are the same: "X-i1-GGUF" holds "X.i1-Q4_K_M.gguf".</summary>
    public static IReadOnlyList<ModelFile> Find(IReadOnlyList<ModelFile> files, string text)
    {
        text = CleanPath(text);
        var exact = files.Where(file => text.Equals(file.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact;
        var name = OneSign(GgufEnding().Replace(text[(text.LastIndexOf('/') + 1)..], ""));
        var hits = files.Where(file => Stem(file).Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        exact = hits.Where(file => Stem(file).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact;
        return hits.Count > 0 ? hits : files.Where(file => OneSign(file.Name).Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>What llmfit gets for the typed text: the full path of the file it means. A path, or a text that fits no
    /// file, stays as typed (llmfit then says what it found). Null when it fits several files.</summary>
    public static string? Resolve(string text, string? modelsDir)
    {
        if (FullPath(text) is { } path) return path;
        text = CleanPath(text);
        var found = Find(List(modelsDir), text);
        return found.Count switch { 0 => text, 1 => found[0].Path, _ => null };
    }

    /// <summary>The typed text when it is a full path already, else null. Does not look at the disk.</summary>
    public static string? FullPath(string text) => CleanPath(text) is var path && Path.IsPathFullyQualified(path) ? path : null;

    /// <summary>A "mmproj" file: the part of a model that reads pictures. It cannot run on its own.</summary>
    internal static bool IsHelper(string? name) => name?.Contains("mmproj", StringComparison.OrdinalIgnoreCase) == true;

    private static string Stem(ModelFile file) => OneSign(Path.GetFileNameWithoutExtension(file.Name));

    private static string OneSign(string name) => name.Replace('_', '-').Replace('.', '-');

    /// <summary>A GGUF file that can be run: not a "mmproj" one, and of "...-00001-of-00003.gguf" only the first.</summary>
    [GeneratedRegex(@"^(?!.*mmproj)(?!.*-(?!0*1-)\d+-of-\d+\.gguf$).*\.gguf$", RegexOptions.IgnoreCase)]
    private static partial Regex ModelPattern();

    [GeneratedRegex(@"([-_.]gguf)+$", RegexOptions.IgnoreCase)]
    private static partial Regex GgufEnding();
}
