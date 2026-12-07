using System.Globalization;

namespace LlmFitWindows.App.Launch;

/// <summary>Theme forced by --theme (snapshot tool). Null means the saved setting.</summary>
public enum ThemeOverride { Light, Dark }

/// <summary>Menu pane forced by --pane (snapshot tool). Compact closes the pane to its icon strip.</summary>
public enum PaneOverride { Expanded, Compact }

/// <summary>A logical window size from --size, such as 1366x768.</summary>
public readonly record struct LogicalSize(int Width, int Height)
{
    public override string ToString() => $"{Width}x{Height}";
}

/// <summary>The parsed command line.
/// <code>
/// LlmFitWindows.exe --snapshot &lt;route&gt; "&lt;file.png&gt;" [--theme Light|Dark] [--state &lt;name&gt;] [--size &lt;w&gt;x&lt;h&gt;] [--pane compact|expanded]
/// LlmFitWindows.exe --walk "&lt;folder&gt;"
/// LlmFitWindows.exe [--data-dir "&lt;folder&gt;"] [--quiet]
/// </code>
/// A route is an <c>AppPage</c> key with an optional parameter after the first ':' (see Navigation\Routes.cs).
/// --quiet shows the window without taking focus (tools\test-launch.ps1 uses it, so a test never pops over the user's
/// work). --theme, --state and --size may also be given without --snapshot, to try a state by hand.</summary>
public sealed record LaunchOptions
{
    public string? SnapshotRoute { get; init; }
    public string? SnapshotFile { get; init; }
    public string? WalkFolder { get; init; }
    public ThemeOverride? Theme { get; init; }
    public string? State { get; init; }
    public LogicalSize? Size { get; init; }
    public PaneOverride? Pane { get; init; }
    public string? DataDir { get; init; }
    public bool Quiet { get; init; }

    /// <summary>True when --snapshot or --walk was given, even without its values (then the run is refused).</summary>
    public bool AskedForTool { get; init; }

    /// <summary>Problems found while parsing. Logged; the flag is ignored.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>Arguments that were not recognised. Logged and ignored.</summary>
    public IReadOnlyList<string> Unknown { get; init; } = [];

    public bool IsSnapshot => SnapshotRoute is not null && SnapshotFile is not null;
    public bool IsWalk => WalkFolder is not null;
    public bool UsesState => State is not null;

    /// <summary>Snapshot, walk and --state runs: no browser, no real engine work, no single-instance hand-over.</summary>
    public bool IsToolRun => IsSnapshot || IsWalk || UsesState || AskedForTool;

    /// <summary>A snapshot or walk missing its values never starts the app. Returns the reason, else null.</summary>
    public string? MalformedToolProblem =>
        AskedForTool && !IsSnapshot && !IsWalk
            ? "The snapshot or walk command is missing its values, so it did not run. Use --snapshot <route> <file.png> or --walk <folder>."
            : null;

    /// <summary>The walk folder's own data folder (each case uses a numbered folder inside it).</summary>
    public const string WalkDataFolderName = ".data";

    /// <summary>A tool run never uses the user's own data folder: with no --data-dir and no environment variable, a walk
    /// uses &lt;walk folder&gt;\.data and a snapshot or --state run a fresh folder under %TEMP%.</summary>
    public LaunchOptions WithToolDataDir(string? dataDirEnvironmentValue, string tempPath, string runName)
    {
        if (!IsToolRun || DataDir is not null || !string.IsNullOrWhiteSpace(dataDirEnvironmentValue)) return this;
        if (IsWalk) return this with { DataDir = Path.Combine(Path.GetFullPath(WalkFolder!), WalkDataFolderName) };
        return this with { DataDir = Path.Combine(Path.GetFullPath(tempPath), "llmfit-windows-snapshot-data", runName) };
    }

    public static LaunchOptions Empty { get; } = new();

    /// <summary>Parses the arguments after the exe path. Never throws.</summary>
    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        var o = new LaunchOptions();
        var errors = new List<string>();
        var unknown = new List<string>();

        string? Next(ref int i, string flag)
        {
            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) return args[++i];
            errors.Add($"{flag} needs a value.");
            return null;
        }

        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            switch (a.ToLowerInvariant())
            {
                case "--snapshot":
                    {
                        o = o with { AskedForTool = true };
                        var route = Next(ref i, "--snapshot");
                        var file = route is null ? null : Next(ref i, "--snapshot <route>");
                        if (!string.IsNullOrWhiteSpace(route) && !string.IsNullOrWhiteSpace(file))
                            o = o with { SnapshotRoute = route, SnapshotFile = file };
                        break;
                    }
                case "--walk":
                    {
                        o = o with { AskedForTool = true };
                        var v = Next(ref i, "--walk");
                        if (!string.IsNullOrWhiteSpace(v)) o = o with { WalkFolder = v };
                        break;
                    }
                case "--theme":
                    {
                        var v = Next(ref i, "--theme");
                        if (v is null) break;
                        if (Enum.TryParse<ThemeOverride>(v, true, out var t) && !int.TryParse(v, out _)) o = o with { Theme = t };
                        else errors.Add($"--theme must be Light or Dark, not '{v}'.");
                        break;
                    }
                case "--state":
                    {
                        var v = Next(ref i, "--state");
                        if (!string.IsNullOrWhiteSpace(v)) o = o with { State = v };
                        break;
                    }
                case "--size":
                    {
                        var v = Next(ref i, "--size");
                        if (v is null) break;
                        if (TryParseSize(v, out var size)) o = o with { Size = size };
                        else errors.Add($"--size must look like 1366x768, not '{v}'.");
                        break;
                    }
                case "--pane":
                    {
                        var v = Next(ref i, "--pane");
                        if (v is null) break;
                        if (Enum.TryParse<PaneOverride>(v, true, out var p) && !int.TryParse(v, out _)) o = o with { Pane = p };
                        else errors.Add($"--pane must be compact or expanded, not '{v}'.");
                        break;
                    }
                case "--data-dir":
                    {
                        var v = Next(ref i, "--data-dir");
                        if (!string.IsNullOrWhiteSpace(v)) o = o with { DataDir = v };
                        break;
                    }
                case "--quiet":
                    o = o with { Quiet = true };
                    break;
                default:
                    unknown.Add(a);
                    break;
            }
        }
        return o with { Errors = errors, Unknown = unknown };
    }

    public static bool TryParseSize(string text, out LogicalSize size)
    {
        size = default;
        var parts = text.Trim().Split('x', 'X');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var w)) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var h)) return false;
        if (w < 200 || h < 200 || w > 10000 || h > 10000) return false;
        size = new LogicalSize(w, h);
        return true;
    }
}
