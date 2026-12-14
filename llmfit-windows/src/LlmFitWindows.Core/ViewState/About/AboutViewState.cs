using System.Text.Json;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.About;

/// <summary>Status of a shipped text document (licence or third-party notices).</summary>
public sealed record AboutDocumentInfo
{
    public required string Title { get; init; }
    public string? Text { get; init; }
    public string? SourcePath { get; init; }
    public string? MissingMessage { get; init; }

    public bool IsAvailable => MissingMessage is null && (Text is null ? SourcePath is not null : !string.IsNullOrWhiteSpace(Text));
}

/// <summary>Engine version and build details combining <c>llmfit --version</c> and <c>engine\engine.json</c>.</summary>
public sealed record AboutEngineInfo
{
    public required EngineState ProbeState { get; init; }

    /// <summary>Version reported by <c>llmfit --version</c> (for example "1.1.24"), or null if unavailable.</summary>
    public string? ProbedVersion { get; init; }

    /// <summary>Raw stdout line from <c>llmfit --version</c>, if any.</summary>
    public string? ProbedVersionRaw { get; init; }

    /// <summary>Plain error or status note from probing the engine (missing, broken, too old).</summary>
    public string? ProbeMessage { get; init; }

    /// <summary>Version recorded in <c>engine\engine.json</c>, or null if missing.</summary>
    public string? ManifestVersion { get; init; }

    /// <summary>Why <c>engine\engine.json</c> could not be read, or null when loaded.</summary>
    public string? ManifestProblem { get; init; }

    /// <summary>True when both <c>llmfit --version</c> and <c>engine.json</c> reported a version and they differ.</summary>
    public bool VersionsDisagree { get; init; }

    /// <summary>Headline summary of the engine version (shows both when they disagree).</summary>
    public required string VersionSummary { get; init; }

    /// <summary>Signer, release commit, SHA-256 and download address from <c>engine\engine.json</c>, one per line,
    /// for the closed "Engine details" part. Null when there is nothing to show.</summary>
    public string? Details { get; init; }
}

/// <summary>Immutable view state for the About page.</summary>
public sealed record AboutViewState
{
    public const string AuthorCreditLine = "llmfit by Alex Jones";
    public const string UnofficialNoticeLine = "This is not an official llmfit project.";
    public const string AppDescriptionLine = "A native Windows interface for llmfit.";

    public required bool IsLoading { get; init; }
    public required string ProductName { get; init; }
    public required string AppVersion { get; init; }
    public required string AuthorCredit { get; init; }
    public required string RepoUrl { get; init; }
    public required string UnofficialNotice { get; init; }
    public required AboutEngineInfo Engine { get; init; }
    public required AboutDocumentInfo License { get; init; }
    public required AboutDocumentInfo ThirdPartyNotices { get; init; }
    public IReadOnlyList<AboutDocumentInfo> PackageDocuments { get; init; } = [];
}

/// <summary>Builds <see cref="AboutViewState"/> from live probe/files or UI walk state JSON.</summary>
public static class AboutViewStateBuilder
{
    public const string MissingValue = "-";

    public static AboutViewState Loading(string appVersion) => new()
    {
        IsLoading = true,
        ProductName = ProductInfo.ProductName,
        AppVersion = NormalizeVersion(appVersion),
        AuthorCredit = AboutViewState.AuthorCreditLine,
        RepoUrl = ProductInfo.LlmFitRepoUrl,
        UnofficialNotice = AboutViewState.UnofficialNoticeLine,
        Engine = new AboutEngineInfo
        {
            ProbeState = EngineState.Missing,
            VersionSummary = "Checking engine version...",
        },
        License = new AboutDocumentInfo { Title = "llmfit licence (MIT)" },
        ThirdPartyNotices = new AboutDocumentInfo { Title = "Third-party notices" },
    };

    public static AboutViewState LoadFailed(string appVersion, string message) => new()
    {
        IsLoading = false,
        ProductName = ProductInfo.ProductName,
        AppVersion = NormalizeVersion(appVersion),
        AuthorCredit = AboutViewState.AuthorCreditLine,
        RepoUrl = ProductInfo.LlmFitRepoUrl,
        UnofficialNotice = AboutViewState.UnofficialNoticeLine,
        Engine = new AboutEngineInfo
        {
            ProbeState = EngineState.Broken,
            ProbeMessage = string.IsNullOrWhiteSpace(message)
                ? "Could not load engine version and licence files."
                : message.Trim(),
            VersionSummary = "Could not load version details",
        },
        License = new AboutDocumentInfo
        {
            Title = "llmfit licence (MIT)",
            MissingMessage = "Could not load the llmfit LICENSE file. Press Refresh to try again.",
        },
        ThirdPartyNotices = new AboutDocumentInfo
        {
            Title = "Third-party notices",
            MissingMessage = "Could not load THIRD-PARTY-NOTICES.txt. Press Refresh to try again.",
        },
    };

