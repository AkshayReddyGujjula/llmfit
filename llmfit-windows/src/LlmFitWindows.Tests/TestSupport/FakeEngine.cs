using System.Diagnostics;
using System.Text.Json;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>Every test that starts a process (fake or real) is in this collection, so they run one at a time:
/// stable timings for timeout and cancel tests, low memory use, and safe use of process-wide environment
/// variables that the fake reads.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessCollection
{
    public const string Name = "processes";
}

/// <summary>
/// Drives the fake llmfit. A scenario is written to a file and named by FAKE_LLMFIT_SCENARIO for the duration
/// of the test. The laptop guard: <see cref="Runner"/> always runs the fake by its explicit path and checks that
/// it is the fake before every use.
/// </summary>
public sealed class FakeEngine : IDisposable
{
    private readonly string? _oldScenario = Environment.GetEnvironmentVariable("FAKE_LLMFIT_SCENARIO");
    private readonly string? _oldFixtures = Environment.GetEnvironmentVariable("FAKE_LLMFIT_FIXTURES");
    private readonly string? _oldVersion = Environment.GetEnvironmentVariable("FAKE_LLMFIT_VERSION");
    private readonly string? _oldModels = Environment.GetEnvironmentVariable("LLMFIT_MODELS_DIR");

    public string Dir { get; } = Path.Combine(TestPaths.Scratch, "fake-" + Guid.NewGuid().ToString("N")[..8]);

    public string LogFile => Path.Combine(Dir, "log.txt");

    public FakeEngine()
    {
        Directory.CreateDirectory(Dir);
        AssertIsFake(TestPaths.FakeExe);
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_SCENARIO", null);
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_FIXTURES", TestPaths.Fixtures);
        Environment.SetEnvironmentVariable("LLMFIT_MODELS_DIR", Dir); // never the models of the PC the tests run on
        ClearFixtureModeVariables();
    }

    /// <summary>The fake's exe, checked to be the fake.</summary>
    public static string Exe
    {
        get
        {
            AssertIsFake(TestPaths.FakeExe);
            return TestPaths.FakeExe;
        }
    }

    /// <summary>Plays this scenario on the next runs. Steps use the keys the fake understands.</summary>
    public FakeEngine Scenario(object scenario)
    {
        var path = Path.Combine(Dir, "scenario-" + Guid.NewGuid().ToString("N")[..6] + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(scenario));
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_SCENARIO", path);
        return this;
    }

    /// <summary>Plays a scenario per llmfit command at once: <c>run --server</c> prints what llmfit and llama-server
    /// print and keeps running (with a child, as llmfit has llama-server), <c>bench</c> plays <paramref name="bench"/>.</summary>
    public FakeEngine ServerAndBench(object bench, int port = 8080, int listenAfterMs = 0, int? serverEndsAfterMs = null)
    {
        var steps = new List<object>
        {
            new { @out = $"Starting llama-server on port {port} with C:\\models\\a.gguf...\n" },
            new { sleep_ms = listenAfterMs },
            new { err = $"main: server is listening on http://127.0.0.1:{port} - starting the main loop\n" },
        };
        steps.Add(serverEndsAfterMs is { } ms ? new { sleep_ms = ms } : new { hang = true });
        return Scenario(new
        {
            by_command = new { run = new { log = LogFile, spawn_child = serverEndsAfterMs is null, steps, exit = serverEndsAfterMs is null ? 0 : 1 }, bench },
        });
    }

