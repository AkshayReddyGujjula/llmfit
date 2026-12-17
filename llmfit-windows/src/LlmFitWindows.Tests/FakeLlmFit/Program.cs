using System.Diagnostics;
using System.Text;
using System.Text.Json;

// A stand-in for llmfit.exe, used only by the tests. Never shipped.
//
// Two ways to drive it:
//
// 1. Scenario file: the environment variable FAKE_LLMFIT_SCENARIO names a JSON file:
//    {
//      "log": "<file>",            // receives "ARGS a|b|c", "PID n" and "CHILD n" lines
//      "log_env": ["NAME"],         // also logs "ENV NAME=value" or "ENV NAME unset" for each name
//      "spawn_child": true,         // start a sleeping child (inherits nothing) and log its PID
//      "steps": [                   // played in order
//        { "out": "text" },         // write to stdout (UTF-8, flushed)
//        { "out_file": "<path>" },  // write a file's bytes to stdout
//        { "err": "text" },         // write to stderr
//        { "sleep_ms": 200 },       // wait
//        { "rubbish_bytes": 3000000 }, // write that much non-JSON to stdout
//        { "repeat": { "text": "x", "times": 1000, "err": true } }, // write a text many times; without "times" until killed
//        { "half_file": "<path>" }, // write the first half of a file (a cut-off document)
//        { "save": { "path": "C:\\m\\a.gguf", "text": "x" } }, // as llmfit: write a.gguf.part, then move it over a.gguf
//        { "hang": true }           // sleep for ten minutes (a hang; the test must kill it)
//      ],
//      "exit": 0                    // exit code at the end
//    }
//    or {"by_command": {"run": {...}, "bench": {...}}}: one such object per llmfit command, for tests where two run.
//
// 2. Fixture playback (no scenario): FAKE_LLMFIT_FIXTURES names a folder; every manifest.json under it is read
//    (the real fixtures' {"fixtures":[...]} and the modelled fixtures' bare array). The fake plays the entry named
//    by FAKE_LLMFIT_CASE ("download/success", "fit-n5"), else the entry whose arguments match (ignoring
//    --no-dashboard, --json, "--", --name=value splitting and order): stdout (line by line with the entry's delay,
//    or FAKE_LLMFIT_LINE_DELAY_MS), then stderr, then the exit code. A case that ends "cancelled", or any case with
//    FAKE_LLMFIT_HANG=1, then waits to be killed. FAKE_LLMFIT_LOG logs arguments and PIDs; FAKE_LLMFIT_SPAWN_CHILD=1
//    starts a sleeping child first (to test that Stop kills the tree).
//    "--version" prints FAKE_LLMFIT_VERSION, default "llmfit 1.1.24", in both modes; a scenario with
//    "answers_version": true plays its steps for "--version" instead (to test a broken version answer).
//    FAKE_LLMFIT_VERSION_DELAY_MS delays the "--version" answer (a slow first version check).

if (args.Length > 0 && args[0] == "--child-sleep")
{
    Thread.Sleep(TimeSpan.FromMinutes(10));
    return 0;
}

var stdout = Console.OpenStandardOutput();
var stderr = Console.OpenStandardError();

void Out(Stream s, ReadOnlySpan<byte> bytes)
{
    s.Write(bytes);
    s.Flush();
}

var scenarioPath = Environment.GetEnvironmentVariable("FAKE_LLMFIT_SCENARIO");
using var scenarioDoc = string.IsNullOrEmpty(scenarioPath) ? null : JsonDocument.Parse(File.ReadAllBytes(scenarioPath));
var answersVersion = scenarioDoc is not null && scenarioDoc.RootElement.TryGetProperty("answers_version", out var av)
                     && av.ValueKind == JsonValueKind.True;

// "--version" (the app's version gate) is answered here unless the scenario says it answers it itself.
if (args.Contains("--version") && !answersVersion)
{
    if (int.TryParse(Environment.GetEnvironmentVariable("FAKE_LLMFIT_VERSION_DELAY_MS"), out var versionDelay) && versionDelay > 0)
        Thread.Sleep(versionDelay);
    Out(stdout, Encoding.UTF8.GetBytes((Environment.GetEnvironmentVariable("FAKE_LLMFIT_VERSION") ?? "llmfit 1.1.24") + "\n"));
    return 0;
}

