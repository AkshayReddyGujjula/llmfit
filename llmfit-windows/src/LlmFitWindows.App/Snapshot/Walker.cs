using System.Diagnostics;
using LlmFitWindows.App.Launch;
using Microsoft.Extensions.Logging;

namespace LlmFitWindows.App.Snapshots;

/// <summary><c>LlmFitWindows.exe --walk "&lt;folder&gt;"</c>: draws every UI state file (ui-states\*.json beside the exe,
/// from llmfit-windows\tests\ui-states\) at 960x540, 1366x768, 1920x1080 and 3840x2160, in light and dark. Each
/// picture is taken by its own snapshot process (so one broken page cannot stop the walk), off-screen and without
/// taking focus, with its own data folder. Writes the pictures, walk.log (one line per failed case: EMPTY when all is
/// well) and walk-summary.txt. Exit code 0 when walk.log is empty, else 2.
/// Environment: LLMFITWINDOWS_WALK_FILTER=models-nothing-fits,about-filled (only those states);
/// LLMFITWINDOWS_WALK_PARALLEL=2 (1 to 4, default 2); LLMFITWINDOWS_WALK_SIZES=960x540,1366x768 (default all four).</summary>
public static class Walker
{
    public static readonly string[] Themes = ["Light", "Dark"];
    public static readonly string[] Sizes = ["960x540", "1366x768", "1920x1080", "3840x2160"];

    /// <summary>Above this RAM use (percent) the walk waits before starting another snapshot.</summary>
    public const int MemoryCapPercent = 88;

    /// <summary>How long one case (one snapshot process) may take before the walk kills it. The snapshot's own hard limit
    /// is a little shorter (<see cref="Snapshot.HardTimeoutMs"/>), so a slow case writes its log before it is killed.</summary>
    public const int CaseTimeoutSeconds = 120;

    public sealed record Case(UiState State, string Theme, string Size)
    {
        public string FileStem => $"{State.Name}__{Theme}__{Size}";
    }

    public static IReadOnlyList<Case> BuildCases(IReadOnlyList<UiState> states, IReadOnlyCollection<string>? only, IReadOnlyList<string> sizes) =>
        [.. from s in states
            where only is not { Count: > 0 } || only.Contains(s.Name, StringComparer.OrdinalIgnoreCase)
            from size in sizes
            from theme in Themes
            select new Case(s, theme, size)];

    public static int Run(LaunchOptions options, ILogger log)
    {
        var folder = Path.GetFullPath(options.WalkFolder!);
        Directory.CreateDirectory(folder);
        var dataRoot = Path.Combine(folder, LaunchOptions.WalkDataFolderName);
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No process path.");
        var only = Environment.GetEnvironmentVariable("LLMFITWINDOWS_WALK_FILTER")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parallel = int.TryParse(Environment.GetEnvironmentVariable("LLMFITWINDOWS_WALK_PARALLEL"), out var p) && p is >= 1 and <= 4 ? p : 2;
        var sizes = Environment.GetEnvironmentVariable("LLMFITWINDOWS_WALK_SIZES")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } s ? s : Sizes;

