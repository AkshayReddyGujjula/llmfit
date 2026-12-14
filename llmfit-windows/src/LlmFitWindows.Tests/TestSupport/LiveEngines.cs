using System.Security.Cryptography;
using LlmFitWindows.Core.ViewState.About;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>
/// The real engine the live and parity tests use: the exe the app ships, <c>engine\llmfit.exe</c>, and no other (no
/// environment variable and no other build can take its place). Its SHA-256 must be the one in <c>engine.json</c>. In a
/// normal run a missing engine makes its tests show as skipped, with the reason and the path. In a release run
/// (<see cref="ReleaseVariable"/>=1) nothing is skipped: the tests run and fail when the engine is missing.
/// </summary>
public static class LiveEngines
{
    public const string ReleaseVariable = "LLMFIT_WINDOWS_RELEASE";

    public static bool IsRelease =>
        Environment.GetEnvironmentVariable(ReleaseVariable) is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

    /// <summary>Why the live tests are skipped, or null when they run.</summary>
    public static string? SkipReason() => IsRelease || File.Exists(TestPaths.ShippedEngine)
        ? null
        : $"Skipped: the llmfit engine is not at {TestPaths.ShippedEngine}. Run tools\\fetch-official-engine.ps1. "
          + $"A release run ({ReleaseVariable}=1) fails instead.";

    /// <summary>The engine's path, failing the test when it is missing or is not the exe engine.json describes.</summary>
    public static string Require()
    {
        Assert.True(File.Exists(TestPaths.ShippedEngine), $"The llmfit engine is not at {TestPaths.ShippedEngine}. Run tools\\fetch-official-engine.ps1.");
        Assert.True(Hash.Value == Manifest.Sha256, $"{TestPaths.ShippedEngine} (SHA-256 {Hash.Value}) is not the exe in engine.json ({Manifest.Sha256}).");
        return TestPaths.ShippedEngine;
    }

    /// <summary>The committed engine.json.</summary>
    public static EngineManifest Manifest
    {
        get
        {
            var read = EngineManifestReader.ReadFile(Path.Combine(TestPaths.AppRoot, "engine", "engine.json"));
            return read.Manifest ?? throw new InvalidOperationException(read.Problem);
        }
    }

    private static readonly Lazy<string> Hash = new(() =>
    {
        using var fs = File.OpenRead(TestPaths.ShippedEngine);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    });
}

/// <summary>A fact that needs the real engine: skipped with the reason when it is missing (see <see cref="LiveEngines"/>).</summary>
public sealed class LiveEngineFactAttribute : FactAttribute
{
    public LiveEngineFactAttribute() => Skip = LiveEngines.SkipReason();
}

/// <summary>The same as <see cref="LiveEngineFactAttribute"/>, for a theory.</summary>
public sealed class LiveEngineTheoryAttribute : TheoryAttribute
{
    public LiveEngineTheoryAttribute() => Skip = LiveEngines.SkipReason();
}

/// <summary>A fact that needs a file kept only on the capture machine: skipped with the reason when it is missing,
/// failing in a release run.</summary>
public sealed class NeedsFileFactAttribute : FactAttribute
{
    public NeedsFileFactAttribute(string what, string pathUnderTemp)
    {
        var path = Path.Combine(Path.GetTempPath(), pathUnderTemp);
        if (!LiveEngines.IsRelease && !File.Exists(path))
            Skip = $"Skipped: {what} is not at {path} (it is kept only on the capture machine). A release run ({LiveEngines.ReleaseVariable}=1) fails instead.";
    }
}
