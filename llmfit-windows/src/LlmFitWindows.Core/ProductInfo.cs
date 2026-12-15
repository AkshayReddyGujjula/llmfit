namespace LlmFitWindows.Core;

/// <summary>
/// The product's public name and fixed links. The name is a working name: renaming the app is a change to
/// <see cref="ProductName"/> here and to the matching variable in tools\publish.ps1, nothing else.
/// </summary>
public static class ProductInfo
{
    /// <summary>The name shown in the window title, About, README and publish folder.</summary>
    public const string ProductName = "LLMFit for Windows";

    /// <summary>Who makes the app, as llmfit's author asked: shown in the title bar, About and the loading window
    /// (text.community in src\Launcher\launcher.ini).</summary>
    public const string CommunityNotice = "Community app. Not part of the llmfit project.";

    /// <summary>The oldest llmfit engine version the app accepts: the first release that counts graphics memory
    /// correctly on Intel laptops that share memory.</summary>
    public const string MinimumEngineVersion = "1.1.23";

    /// <summary>llmfit's documentation, opened by the Help entry.</summary>
    public const string LlmFitDocsUrl = "https://github.com/AlexsJones/llmfit#readme";

    /// <summary>llmfit's source repository, credited in About.</summary>
    public const string LlmFitRepoUrl = "https://github.com/AlexsJones/llmfit";
}