    public static AboutViewState Build(
        string appVersion,
        EngineStatus probeStatus,
        EngineManifestReader.ReadResult manifestResult,
        AboutDocumentInfo license,
        AboutDocumentInfo notices,
        IReadOnlyList<AboutDocumentInfo> packageDocuments)
    {
        var engine = BuildEngineInfo(probeStatus, manifestResult);
        return new AboutViewState
        {
            IsLoading = false,
            ProductName = ProductInfo.ProductName,
            AppVersion = NormalizeVersion(appVersion),
            AuthorCredit = AboutViewState.AuthorCreditLine,
            RepoUrl = ProductInfo.LlmFitRepoUrl,
            UnofficialNotice = AboutViewState.UnofficialNoticeLine,
            Engine = engine,
            License = license,
            ThirdPartyNotices = notices,
            PackageDocuments = packageDocuments,
        };
    }

    public static AboutEngineInfo BuildEngineInfo(EngineStatus probeStatus, EngineManifestReader.ReadResult manifestResult)
    {
        var probedVer = probeStatus.Version?.ToString();
        var manifest = manifestResult.Manifest;
        var manifestVer = NormalizeManifestVersion(manifest?.Version);

        var disagree = !string.IsNullOrWhiteSpace(probedVer)
            && !string.IsNullOrWhiteSpace(manifestVer)
            && !string.Equals(probedVer, manifestVer, StringComparison.OrdinalIgnoreCase);

        string versionSummary;
        if (disagree)
        {
            versionSummary = $"llmfit --version reports {probedVer}. engine.json records {manifestVer}.";
        }
        else if (!string.IsNullOrWhiteSpace(probedVer))
        {
            versionSummary = manifest is { IsOfficialRelease: true } && manifestVer is not null
                ? $"Powered by llmfit {probedVer}, official release by Alex Jones (MIT)"
                : $"Powered by llmfit {probedVer} by Alex Jones (MIT)";
        }
        else if (!string.IsNullOrWhiteSpace(manifestVer))
        {
            versionSummary = probeStatus.State == EngineState.Missing
                ? $"Engine not found (engine.json records {manifestVer})"
                : $"engine.json records {manifestVer}";
        }
        else
        {
            versionSummary = probeStatus.State switch
            {
                EngineState.Missing => "Engine not found",
                EngineState.Broken => "Engine did not report its version",
                EngineState.TooOld => "Engine version is too old",
                _ => MissingValue,
            };
        }

        // engine.json describes another exe when the versions differ, and nothing at all when the exe is missing or does
        // not answer, so its signer and hashes are not shown then.
        if (disagree || probeStatus.State != EngineState.Ready) manifest = null;
        var details = new List<string>();
        void Detail(string label, string? value) { if (value is not null) details.Add($"{label}: {value}"); }
        Detail("Signed by", manifest?.Signer);
        Detail("Release commit", manifest?.Commit);
        Detail("llmfit.exe SHA-256", manifest?.Sha256);
        Detail("Downloaded from", manifest?.AssetUrl);

        return new AboutEngineInfo
        {
            ProbeState = probeStatus.State,
            ProbedVersion = probedVer,
            ProbedVersionRaw = probeStatus.VersionText,
            ProbeMessage = string.IsNullOrWhiteSpace(probeStatus.Message) ? null : probeStatus.Message,
            ManifestVersion = manifestVer,
            ManifestProblem = manifestResult.Problem,
            VersionsDisagree = disagree,
            VersionSummary = versionSummary,
            Details = details.Count == 0 ? null : string.Join('\n', details),
        };
    }

    /// <summary>Builds a deterministic state for UI walk JSON files. Null data produces
    /// a valid filled fallback state so the page renders cleanly without running llmfit.</summary>
    public static AboutViewState FromStateData(JsonElement? data, string defaultAppVersion = "1.0.0")
    {
        if (data is null || data.Value.ValueKind != JsonValueKind.Object)
        {
            return DefaultToolState(defaultAppVersion);
        }

        var root = data.Value;
        var appVersion = GetString(root, "appVersion") ?? defaultAppVersion;
        var (probeStatus, manifestResult) = EngineFromStateData(root);

        var licenseText = GetString(root, "licenseText");
        var license = new AboutDocumentInfo
        {
            Title = "llmfit licence (MIT)",
            Text = licenseText,
            SourcePath = licenseText is not null ? "engine\\LICENSE" : null,
            MissingMessage = licenseText is null
                ? GetString(root, "licenseMissingMessage") ?? "The llmfit LICENSE file was not found beside the engine."
                : null,
        };

        var noticesText = GetString(root, "noticesText");
        var notices = new AboutDocumentInfo
        {
            Title = "Third-party notices",
            Text = noticesText,
            SourcePath = noticesText is not null ? "THIRD-PARTY-NOTICES.txt" : null,
            MissingMessage = noticesText is null
                ? GetString(root, "noticesMissingMessage") ?? "THIRD-PARTY-NOTICES.txt was not found in the application folder."
                : null,
        };

        root.TryGetProperty("packageDocuments", out var documents);
        return Build(appVersion, probeStatus, manifestResult, license, notices, PackageDocumentsFromStateData(documents));
    }