if (scenarioDoc is not null)
{
    var root = scenarioDoc.RootElement;
    if (root.TryGetProperty("by_command", out var byCommand))
    {
        var command = byCommand.EnumerateObject().FirstOrDefault(c => args.Contains(c.Name));
        if (command.Value.ValueKind != JsonValueKind.Object)
        {
            Out(stderr, Encoding.UTF8.GetBytes($"Error: fake llmfit: no by_command entry for: {string.Join(" ", args)}\n"));
            return 1;
        }
        root = command.Value;
    }
    string? log = root.TryGetProperty("log", out var l) ? l.GetString() : null;
    if (log is not null)
        File.AppendAllText(log, $"ARGS {string.Join("|", args)}{Environment.NewLine}PID {Environment.ProcessId}{Environment.NewLine}");
    if (log is not null && root.TryGetProperty("log_env", out var names))
    {
        foreach (var n in names.EnumerateArray())
        {
            var name = n.GetString()!;
            var value = Environment.GetEnvironmentVariable(name);
            File.AppendAllText(log, (value is null ? $"ENV {name} unset" : $"ENV {name}={value}") + Environment.NewLine);
        }
    }
    if (root.TryGetProperty("spawn_child", out var sc) && sc.ValueKind == JsonValueKind.True)
    {
        var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--child-sleep")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        if (log is not null) File.AppendAllText(log, $"CHILD {child.Id}{Environment.NewLine}");
    }
    if (root.TryGetProperty("steps", out var steps))
    {
        foreach (var step in steps.EnumerateArray())
        {
            foreach (var p in step.EnumerateObject())
            {
                switch (p.Name)
                {
                    case "out": Out(stdout, Encoding.UTF8.GetBytes(p.Value.GetString() ?? "")); break;
                    case "err": Out(stderr, Encoding.UTF8.GetBytes(p.Value.GetString() ?? "")); break;
                    case "out_file": Out(stdout, File.ReadAllBytes(p.Value.GetString()!)); break;
                    case "half_file":
                    {
                        var b = File.ReadAllBytes(p.Value.GetString()!);
                        Out(stdout, b.AsSpan(0, b.Length / 2));
                        break;
                    }
                    case "save":
                    {
                        var path = p.Value.GetProperty("path").GetString()!;
                        File.WriteAllText(path + ".part", p.Value.GetProperty("text").GetString());
                        try { File.Move(path + ".part", path, overwrite: true); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            Out(stderr, Encoding.UTF8.GetBytes($"\nDownload failed: Failed to finalize download: {ex.Message}\n"));
                            return 1;
                        }
                        break;
                    }
                    case "sleep_ms": Thread.Sleep(p.Value.GetInt32()); break;
                    case "rubbish_bytes":
                    {
                        var junk = Encoding.ASCII.GetBytes("this is not json, it is rubbish %%% \n");
                        var total = p.Value.GetInt32();
                        for (var written = 0; written < total; written += junk.Length) stdout.Write(junk);
                        stdout.Flush();
                        break;
                    }
                    case "repeat":
                    {
                        var bytes = Encoding.UTF8.GetBytes(p.Value.GetProperty("text").GetString()!);
                        var times = p.Value.TryGetProperty("times", out var t) ? t.GetInt64() : long.MaxValue;
                        var to = p.Value.TryGetProperty("err", out var toErr) && toErr.GetBoolean() ? stderr : stdout;
                        for (long i = 0; i < times; i++) to.Write(bytes);
                        to.Flush();
                        break;
                    }
                    case "hang": Thread.Sleep(TimeSpan.FromMinutes(10)); break;
                }
            }
        }
    }
    return root.TryGetProperty("exit", out var e) ? e.GetInt32() : 0;
}


var fixtures = Environment.GetEnvironmentVariable("FAKE_LLMFIT_FIXTURES");
if (string.IsNullOrEmpty(fixtures))
{
    Out(stderr, "Error: fake llmfit: set FAKE_LLMFIT_SCENARIO or FAKE_LLMFIT_FIXTURES\n"u8);
    return 1;
}

var log2 = Environment.GetEnvironmentVariable("FAKE_LLMFIT_LOG");
if (!string.IsNullOrEmpty(log2))
    File.AppendAllText(log2, $"ARGS {string.Join("|", args)}{Environment.NewLine}PID {Environment.ProcessId}{Environment.NewLine}");
if (Environment.GetEnvironmentVariable("FAKE_LLMFIT_SPAWN_CHILD") == "1")
{
    var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--child-sleep") { UseShellExecute = false, CreateNoWindow = true })!;
    if (!string.IsNullOrEmpty(log2)) File.AppendAllText(log2, $"CHILD {child.Id}{Environment.NewLine}");
}

