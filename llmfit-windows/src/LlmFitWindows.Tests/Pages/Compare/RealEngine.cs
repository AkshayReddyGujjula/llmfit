using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Compare;

/// <summary>The real llmfit for "same numbers as llmfit" tests on Compare and Plan. Only safe, read-only commands
/// (diff, plan, concurrency, storage, fit) are run. Tests return early when no engine is present.</summary>
internal static partial class RealEngine
{
    /// <summary>Fixed hardware for parity runs, so llmfit's text and JSON runs see the same machine even while the
    /// laptop's free RAM changes between them.</summary>
    public static readonly GlobalOptions Pinned = new() { Memory = "16G", Ram = "32G", CpuCores = 8 };

    public static string[] PinnedArgs => [.. Pinned.ToArgs()];

    public static string? Find()
    {
        var env = Environment.GetEnvironmentVariable(EngineLocator.OverrideVariable);
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        var bundled = Path.Combine(TestPaths.AppRoot, "engine", "llmfit.exe");
        if (File.Exists(bundled)) return bundled;
        return File.Exists(TestPaths.BuiltEngine) ? TestPaths.BuiltEngine : null;
    }

    private static readonly string[] Allowed = ["diff", "plan", "concurrency", "storage", "fit"];

    /// <summary>Runs llmfit and returns its stdout with colour codes removed. Asserts exit 0.</summary>
    public static async Task<string> TextAsync(string exe, params string[] args)
    {
        Assert.Contains(args.First(a => !a.StartsWith("--", StringComparison.Ordinal)), Allowed);
        Assert.DoesNotContain(args, a => a.Contains("share", StringComparison.OrdinalIgnoreCase));
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        psi.ArgumentList.Add("--no-dashboard");
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["CLICOLOR"] = "0";
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
        var stderr = p.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            throw;
        }
        var err = await stderr;
        Assert.True(p.ExitCode == 0, $"llmfit {string.Join(' ', args)} exited {p.ExitCode}: {err}");
        return Ansi().Replace(await stdout, "");
    }

    public static IReadOnlyList<string> Lines(string text) => text.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).ToList();

    /// <summary><c>display.rs:491-501</c> <c>truncate_to_width</c>.</summary>
    public static string Truncate(string s, int width)
    {
        var runes = s.EnumerateRunes().ToList();
        if (runes.Count <= width) return s;
        return string.Concat(runes.Take(width - 3).Select(r => r.ToString())) + "...";
    }

    [GeneratedRegex("\u001b\\[[0-9;]*[A-Za-z]")]
    private static partial Regex Ansi();
}