    private static AboutDocumentInfo[] PackageDocumentsFromStateData(JsonElement documents) =>
        AboutLoader.PackageDocuments.Select(document =>
        {
            var text = documents.ValueKind == JsonValueKind.Object ? GetString(documents, document.FileName) : null;
            return new AboutDocumentInfo
            {
                Title = document.Title,
                Text = text,
                MissingMessage = text is null ? AboutLoader.PublishedDocumentMessage(document.Title) : null,
            };
        }).ToArray();

    /// <summary>The engine part of a UI walk state: probeState, probedVersion, probeMessage, manifest and
    /// manifestProblem. The Updates page's states use the same names.</summary>
    public static (EngineStatus Status, EngineManifestReader.ReadResult Manifest) EngineFromStateData(JsonElement root)
    {
        var probeState = EngineState.Ready;
        if (GetString(root, "probeState") is { } ps && Enum.TryParse<EngineState>(ps, ignoreCase: true, out var parsedState))
        {
            probeState = parsedState;
        }

        var probedVersionText = GetString(root, "probedVersion");
        var probedVersion = probedVersionText is not null ? EngineVersion.TryParse(probedVersionText) : null;
        var probeStatus = new EngineStatus
        {
            State = probeState,
            ExePath = GetString(root, "engineExePath") ?? "engine\\llmfit.exe",
            Version = probedVersion,
            VersionText = GetString(root, "probedVersionRaw") ?? (probedVersion is not null ? $"llmfit {probedVersion}" : null),
            Message = GetString(root, "probeMessage") ?? "",
        };

        EngineManifestReader.ReadResult manifestResult;
        if (root.TryGetProperty("manifest", out var manifestEl) && manifestEl.ValueKind == JsonValueKind.Object)
        {
            manifestResult = new EngineManifestReader.ReadResult(
                EngineManifestReader.FromElement(manifestEl),
                "engine\\engine.json",
                null);
        }
        else
        {
            manifestResult = new EngineManifestReader.ReadResult(
                null,
                "engine\\engine.json",
                GetString(root, "manifestProblem"));
        }

        return (probeStatus, manifestResult);
    }

    private static AboutViewState DefaultToolState(string appVersion)
    {
        var probe = new EngineStatus
        {
            State = EngineState.Ready,
            ExePath = "engine\\llmfit.exe",
            Version = EngineVersion.TryParse("1.1.24"),
            VersionText = "llmfit 1.1.24",
            Message = "",
        };
        var manifest = new EngineManifestReader.ReadResult(
            new EngineManifest
            {
                Version = "1.1.24",
                Tag = "v1.1.24",
                Commit = "bfb9fc49940a4a86ae4a548e89a707dfaf1514fd",
                Source = EngineManifest.OfficialRelease,
                Signer = "SignPath Foundation",
            },
            "engine\\engine.json",
            null);
        var license = new AboutDocumentInfo
        {
            Title = "llmfit licence (MIT)",
            Text = FullMitLicenseText,
            SourcePath = "engine\\LICENSE",
        };
        var notices = new AboutDocumentInfo
        {
            Title = "Third-party notices",
            Text = "THIRD-PARTY NOTICES\n\nThis app is a Windows interface for llmfit. This is not an official llmfit project.",
            SourcePath = "THIRD-PARTY-NOTICES.txt",
        };
        return Build(appVersion, probe, manifest, license, notices, PackageDocumentsFromStateData(default));
    }

    internal const string FullMitLicenseText =
        "MIT License\n\n"
        + "Copyright (c) 2026 Alex Jones\n\n"
        + "Permission is hereby granted, free of charge, to any person obtaining a copy\n"
        + "of this software and associated documentation files (the \"Software\"), to deal\n"
        + "in the Software without restriction, including without limitation the rights\n"
        + "to use, copy, modify, merge, publish, distribute, sublicense, and/or sell\n"
        + "copies of the Software, and to permit persons to whom the Software is\n"
        + "furnished to do so, subject to the following conditions:\n\n"
        + "The above copyright notice and this permission notice shall be included in all\n"
        + "copies or substantial portions of the Software.\n\n"
        + "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\n"
        + "IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\n"
        + "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\n"
        + "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\n"
        + "LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\n"
        + "OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\n"
        + "SOFTWARE.";

    private static string NormalizeVersion(string? version) =>
        string.IsNullOrWhiteSpace(version) ? MissingValue : version.Trim();

    private static string? NormalizeManifestVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parsed = EngineVersion.TryParse(raw);
        return parsed is not null ? parsed.ToString() : raw.Trim();
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
}
