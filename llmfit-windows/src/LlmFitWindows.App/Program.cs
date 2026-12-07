using LlmFitWindows.App.Launch;
using LlmFitWindows.App.Snapshots;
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

    /// <summary>Set by Main before XAML starts; the App takes them from here.</summary>
    internal static LaunchOptions Options { get; private set; } = LaunchOptions.Empty;
    internal static DataFolder? Data { get; private set; }
    internal static FileLoggerProvider? LoggerProvider { get; private set; }
    internal static ILogger Log { get; private set; } = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    internal static SingleInstance? Single { get; private set; }

    [STAThread]
    private static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        // Unpackaged apps must read the real command line.
        var rawArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var dataDirEnv = Environment.GetEnvironmentVariable(DataFolder.EnvironmentVariable);
        var options = LaunchOptions.Parse(rawArgs);
        Options = options;

        if (options.MalformedToolProblem is { } malformed)
            return RefuseToolRun(options, new InvalidOperationException(malformed));

        // 1. The data folder (a tool run gets its own, never the user's), then the log in it.
        try
        {
            options = options.WithToolDataDir(dataDirEnv, Path.GetTempPath(), $"{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}");
            Options = options;
            var data = DataFolder.Resolve(options.DataDir ?? dataDirEnv, AppContext.BaseDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            Data = data;
            LoggerProvider = new FileLoggerProvider(data.LogsFolder);
            Log = LoggerProvider.CreateLogger("App");
        }
        catch (Exception ex)
        {
            ErrorReporter.Initialise(Log, options);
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

        // 3. One copy at a time, except tool runs and runs with their own data folder.
        SingleInstance? single = null;
        if (!options.IsToolRun && options.DataDir is null && string.IsNullOrWhiteSpace(dataDirEnv))
        {
            single = SingleInstance.Claim(InstanceKey);
            if (!single.IsFirst)
            {
                if (single.SendToFirst(rawArgs, TimeSpan.FromSeconds(5)))
                {
                    Log.LogInformation("Another copy is running; handed it the launch and exiting.");
                    single.Dispose();
                    return 0;
                }
                Log.LogWarning("Another copy did not answer; waiting for it to close.");
                if (!single.WaitToBecomeFirst(TimeSpan.FromSeconds(20)))
                {
                    Log.LogError("Another copy is running but not answering. Exiting.");
                    single.Dispose();
                    return 1;
                }
                Log.LogInformation("The other copy closed; starting normally.");
            }
            single.StartListening();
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
                    ErrorReporter.ReportFatal(ex, "App.xaml");
                    Environment.Exit(2);
                }
            });
        }
        catch (Exception ex)
        {
            ErrorReporter.ReportFatal(ex, "Application.Start");
        }
        finally
        {
            single?.Dispose();
            Log.LogInformation("Process exit, code {Code}.", App.ExitCode);
            LoggerProvider?.Dispose();
        }
        return App.ExitCode;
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