// Every fixture from every manifest: the real manifest ({"fixtures":[...]}) and the modelled one (a bare array).
var all = new List<Fixture>();
foreach (var manifest in Directory.EnumerateFiles(fixtures, "manifest.json", SearchOption.AllDirectories))
{
    using var doc = JsonDocument.Parse(File.ReadAllBytes(manifest));
    var dir = Path.GetDirectoryName(manifest)!;
    var set = Path.GetFileName(dir);
    var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
        : doc.RootElement.TryGetProperty("fixtures", out var f) ? f : default;
    if (items.ValueKind != JsonValueKind.Array) continue;
    foreach (var e in items.EnumerateArray()) all.Add(Fixture.From(e, dir, set));
}

// FAKE_LLMFIT_CASE picks one fixture by id ("download/success", "real/fit-n5" or just "fit-n5"), whatever the
// arguments, because several modelled cases share the same arguments on purpose.
var caseId = Environment.GetEnvironmentVariable("FAKE_LLMFIT_CASE");
Fixture? chosen;
if (!string.IsNullOrEmpty(caseId))
{
    chosen = all.FirstOrDefault(x => x.Ids.Contains(caseId, StringComparer.OrdinalIgnoreCase));
    if (chosen is null)
    {
        Out(stderr, Encoding.UTF8.GetBytes($"Error: fake llmfit has no case {caseId}\n"));
        return 1;
    }
}
else
{
    var wanted = ArgKey.Normalise(args);
    chosen = all.FirstOrDefault(x => x.Key.SequenceEqual(wanted));
    if (chosen is null)
    {
        Out(stderr, Encoding.UTF8.GetBytes($"Error: fake llmfit has no fixture for: {string.Join(" ", args)}\n"));
        return 1;
    }
}

var delayOverride = Environment.GetEnvironmentVariable("FAKE_LLMFIT_LINE_DELAY_MS");
var lineDelay = int.TryParse(delayOverride, out var dOverride) ? dOverride : chosen.LineDelayMs;
if (chosen.Stdout is not null) PlayLines(File.ReadAllBytes(chosen.Stdout), lineDelay);
if (chosen.Stderr is not null) Out(stderr, File.ReadAllBytes(chosen.Stderr));
// A case that ends "cancelled" (a running server, a bench the user stops) waits to be killed, as llmfit would.
// FAKE_LLMFIT_HANG=1 does the same for any case.
if (chosen.EndsWith == "cancelled" || Environment.GetEnvironmentVariable("FAKE_LLMFIT_HANG") == "1")
    Thread.Sleep(TimeSpan.FromMinutes(10));
return chosen.Exit;

void PlayLines(byte[] bytes, int delay)
{
    if (delay <= 0)
    {
        Out(stdout, bytes);
        return;
    }
    var start = 0;
    for (var i = 0; i < bytes.Length; i++)
    {
        if (bytes[i] != (byte)'\n') continue;
        Out(stdout, bytes.AsSpan(start, i - start + 1));
        start = i + 1;
        Thread.Sleep(delay);
    }
    if (start < bytes.Length) Out(stdout, bytes.AsSpan(start));
}

static class ArgKey
{
// Argument matching ignores --no-dashboard, --json and the "--" separator, splits --name=value, and ignores order,
// so the app's argument style matches both manifests.
public static string[] Normalise(IEnumerable<string> a)
{
    var list = new List<string>();
    foreach (var x in a)
    {
        if (x is "--no-dashboard" or "--json" or "--") continue;
        var eq = x.StartsWith("--", StringComparison.Ordinal) ? x.IndexOf('=') : -1;
        if (eq > 0)
        {
            list.Add(x[..eq]);
            list.Add(x[(eq + 1)..]);
        }
        else list.Add(x);
    }
    list.Sort(StringComparer.Ordinal);
    return list.ToArray();
}
}

sealed record Fixture(string[] Ids, string[] Key, string? Stdout, string? Stderr, int Exit, int LineDelayMs, string EndsWith)
{
    public static Fixture From(JsonElement e, string dir, string set)
    {
        string? S(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int I(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        var args = e.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : [];
        var ids = new List<string>();
        if (S("command") is { } cmd && S("case") is { } cs) ids.Add($"{cmd}/{cs}");
        if (S("name") is { } name)
        {
            ids.Add(name);
            ids.Add($"{set}/{name}");
        }
        string? P(string? rel) => rel is null ? null : Path.Combine(dir, rel);
        var exit = e.TryGetProperty("exitCode", out _) ? I("exitCode") : I("exit");
        var delay = e.TryGetProperty("lineDelayMs", out _) ? I("lineDelayMs") : I("line_delay_ms");
        return new Fixture(ids.ToArray(), ArgKey.Normalise(args), P(S("stdout")), P(S("stderr")), exit, delay, S("endsWith") ?? "");
    }
}
