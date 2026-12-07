using System.Diagnostics;
using System.Text.Json;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>The fake itself: it must replay every fixture exactly (stdout bytes, stderr bytes, exit code), by case
/// name and, for the real fixtures, by the app's own arguments.</summary>
[Collection(ProcessCollection.Name)]
public sealed class FakeLlmFitTests
{
    public static TheoryData<string> AllCases
    {
        get
        {
            var d = new TheoryData<string>();
            foreach (var f in Fixtures.Real) d.Add("real/" + f.Name);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestPaths.ModelledFixtures, "manifest.json")));
            foreach (var e in doc.RootElement.EnumerateArray())
                d.Add($"{e.GetProperty("command").GetString()}/{e.GetProperty("case").GetString()}");
            return d;
        }
    }

    [Theory]
    [MemberData(nameof(AllCases))]
    public async Task ReplaysEveryFixtureExactly(string caseId)
    {
        var (stdoutPath, stderrPath, exit, cancelled) = Expected(caseId);
        using var fake = new FakeEngine().Fixtures().Case(caseId).LineDelay(0);
        var (code, stdout, stderr) = await RunFake(["--no-dashboard", "anything", "--json"], killAfterOutput: cancelled);
        Assert.Equal(stdoutPath is null ? [] : File.ReadAllBytes(stdoutPath), stdout);
        Assert.Equal(stderrPath is null ? [] : File.ReadAllBytes(stderrPath), stderr);
        if (!cancelled) Assert.Equal(exit, code);
    }

    [Fact]
    public async Task MatchesTheAppsArguments_InAnyOrder_WithOrWithoutEquals()
    {
        using var fake = new FakeEngine().Fixtures();
        var a = await RunFake(["--no-dashboard", "plan", "--context=4096", "--json", "--", "Qwen/Qwen2.5-7B-Instruct"]);
        var b = await RunFake(["plan", "Qwen/Qwen2.5-7B-Instruct", "--context", "4096", "--json", "--no-dashboard"]);
        Assert.Equal(0, a.Code);
        Assert.Equal(a.Stdout, b.Stdout);
        Assert.Equal(File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, "plan.json")), a.Stdout);
    }

    [Fact]
    public async Task SlowProgress_StreamsLineByLine()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/progress").LineDelay(150);
        var psi = Psi(["download", "x"]);
        using var p = Process.Start(psi)!;
        var first = await p.StandardOutput.ReadLineAsync();
        var sw = Stopwatch.StartNew();
        var second = await p.StandardOutput.ReadLineAsync();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(sw.ElapsedMilliseconds >= 100, $"lines came {sw.ElapsedMilliseconds} ms apart");
        p.Kill(entireProcessTree: true);
        await p.WaitForExitAsync();
    }

    [Fact]
    public async Task VersionLine_IsConfigurable()
    {
        using var fake = new FakeEngine().Fixtures().Version("llmfit 9.9.9");
        var (code, stdout, _) = await RunFake(["--no-dashboard", "--version"]);
        Assert.Equal(0, code);
        Assert.Equal("llmfit 9.9.9\n", System.Text.Encoding.UTF8.GetString(stdout));
    }

    private static (string? Stdout, string? Stderr, int Exit, bool Cancelled) Expected(string caseId)
    {
        if (caseId.StartsWith("real/", StringComparison.Ordinal))
        {
            var f = Fixtures.Get(caseId[5..]);
            return (f.StdoutPath, f.Stderr is null ? null : Path.Combine(TestPaths.RealFixtures, f.Stderr), f.Exit, false);
        }
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestPaths.ModelledFixtures, "manifest.json")));
        var e = doc.RootElement.EnumerateArray().Single(x =>
            $"{x.GetProperty("command").GetString()}/{x.GetProperty("case").GetString()}" == caseId);
        string? P(string name) => e.GetProperty(name).ValueKind == JsonValueKind.String
            ? Path.Combine(TestPaths.ModelledFixtures, e.GetProperty(name).GetString()!) : null;
        return (P("stdout"), P("stderr"), e.GetProperty("exitCode").GetInt32(), e.GetProperty("endsWith").GetString() == "cancelled");
    }

    private static ProcessStartInfo Psi(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(FakeEngine.Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Runs the fake and returns its exit code and raw bytes. With <paramref name="killAfterOutput"/>, the
    /// case waits to be killed (a running server), so it is killed once its output is complete.</summary>
    private static async Task<(int Code, byte[] Stdout, byte[] Stderr)> RunFake(IEnumerable<string> args, bool killAfterOutput = false)
    {
        using var p = Process.Start(Psi(args))!;
        var outMs = new MemoryStream();
        var errMs = new MemoryStream();
        var o = p.StandardOutput.BaseStream.CopyToAsync(outMs);
        var e = p.StandardError.BaseStream.CopyToAsync(errMs);
        if (killAfterOutput)
        {
            await Task.Delay(1500);
            p.Kill(entireProcessTree: true);
        }
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await Task.WhenAll(o, e).WaitAsync(TimeSpan.FromSeconds(10));
        return (p.ExitCode, outMs.ToArray(), errMs.ToArray());
    }
}
