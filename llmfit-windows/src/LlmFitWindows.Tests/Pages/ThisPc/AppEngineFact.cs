using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>
/// A fact that needs the llmfit engine the app itself would run. It is skipped with a visible reason when this
/// machine has none, so a run without one can never report the parity gate as passed while testing nothing. In a
/// release run (<see cref="LiveEngines.ReleaseVariable"/>=1) it is not skipped: the test runs and fails with the
/// missing path. xUnit v2 has no dynamic skip, so the decision is made at discovery, where a fact's Skip is read.
/// </summary>
public sealed class AppEngineFactAttribute : FactAttribute
{
    public AppEngineFactAttribute()
    {
        if (AppEngine.Path is not null || LiveEngines.IsRelease) return;
        Skip = "Skipped: no llmfit engine for the app on this machine (LLMFIT_WINDOWS_ENGINE, "
               + "llmfit-windows\\engine\\llmfit.exe and target\\release\\llmfit.exe are all missing). "
               + $"A release run ({LiveEngines.ReleaseVariable}=1) fails instead.";
    }
}

/// <summary>Finds the llmfit engine the app would run, for the live parity tests.</summary>
public static class AppEngine
{
    /// <summary>LLMFIT_WINDOWS_ENGINE when it points at a file, else the bundled engine, else the built one, else null.</summary>
    public static string? Path
    {
        get
        {
            var env = Environment.GetEnvironmentVariable(EngineLocator.OverrideVariable);
            if (!string.IsNullOrWhiteSpace(env) && File.Exists(env.Trim().Trim('"')))
                return System.IO.Path.GetFullPath(env.Trim().Trim('"'));

            var bundled = System.IO.Path.Combine(TestPaths.AppRoot, "engine", "llmfit.exe");
            if (File.Exists(bundled)) return bundled;

            return File.Exists(TestPaths.BuiltEngine) ? TestPaths.BuiltEngine : null;
        }
    }

    /// <summary>The engine path; a clear failure when this test was not skipped and there is still none.</summary>
    public static string Require() =>
        Path ?? throw new InvalidOperationException(
            "No llmfit engine for the app on this machine: LLMFIT_WINDOWS_ENGINE, llmfit-windows\\engine\\llmfit.exe "
            + $"and target\\release\\llmfit.exe are all missing. A release run ({LiveEngines.ReleaseVariable}=1) fails "
            + "instead of skipping.");
}
