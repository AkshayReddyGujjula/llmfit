using LlmFitWindows.App.Launch;
using LlmFitWindows.App.Snapshots;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace LlmFitWindows.App;

/// <summary>Our own entry point (DISABLE_XAML_GENERATED_MAIN): launch options, the data folder, logging, the walk tool
/// and the single-instance check all run before XAML starts.</summary>
public static class Program
{
    public const string InstanceKey = "LlmFitWindows";

    /// <summary>Exit code of a --quiet launch that found another copy running and left it alone.</summary>
    public const int QuietExitCode = 4;

    /// <summary>Set by Main before XAML starts; the App takes them from here.</summary>
    internal static LaunchOptions Options { get; private set; } = LaunchOptions.Empty;
    internal static DataFolder? Data { get; private set; }
    internal static FileLoggerProvider? LoggerProvider { get; private set; }
    internal static ILogger Log { get; private set; } = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    internal static SingleInstance? Single { get; private set; }

    [STAThread]
    private static int Main()
    {
        // Must come first: a one-file build runs from its unpack folder, and the Windows App SDK has to be told.
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppPaths.Payload);
        WinRT.ComWrappersSupport.InitializeComWrappers();

        // In the Store package only: a models folder that llama.cpp can open too. llmfit and ModelFiles read the variable.
        if (StorePackage.ModelsFolder(StorePackage.IsPackaged, Environment.GetEnvironmentVariable(StorePackage.ModelsDirVariable),
                LauncherLink.LocalAppData, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) is { } models)
            Environment.SetEnvironmentVariable(StorePackage.ModelsDirVariable, models);

        // Unpackaged apps must read the real command line.
        var rawArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var dataDirEnv = Environment.GetEnvironmentVariable(DataFolder.EnvironmentVariable);
        var options = LaunchOptions.Parse(rawArgs);
        Options = options;

        if (options.MalformedToolProblem is { } malformed)
            return RefuseToolRun(options, new InvalidOperationException(malformed));

