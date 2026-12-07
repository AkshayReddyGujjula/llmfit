using System.Reflection;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>Where the tests find the fake engine, the fixtures and the real engines.</summary>
public static class TestPaths
{
    /// <summary>The fake llmfit, built next to the tests (path baked in at build time).</summary>
    public static string FakeExe { get; } = typeof(TestPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "FakeLlmFitExe").Value!;

    /// <summary>The fixtures copied to the test output folder.</summary>
    public static string Fixtures { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static string RealFixtures { get; } = Path.Combine(Fixtures, "real");

    public static string ModelledFixtures { get; } = Path.Combine(Fixtures, "modelled");

    /// <summary>The llmfit repo root (the folder holding Cargo.toml and llmfit-windows).</summary>
    public static string RepoRoot { get; } = FindRepoRoot();

    /// <summary>llmfit-windows\.</summary>
    public static string AppRoot { get; } = Path.Combine(RepoRoot, "llmfit-windows");

    /// <summary>The engine built from this branch.</summary>
    public static string BuiltEngine { get; } = Path.Combine(RepoRoot, "target", "release", "llmfit.exe");

    /// <summary>The official v1.1.22 Windows binary, used for the compatibility gate.</summary>
    public static string OfficialEngine { get; } = Path.Combine(Path.GetTempPath(), "llmfit-windows-run", "official-v1.1.22",
        "extracted", "llmfit-v1.1.22-x86_64-pc-windows-msvc", "llmfit.exe");

    /// <summary>Scratch for this test run.</summary>
    public static string Scratch { get; } = CreateScratch();

    /// <summary>The full-size captures (not committed), when this machine has them.</summary>
    public static string FullCaptures { get; } = Path.Combine(Path.GetTempPath(), "llmfit-windows-run", "core", "raw-built");

    private static string CreateScratch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "llmfit-windows-run", "core", "test-scratch", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "llmfit-windows")) && File.Exists(Path.Combine(dir.FullName, "Cargo.toml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not find the llmfit repo root above " + AppContext.BaseDirectory);
    }
}