        var failures = new List<string>();
        var states = new List<UiState>();
        var files = UiState.Files(UiState.Folder);
        if (files.Count == 0) failures.Add($"no UI state files in {UiState.Folder}");
        foreach (var problem in Navigation.Routes.SelfCheck()) failures.Add($"routes: {problem}");
        foreach (var f in files)
        {
            try { states.Add(UiState.Load(f)); }
            catch (InvalidDataException ex) { failures.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
        }
        var cases = BuildCases(states, only, sizes);
        if (only is { Length: > 0 } && cases.Count == 0) failures.Add($"LLMFITWINDOWS_WALK_FILTER matched no state ({string.Join(",", only)})");
        log.LogInformation("Walk: {Count} cases ({States} states) into {Folder}, {Parallel} at a time.", cases.Count, states.Count, folder, parallel);

        var sw = Stopwatch.StartNew();
        var index = 0;
        using var gate = new SemaphoreSlim(parallel);
        // The largest pictures one at a time: a 3840x2160 capture at 175% is about 100 MB of pixels.
        using var bigGate = new SemaphoreSlim(1);
        var tasks = cases.Select(async c =>
        {
            var n = Interlocked.Increment(ref index);
            var big = c.Size.StartsWith("3840", StringComparison.Ordinal);
            await gate.WaitAsync();
            if (big) await bigGate.WaitAsync();
            try
            {
                WaitForMemory(log);
                var result = await RunCaseAsync(exe, folder, Path.Combine(dataRoot, n.ToString("D3")), c);
                if (result is not null)
                    lock (failures) failures.Add($"{c.FileStem}: {result}");
            }
            finally
            {
                if (big) bigGate.Release();
                gate.Release();
            }
        }).ToArray();
        Task.WaitAll(tasks);

        failures.Sort(StringComparer.Ordinal);
        File.WriteAllLines(Path.Combine(folder, "walk.log"), failures);
        File.WriteAllText(Path.Combine(folder, "walk-summary.txt"),
            $"{cases.Count} cases ({states.Count} states x {sizes.Length} sizes x {Themes.Length} themes), {failures.Count} failed, " +
            $"{sw.Elapsed.TotalSeconds:0} s, {DateTime.Now:yyyy-MM-dd HH:mm}{Environment.NewLine}");
        // Only the cases' folders: the walk itself logs into dataRoot\logs, and that file is open.
        if (failures.Count == 0 && Directory.Exists(dataRoot))
            foreach (var d in Directory.EnumerateDirectories(dataRoot).Where(d => int.TryParse(Path.GetFileName(d), out _)).ToList())
                try { Directory.Delete(d, true); } catch (Exception) { }
        log.LogInformation("Walk finished: {Count} cases, {Failed} failed, {Seconds:0} s.", cases.Count, failures.Count, sw.Elapsed.TotalSeconds);
        return failures.Count == 0 ? 0 : 2;
    }

    /// <summary>Runs one snapshot process. Null when it worked, else what went wrong.</summary>
    private static async Task<string?> RunCaseAsync(string exe, string folder, string dataDir, Case c)
    {
        var png = Path.Combine(folder, c.FileStem + ".png");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "--snapshot", c.State.Route, png, "--theme", c.Theme, "--state", c.State.Name, "--size", c.Size, "--data-dir", dataDir })
            psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi);
        if (proc is null) return "could not start the snapshot process";
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(CaseTimeoutSeconds));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch (Exception) { }
            return $"killed after {CaseTimeoutSeconds} s";
        }
        if (proc.ExitCode == 0 && File.Exists(png)) return null;
        var detail = ReadErrors(Path.ChangeExtension(png, ".log"));
        var what = proc.ExitCode switch { 2 => "error", 3 => "timeout", 0 => "no picture written", _ => $"exit {proc.ExitCode}" };
        return $"{what}{(detail.Length > 0 ? " - " + detail : "")}";
    }

    private static string ReadErrors(string logFile)
    {
        try
        {
            if (!File.Exists(logFile)) return "";
            return string.Join(" | ", File.ReadAllLines(logFile)
                .Where(l => l.Contains("ERROR", StringComparison.Ordinal) || l.Contains("TIMEOUT", StringComparison.Ordinal))
                .Select(l => l.Length > 13 ? l[13..] : l));
        }
        catch (Exception) { return ""; }
    }

    private static void WaitForMemory(ILogger log)
    {
        for (var i = 0; i < 300; i++)
        {
            if (MemoryLoadPercent() < MemoryCapPercent) return;
            if (i == 0) log.LogWarning("Walk: memory above {Cap}%; waiting.", MemoryCapPercent);
            Thread.Sleep(1000);
        }
    }

    private static uint MemoryLoadPercent()
    {
        var m = new MemoryStatusEx { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) ? m.dwMemoryLoad : 0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx m);
}