        // 1. The data folder (a tool run gets its own, never the user's), then the log in it.
        string? ownTempData = null;
        try
        {
            var given = options.DataDir;
            options = options.WithToolDataDir(dataDirEnv, Path.GetTempPath(), $"{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}");
            if (given is null && !options.IsWalk && options.DataDir is not null) ownTempData = options.DataDir;
            Options = options;
            var data = DataFolder.Resolve(options.DataDir ?? dataDirEnv, AppPaths.ExeFolder,
                LauncherLink.LocalAppData);
            Data = data;
            LoggerProvider = new FileLoggerProvider(data.LogsFolder);
            Log = LoggerProvider.CreateLogger("App");
        }
        catch (Exception ex)
        {
            ErrorReporter.Initialise(Log, options);
            LauncherLink.StartFailed();
            ErrorReporter.ReportFatal(ex, "data folder");
            return 2;
        }
        ErrorReporter.Initialise(Log, options);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { Log.LogCritical(e.ExceptionObject as Exception, "Fatal unhandled exception (AppDomain)."); } catch (Exception) { }
        };

        // 2. --walk needs no window: it runs one snapshot process per state, size and theme.
        if (options.IsWalk)
        {
            try { return Walker.Run(options, Log); }
            catch (Exception ex) { ErrorReporter.ReportFatal(ex, "walk"); return 2; }
        }

        // 3. One copy at a time, except tool runs and runs with their own data folder. A --quiet launch (tests) never
        // touches a copy the user has open: when one runs, it exits with QuietExitCode instead of handing over (which
        // would bring the user's window to the front). When it is the first copy, it does not listen either, so a
        // normal launch meanwhile waits for it to close instead of bringing the test window forward.
        SingleInstance? single = null;
        if (!options.IsToolRun && options.DataDir is null && string.IsNullOrWhiteSpace(dataDirEnv))
        {
            try { single = SingleInstance.Claim(InstanceKey); }
            catch (UnauthorizedAccessException ex)
            {
                Log.LogError(ex, "Another copy is running, but access to it was denied. Exiting.");
                return options.Quiet ? QuietExitCode : SayAlreadyOpen(asAdministrator: true);
            }
            if (!single.IsFirst && options.Quiet)
            {
                Log.LogInformation("Another copy is running; a quiet launch leaves it alone and exits ({Code}).", QuietExitCode);
                single.Dispose();
                return QuietExitCode;
            }
            if (!single.IsFirst)
            {
                if (single.SendToFirst(rawArgs, TimeSpan.FromSeconds(5)))
                {
                    Log.LogInformation("Another copy is running; handed it the launch and exiting.");
                    single.Dispose();
                    return 0;
                }
                Log.LogWarning("Another copy did not answer; waiting for it to close.");
                if (single.AccessDenied || !single.WaitToBecomeFirst(TimeSpan.FromSeconds(5)))
                {
                    Log.LogError("Another copy is running but not answering (access denied: {Denied}). Exiting.", single.AccessDenied);
                    single.Dispose();
                    return SayAlreadyOpen(single.AccessDenied);
                }
                Log.LogInformation("The other copy closed; starting normally.");
            }
            if (!options.Quiet) single.StartListening();
        }
        Single = single;

        try
        {
            Application.Start(p =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(new GuardedSynchronizationContext(context));
                try
                {
                    _ = new App();
                }
                catch (Exception ex)
                {
                    // App.xaml failed to load (for example a broken resource). No window can exist.
                    single?.Dispose();
                    LauncherLink.StartFailed();
                    ErrorReporter.ReportFatal(ex, "App.xaml");
                    Environment.Exit(2);
                }
            });
        }
        catch (Exception ex)
        {
            LauncherLink.StartFailed();
            ErrorReporter.ReportFatal(ex, "Application.Start");
        }
        finally
        {
            single?.Dispose();
            Log.LogInformation("Process exit, code {Code}.", App.ExitCode);
            LoggerProvider?.Dispose();
            if (ownTempData is not null) CleanToolData(ownTempData, keep: App.ExitCode != 0);
        }
        return App.ExitCode;
    }

    /// <summary>This start ends here because of a copy that is open but cannot be reached: says so, never in silence.
    /// Returns the exit code.</summary>
    private static int SayAlreadyOpen(bool asAdministrator)
    {
        LauncherLink.WindowShown(); // not StartFailed: our files are fine, the launcher need not check them all next time
        if (asAdministrator)
            ErrorReporter.ShowStartMessage($"{ProductInfo.ProductName} is already open as administrator.",
                $"Use that window, or close it and start {ProductInfo.ProductName} again.");
        else
            ErrorReporter.ShowStartMessage($"{ProductInfo.ProductName} is already open, but it does not answer.",
                $"Close it in Task Manager, then start {ProductInfo.ProductName} again.");
        return 1;
    }

    /// <summary>A snapshot or --state run's own %TEMP% data folder is deleted when the run went well (its result is the
    /// PNG and log beside it); a failed run's folder is kept for its app log. Kept folders older than two days are
    /// removed by the next run.</summary>
    private static void CleanToolData(string folder, bool keep)
    {
        try
        {
            if (!keep && Directory.Exists(folder)) Directory.Delete(folder, true);
            var parent = Path.GetDirectoryName(folder);
            if (parent is null || !Directory.Exists(parent)) return;
            foreach (var old in Directory.EnumerateDirectories(parent))
                if (Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-2))
                    try { Directory.Delete(old, true); } catch (Exception) { }
            if (!Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
        }
        catch (Exception) { }
    }

    /// <summary>Refuses a tool run before the log exists: the reason goes to stderr, exit code 2, no dialog.</summary>
    private static int RefuseToolRun(LaunchOptions options, Exception ex)
    {
        try { Console.Error.WriteLine(ex.Message); } catch (Exception) { }
        ErrorReporter.Initialise(Log, options);
        ErrorReporter.ReportFatal(ex, "launch options");
        return 2;
    }
}
