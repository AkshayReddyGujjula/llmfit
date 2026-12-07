using LlmFitWindows.App.Launch;
using LlmFitWindows.App.Snapshots;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App;

public partial class App : Application
{
    private readonly LaunchOptions _options;
    private MainWindow? _window;
    private readonly ILogger _log;
    private bool _startupComplete;
    private int _shutdownStarted;

    /// <summary>Process exit code. 0 normally; 2 error, 3 snapshot timeout.</summary>
    public static int ExitCode { get; set; }

    public static LaunchOptions Options { get; private set; } = LaunchOptions.Empty;

    /// <summary>The one folder the app writes to (settings.json, logs\).</summary>
    public static DataFolder Data { get; private set; } = null!;

    /// <summary>The app's own settings (the theme). Pages change them with <c>Settings.Update(s =&gt; s with { ... })</c>.</summary>
    public static ISettingsStore Settings { get; private set; } = null!;

    /// <summary>The UI state from --state (snapshot and walk runs), or null in a normal run.</summary>
    public static UiState? State { get; private set; }

    /// <summary>Why the --state file could not be loaded, or null.</summary>
    public static string? StateProblem { get; private set; }

    public static ILogger Log => Program.Log;

    public static MainWindow? MainWindow => (Current as App)?._window;

    private static readonly List<Func<Task<bool>>> CloseChecks = [];
    private static readonly List<Func<Task>> ShutdownSteps = [];

    /// <summary>Asked on the UI thread when the user closes the window. Return false to keep the app open (for example
    /// after asking "A download is still running. Stop it and close?"). Not asked in snapshot and walk runs.</summary>
    public static void AddCloseCheck(Func<Task<bool>> check) { lock (CloseChecks) CloseChecks.Add(check); }

    /// <summary>Runs once while the app shuts down (stop a running llmfit command, for example). Each step gets 10 s.</summary>
    public static void AddShutdownStep(Func<Task> step) { lock (ShutdownSteps) ShutdownSteps.Add(step); }

