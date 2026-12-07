using System.Security.Cryptography;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>
/// The real engines the live tests use, and how a missing one is reported. In a normal run a missing engine (or the
/// scratch capture) makes its tests show as skipped, with the reason and the path. In a release run
/// (<see cref="ReleaseVariable"/>=1) nothing is skipped: the tests run and fail when an engine is missing, and the
/// official engine must be exactly the published v1.1.22 Windows binary (<see cref="OfficialSha256"/>).
/// </summary>
public static class LiveEngines
{
    public const string ReleaseVariable = "LLMFIT_WINDOWS_RELEASE";

    /// <summary>SHA-256 of llmfit.exe in the official llmfit-v1.1.22-x86_64-pc-windows-msvc.zip release.</summary>
    public const string OfficialSha256 = "B9B25857B9B95772640605C878AC32F5356B0A1F1827DF0A9A840ABA8388F60A";

    public static bool IsRelease =>
        Environment.GetEnvironmentVariable(ReleaseVariable) is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

    public static string PathFor(string engine) => engine switch
    {
        "built" => TestPaths.BuiltEngine,
        "official" => TestPaths.OfficialEngine,
        _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "built or official"),
    };

    /// <summary>Why tests needing <paramref name="engines"/> are skipped, or null when they run.</summary>
    public static string? SkipReason(params string[] engines)
    {
        if (IsRelease) return null;
        var missing = engines.Where(e => !File.Exists(PathFor(e))).ToList();
        return missing.Count == 0
            ? null
            : "Skipped: " + string.Join("; ", missing.Select(e => $"the {e} llmfit engine is not at {PathFor(e)}"))
              + $". A release run ({ReleaseVariable}=1) fails instead.";
    }

    /// <summary>The engine's path, failing the test when it is missing, and, for the official engine, when it is not
    /// the published v1.1.22 binary.</summary>
    public static string Require(string engine)
    {
        var path = PathFor(engine);
        Assert.True(File.Exists(path), $"The {engine} llmfit engine is not at {path}.");
        if (engine == "official")
        {
            using var fs = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(fs));
            Assert.True(hash == OfficialSha256, $"{path} is not the official llmfit v1.1.22 binary (SHA-256 {hash}).");
        }
        return path;
    }
}

/// <summary>A fact that needs real engines: skipped with the reason when one is missing (see <see cref="LiveEngines"/>).</summary>
public sealed class LiveEngineFactAttribute : FactAttribute
{
    public LiveEngineFactAttribute(params string[] engines)
    {
        if (LiveEngines.SkipReason(engines) is { } why) Skip = why;
    }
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
