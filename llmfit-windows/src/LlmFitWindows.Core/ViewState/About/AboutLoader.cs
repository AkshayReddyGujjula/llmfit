using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Core.ViewState.About;

/// <summary>
/// Loads the About page data off the UI thread: gets the engine version through <see cref="EngineHost"/>
/// (<c>EngineHost.Shared.CheckEngineAsync</c>), reads <c>engine\engine.json</c>, and locates the shipped
/// licence and notice files. The document texts are read only when requested.
/// </summary>
public static class AboutLoader
{
    public const string EngineManifestFileName = "engine.json";
    public const string LicenseFileName = "LICENSE";
    public const string ThirdPartyNoticesFileName = "THIRD-PARTY-NOTICES.txt";

    internal static IReadOnlyList<(string FileName, string Title)> PackageDocuments { get; } =
    [
        ("WindowsAppSDK-license.txt", "Windows App SDK licence"),
        ("WindowsAppSDK-NOTICE.txt", "Windows App SDK notices"),
        ("WebView2-LICENSE.txt", "WebView2 licence"),
        ("WebView2-NOTICE.txt", "WebView2 notices"),
    ];

    internal static string PublishedDocumentMessage(string title) => $"{title} (included in the published app)";

    /// <summary>Probe delegate signature, injectable for unit tests.</summary>
    public delegate Task<EngineStatus> EngineProbeFunc(string? exePath, CancellationToken ct);

    public static async Task<AboutViewState> LoadAsync(
        string appVersion,
        EngineHost? host = null,
        string? appFolder = null,
        string? engineExePath = null,
        EngineProbeFunc? probe = null,
        CancellationToken ct = default)
    {
        var baseDir = Path.GetFullPath(appFolder ?? AppPaths.Payload);
        var activeHost = host ?? EngineHost.Shared;
        var resolvedExe = engineExePath ?? (appFolder is not null && host is null
            ? EngineLocator.Resolve(baseDir)
            : activeHost.ExePath);
        var engineDir = Path.GetDirectoryName(resolvedExe);
        var bundledEngineDir = Path.Combine(baseDir, EngineLocator.EngineFolderName);

        Task<EngineStatus> probeTask;
        if (probe is not null)
        {
            probeTask = probe(resolvedExe, ct);
        }
        else if (engineExePath is null && (host is not null || appFolder is null))
        {
            probeTask = activeHost.CheckEngineAsync(ct);
        }
        else
        {
            probeTask = EngineProbe.CheckAsync(resolvedExe, ct: ct);
        }

        var filesTask = Task.Run(() => ReadFiles(baseDir, engineDir, bundledEngineDir), ct);

        var probeStatus = await probeTask.ConfigureAwait(false);
        var (manifest, license, notices, packageDocuments) = await filesTask.ConfigureAwait(false);

        return AboutViewStateBuilder.Build(appVersion, probeStatus, manifest, license, notices, packageDocuments);
    }

    private static (EngineManifestReader.ReadResult Manifest, AboutDocumentInfo License, AboutDocumentInfo Notices,
        IReadOnlyList<AboutDocumentInfo> PackageDocuments)
        ReadFiles(string baseDir, string? engineDir, string bundledEngineDir)
    {
        var manifestPath = PickExisting(
            engineDir is not null ? Path.Combine(engineDir, EngineManifestFileName) : null,
            Path.Combine(bundledEngineDir, EngineManifestFileName))
            ?? Path.Combine(bundledEngineDir, EngineManifestFileName);
        var manifest = EngineManifestReader.ReadFile(manifestPath);

        var licensePath = PickExisting(
            engineDir is not null ? Path.Combine(engineDir, LicenseFileName) : null,
            Path.Combine(bundledEngineDir, LicenseFileName),
            Path.Combine(baseDir, LicenseFileName));
        var license = DescribeDocument(
            "llmfit licence (MIT)",
            licensePath,
            "The llmfit LICENSE file was not found beside the engine (expected engine\\LICENSE).");

        var noticesPath = PickExisting(Path.Combine(baseDir, ThirdPartyNoticesFileName));
        var notices = DescribeDocument(
            "Third-party notices",
            noticesPath,
            $"{ThirdPartyNoticesFileName} was not found in the application folder. It is included in the published build.");

        var packageDocuments = PackageDocuments.Select(document => DescribeDocument(
            document.Title,
            PickExisting(Path.Combine(baseDir, "licenses", document.FileName)),
            PublishedDocumentMessage(document.Title))).ToArray();

        return (manifest, license, notices, packageDocuments);
    }

    private static string? PickExisting(params string?[] candidates)
    {
        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
        }
        return null;
    }

    private static AboutDocumentInfo DescribeDocument(string title, string? path, string missingMessage) => new()
    {
        Title = title,
        SourcePath = path,
        MissingMessage = path is null ? missingMessage : null,
    };

    public static async Task<AboutDocumentInfo> ReadDocumentAsync(AboutDocumentInfo document, CancellationToken ct = default)
    {
        if (document.Text is not null || document.SourcePath is not { } path) return document;

        var fileName = Path.GetFileName(path);
        try
        {
            var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(text)
                ? document with { MissingMessage = $"{fileName} is empty." }
                : document with { Text = text };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return document with { MissingMessage = $"Could not read {fileName}. Press Refresh to try again." };
        }
    }
}
