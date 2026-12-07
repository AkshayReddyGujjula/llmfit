using System.Text.Json;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>One entry of Fixtures\real\manifest.json.</summary>
public sealed record RealFixture(string Name, string Kind, IReadOnlyList<string> Args, int Exit, string Format,
    string? Stdout, string? Stderr, bool Trimmed)
{
    public string? StdoutPath => Stdout is null ? null : Path.Combine(TestPaths.RealFixtures, Stdout);

    public byte[] StdoutBytes => StdoutPath is null ? [] : File.ReadAllBytes(StdoutPath);

    public string StderrText => Stderr is null ? "" : File.ReadAllText(Path.Combine(TestPaths.RealFixtures, Stderr));

    public override string ToString() => Name;
}

/// <summary>Reads the real fixtures' manifest.</summary>
public static class Fixtures
{
    private static readonly Lazy<IReadOnlyList<RealFixture>> AllReal = new(LoadReal);

    public static IReadOnlyList<RealFixture> Real => AllReal.Value;

    public static RealFixture Get(string name) => Real.Single(f => f.Name == name);

    public static byte[] Bytes(string name) => Get(name).StdoutBytes;

    /// <summary>xunit data: every real fixture name, optionally only those of one command kind and exit code.</summary>
    public static TheoryData<string> Names(string? kind = null, int? exit = null)
    {
        var data = new TheoryData<string>();
        foreach (var f in Real.Where(f => (kind is null || f.Kind == kind) && (exit is null || f.Exit == exit))) data.Add(f.Name);
        return data;
    }

    private static IReadOnlyList<RealFixture> LoadReal()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, "manifest.json")));
        return doc.RootElement.GetProperty("fixtures").EnumerateArray().Select(e => new RealFixture(
            e.GetProperty("name").GetString()!,
            e.GetProperty("kind").GetString()!,
            e.GetProperty("args").EnumerateArray().Select(a => a.GetString()!).ToList(),
            e.GetProperty("exit").GetInt32(),
            e.GetProperty("format").GetString()!,
            e.TryGetProperty("stdout", out var o) ? o.GetString() : null,
            e.TryGetProperty("stderr", out var s) ? s.GetString() : null,
            e.TryGetProperty("trimmed", out var t) && t.GetBoolean())).ToList();
    }
}