    /// <summary>Plays fixtures from the manifests under Fixtures\ (the default).</summary>
    public FakeEngine Fixtures()
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_SCENARIO", null);
        return this;
    }

    public FakeEngine Version(string versionLine)
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_VERSION", versionLine);
        return this;
    }

    /// <summary>Delays the fake's answer to "--version" (a slow first version check).</summary>
    public FakeEngine VersionDelay(int ms)
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_VERSION_DELAY_MS", ms.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return this;
    }

    /// <summary>Plays one fixture by id ("download/success", "fit-n5"), whatever the arguments.</summary>
    public FakeEngine Case(string? caseId)
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_CASE", caseId);
        return this;
    }

    /// <summary>Delay between stdout lines (slow progress), overriding the fixture's own.</summary>
    public FakeEngine LineDelay(int ms)
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_LINE_DELAY_MS", ms.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return this;
    }

    /// <summary>After playing the fixture, wait to be killed (a hang, or a server that keeps running).</summary>
    public FakeEngine HangAfter(bool on = true)
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_HANG", on ? "1" : null);
        return this;
    }

    /// <summary>Start a sleeping child first, so tests can check that Stop and Cancel kill the whole tree.</summary>
    public FakeEngine SpawnChild(bool on = true)
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_SPAWN_CHILD", on ? "1" : null);
        return this;
    }

    /// <summary>Log arguments and PIDs to <see cref="LogFile"/> in fixture mode.</summary>
    public FakeEngine Log()
    {
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_LOG", LogFile);
        return this;
    }

    private static readonly string[] FixtureModeVariables =
        ["FAKE_LLMFIT_CASE", "FAKE_LLMFIT_LINE_DELAY_MS", "FAKE_LLMFIT_HANG", "FAKE_LLMFIT_SPAWN_CHILD", "FAKE_LLMFIT_LOG",
         "FAKE_LLMFIT_VERSION_DELAY_MS"];

    private static void ClearFixtureModeVariables()
    {
        foreach (var v in FixtureModeVariables) Environment.SetEnvironmentVariable(v, null);
    }

    /// <summary>A runner bound to the fake by explicit path (never the env override or the bundled path).</summary>
    public LlmFitRunner Runner(TimeSpan? timeout = null) => new(Exe, timeout);

    /// <summary>A long-command runner bound to the fake by explicit path. The laptop guard: download, run, bench
    /// and update are only ever started against this.</summary>
    public LongCommandRunner LongRunner()
    {
        var exe = Exe;
        return new LongCommandRunner(() =>
        {
            AssertIsFake(exe);
            return exe;
        });
    }

    /// <summary>An <see cref="EngineHost"/> bound to the fake by explicit path, checked on every call (the same
    /// laptop guard as <see cref="LongRunner"/>). Any llama.cpp folder in the settings counts as there, unless
    /// <paramref name="llamaCppFolder"/> says otherwise. The proxy of this PC is not asked.</summary>
    internal EngineHost Host(Func<EngineDefaults>? defaults = null, TimeSpan? timeout = null, LlamaCppFolder? llamaCppFolder = null,
        WindowsProxy? proxy = null)
    {
        var exe = Exe;
        return new EngineHost(() =>
        {
            AssertIsFake(exe);
            return exe;
        }, defaults, timeout, llamaCppFolder ?? new LlamaCppFolder(_ => true, TimeSpan.FromSeconds(5)),
            proxy ?? new WindowsProxy(_ => null, _ => null, TimeSpan.FromSeconds(5)));
    }

    /// <summary>The fake's log so far. Read with sharing, because the fake may be writing it at the same time.</summary>
    public string[] LogLines()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(LogFile)) return [];
                using var s = new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(s);
                var text = r.ReadToEnd();
                // Only whole lines: the fake may be half way through writing the last one.
                var end = text.LastIndexOf('\n');
                return end < 0 ? [] : text[..end].Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.TrimEnd('\r')).ToArray();
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(25);
            }
        }
    }

    public IReadOnlyList<int> LoggedPids(string prefix) => LogLines()
        .Where(l => l.StartsWith(prefix + " ", StringComparison.Ordinal))
        .Select(l => int.Parse(l[(prefix.Length + 1)..]))
        .ToList();

    public static bool IsRunning(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Waits up to <paramref name="within"/> for a process to be gone.</summary>
    public static bool WaitGone(int pid, TimeSpan within)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < within)
        {
            if (!IsRunning(pid)) return true;
            Thread.Sleep(50);
        }
        return !IsRunning(pid);
    }

    /// <summary>Kills any process the fake logged, so a failing test leaves nothing behind.</summary>
    public void Dispose()
    {
        foreach (var pid in LoggedPids("PID").Concat(LoggedPids("CHILD")))
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (string.Equals(Path.GetFileNameWithoutExtension(p.MainModule?.FileName), "FakeLlmFit", StringComparison.OrdinalIgnoreCase))
                    p.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_SCENARIO", _oldScenario);
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_FIXTURES", _oldFixtures);
        Environment.SetEnvironmentVariable("FAKE_LLMFIT_VERSION", _oldVersion);
        Environment.SetEnvironmentVariable("LLMFIT_MODELS_DIR", _oldModels);
        ClearFixtureModeVariables();
    }

    /// <summary>The laptop guard: long-command tests must never start a real llmfit.</summary>
    public static void AssertIsFake(string exe)
    {
        if (!string.Equals(Path.GetFileName(exe), "FakeLlmFit.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing to run {exe}: tests of download, run, bench and update use only the fake.");
        if (!File.Exists(exe)) throw new FileNotFoundException("The fake llmfit was not built.", exe);
    }
}