    public App()
    {
        _options = Program.Options;
        Options = _options;
        Data = Program.Data!;
        _log = Program.Log;

        // --theme (snapshot tool) is set here, the only place WinUI allows it, so brushes looked up in code follow the
        // same theme as {ThemeResource}.
        if (_options.Theme is { } t) RequestedTheme = t == ThemeOverride.Light ? ApplicationTheme.Light : ApplicationTheme.Dark;

        InitializeComponent();

        // Log, show the plain message, never a stack trace. Before the window is up an error is a failed start.
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            if (_startupComplete) ErrorReporter.Report(e.Exception, "UI thread");
            else FailStartup(e.Exception, "startup (UI thread)");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            ErrorReporter.Report(e.Exception, "background task");
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _log.LogInformation("{Product} starting. Data folder {Folder} ({Kind}). Exe folder {Exe}. Args: {Args}",
                ProductInfo.ProductName, Data.Path, Data.Kind, AppContext.BaseDirectory, string.Join(' ', Environment.GetCommandLineArgs().Skip(1)));
            foreach (var e in _options.Errors) _log.LogWarning("Launch option ignored: {Error}", e);
            foreach (var u in _options.Unknown) _log.LogWarning("Unknown launch option ignored: {Arg}", u);

            var settings = await Task.Run(() => (ISettingsStore)new JsonSettingsStore(Data.SettingsFile));
            Settings = settings;
            if (settings.Problem is { } p) _log.LogWarning("{Problem}", p);
            EngineHost.Shared.UseDefaults(() => Settings.Current.ToEngineDefaults());
            AddCloseCheck(ConfirmCloseWhileEngineRunningAsync);
            AddShutdownStep(() =>
            {
                EngineHost.Shared.Dispose();
                return Task.CompletedTask;
            });
            if (_options.State is { } stateName)
            {
                try { State = UiState.Load(UiState.FileFor(stateName)); }
                catch (InvalidDataException ex) { StateProblem = ex.Message; _log.LogWarning("{Problem}", ex.Message); }
            }

            if (Environment.GetEnvironmentVariable("LLMFITWINDOWS_TEST_THROW") == "startup")
                throw new InvalidOperationException("Test error while starting (LLMFITWINDOWS_TEST_THROW=startup).");
            _window = new MainWindow(_options);
            _window.AppWindow.Closing += OnAppWindowClosing;
            _window.Closed += OnWindowClosed;
            ErrorReporter.AttachWindow(_window);
            // Snapshot runs and --quiet launches open without taking focus, behind other windows.
            if (_options.IsSnapshot) _window.ShowQuietly(offScreen: true);
            else if (_options.Quiet) _window.ShowQuietly(offScreen: false);
            else _window.Activate();
            _startupComplete = true;
            _log.LogInformation("Main window shown.");
            Program.Single?.SetHandler(OnSecondLaunch);

            if (_options.IsSnapshot)
            {
                var code = await Snapshot.RunAsync(_window, _options, _log);
                await ShutdownAsync(code);
                return;
            }
            _window.NavigateToStart();
        }
        catch (Exception ex)
        {
            FailStartup(ex, "startup");
        }
    }

    /// <summary>A failed start: log, plain dialog (not in snapshot or walk), exit code 2, no windowless process left
    /// holding the single-instance lock.</summary>
    private void FailStartup(Exception ex, string where)
    {
        try { Program.Single?.Dispose(); } catch (Exception) { }
        ErrorReporter.ReportFatal(ex, where);
        _ = ShutdownAsync(2);
    }

    /// <summary>A second copy was started (listener thread): bring this window to the front.</summary>
    private void OnSecondLaunch(string[] args)
    {
        var window = _window;
        if (window is null) return;
        _log.LogInformation("Second launch: {Args}", string.Join(' ', args));
        window.DispatcherQueue.TryEnqueue(window.BringToFront);
    }

    // ---- Shutdown: one idempotent path for the user's close and the snapshot tool. ----

    private bool _closeAllowed;
    private int _closeCheck;

    private void OnAppWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs e)
    {
        if (_closeAllowed) return;
        e.Cancel = true; // ask the pages and stop their work first, with the dispatcher still pumping, then close
        _ = CloseFromUserAsync();
    }

    private async Task CloseFromUserAsync()
    {
        if (Volatile.Read(ref _shutdownStarted) == 1) return;
        if (Interlocked.Exchange(ref _closeCheck, 1) == 1) return; // a second click while the checks run
        try
        {
            if (!_options.IsToolRun)
            {
                Func<Task<bool>>[] checks;
                lock (CloseChecks) checks = [.. CloseChecks];
                foreach (var check in checks)
                {
                    try { if (!await check()) return; }
                    catch (Exception ex) { _log.LogError(ex, "A close check failed; closing anyway."); }
                }
            }
        }
        finally { Volatile.Write(ref _closeCheck, 0); }
        await ShutdownAsync(ExitCode);
    }

    private async Task<bool> ConfirmCloseWhileEngineRunningAsync()
    {
        var running = EngineHost.Shared.Long.Current;
        if (running is null || !running.IsRunning) return true;
        var root = _window?.Root.XamlRoot;
        if (root is null) return true;

        var what = running.Kind switch
        {
            LlmFitCommandKind.Download => "A model download is still running.",
            LlmFitCommandKind.Run => "A model is still running.",
            LlmFitCommandKind.Bench => "A benchmark is still running.",
            LlmFitCommandKind.Update => "A catalogue update is still running.",
            _ => "An llmfit command is still running.",
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Stop running command?",
            Content = $"{what} Closing {ProductInfo.ProductName} will stop it.",
            PrimaryButtonText = "Stop and close",
            CloseButtonText = "Keep running",
            DefaultButton = ContentDialogButton.Close,
        };
        var answer = await dialog.ShowAsync();
        return answer == ContentDialogResult.Primary;
    }

    /// <summary>Runs the shutdown steps (each bounded at 10 s, awaited so the UI thread keeps pumping), then closes the
    /// window and exits with <paramref name="exitCode"/>. Safe to call more than once.</summary>
    public async Task ShutdownAsync(int exitCode)
    {
        ExitCode = Math.Max(ExitCode, exitCode);
        if (Interlocked.Exchange(ref _shutdownStarted, 1) == 1) return;
        try
        {
            _log.LogInformation("Shutting down.");
            try { Program.Single?.StopListening(); } catch (ObjectDisposedException) { }
            Func<Task>[] steps;
            lock (ShutdownSteps) steps = [.. ShutdownSteps];
            foreach (var step in steps)
            {
                try
                {
                    var run = step();
                    if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))) != run)
                        _log.LogWarning("A shutdown step took more than 10 s. Exiting anyway.");
                    else await run;
                }
                catch (Exception ex) { _log.LogError(ex, "A shutdown step failed."); }
            }
        }
        catch (Exception ex) { _log.LogError(ex, "Error while shutting down."); }
        finally
        {
            // Always exit, whatever failed above, so a failed start never leaves a windowless process.
            _closeAllowed = true;
            try { _window?.Close(); } catch (Exception) { }
            Exit();
        }
    }

    /// <summary>Backstop: the window closed without going through ShutdownAsync (should not happen).</summary>
    private void OnWindowClosed(object sender, WindowEventArgs e)
    {
        if (Volatile.Read(ref _shutdownStarted) == 1) return;
        _log.LogWarning("Window closed without the shutdown path.");
        _ = ShutdownAsync(ExitCode);
    }
}
