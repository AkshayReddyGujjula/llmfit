using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.About;

/// <summary>
/// Loads the About page data off the UI thread: gets the engine version through <see cref="EngineHost"/>
/// (<c>EngineHost.Shared.CheckEngineAsync</c>, which runs <c>llmfit --no-dashboard --version</c>), reads
/// <c>engine\engine.json</c>, <c>engine\LICENSE</c> (with fallback to <c>LICENSE</c>), and
/// <c>THIRD-PARTY-NOTICES.txt</c>. Missing or unreadable files always produce clear messages and never crash.
/// </summary>
public static class AboutLoader
{
    public const string EngineManifestFileName = "engine.json";
    public const string LicenseFileName = "LICENSE";
    public const string ThirdPartyNoticesFileName = "THIRD-PARTY-NOTICES.txt";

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
        var baseDir = Path.GetFullPath(appFolder ?? AppContext.BaseDirectory);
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
        var (manifest, license, notices) = await filesTask.ConfigureAwait(false);

        return AboutViewStateBuilder.Build(appVersion, probeStatus, manifest, license, notices);
    }

    private static (EngineManifestReader.ReadResult Manifest, AboutDocumentInfo License, AboutDocumentInfo Notices)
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
        var license = ReadDocument(
            "llmfit licence (MIT)",
            licensePath,
            "The llmfit LICENSE file was not found beside the engine (expected engine\\LICENSE).");

        var noticesPath = PickExisting(Path.Combine(baseDir, ThirdPartyNoticesFileName));
        var notices = ReadDocument(
            "Third-party notices",
            noticesPath,
            $"{ThirdPartyNoticesFileName} was not found in the application folder. It is included in the published build.");

        return (manifest, license, notices);
    }

    private static string? PickExisting(params string?[] candidates)
    {
        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
        }
        return null;
    }

    private static AboutDocumentInfo ReadDocument(string title, string? path, string missingMessage)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new AboutDocumentInfo
            {
                Title = title,
                MissingMessage = missingMessage,
            };
        }

        try
        {
            var text = File.ReadAllText(path).Trim();
            if (text.Length == 0)
            {
                return new AboutDocumentInfo
                {
                    Title = title,
                    SourcePath = path,
                    MissingMessage = $"{Path.GetFileName(path)} is empty.",
                };
            }
            return new AboutDocumentInfo
            {
                Title = title,
                Text = text,
                SourcePath = path,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AboutDocumentInfo
            {
                Title = title,
                SourcePath = path,
                MissingMessage = $"Could not read {Path.GetFileName(path)} ({ex.Message}).",
            };
        }
    }
}
