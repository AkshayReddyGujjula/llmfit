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

    /// <summary>The developers, all equal, in the order the team chose.</summary>
    public const string DevelopersLine = "Developers: Akshay Reddy Gujjula, Daiyan Nawar, Hakim El Ayoubi, Kalliopi Athanasiadi";

    public const string SupervisorLine = "Supervisor: Professor Dean Mohamedally";

    public const string UniversityLine = "Developed at UCL Computer Science";

    /// <summary>The publisher as About shows it. The only place with this wording.</summary>
    public const string PublisherLine = "Published by Motion Input Games Limited";

    /// <summary>The copyright line as About shows it. The only place with this wording.</summary>
    public const string CopyrightLine = "Copyright 2026 to 2027";

    /// <summary>Who made the app and who publishes it, one line each, as About shows them.</summary>
    public static IReadOnlyList<string> CreditLines { get; } = [DevelopersLine, SupervisorLine, UniversityLine, PublisherLine, CopyrightLine];

    /// <summary>Where questions and problem reports go: About, and the report on This PC. The only place in the app with
    /// this address.</summary>
    public const string SupportEmail = "akshayreddyg07@gmail.com";

    /// <summary>This app's own page, opened by the Help entry.</summary>
    public const string HelpUrl = "https://github.com/AkshayReddyGujjula/llmfit#readme";

    /// <summary>llmfit's source repository, credited in About.</summary>
    public const string LlmFitRepoUrl = "https://github.com/AlexsJones/llmfit";
}
