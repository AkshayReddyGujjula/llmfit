using LlmFitWindows.App.Launch;
using LlmFitWindows.App.Snapshots;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.Shell;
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

    /// <summary>The close checks and shutdown steps (see <see cref="ShellHooks"/>).</summary>
    public static ShellHooks Hooks { get; } = new();

    /// <summary>Asked on the UI thread when the user closes the window: return one sentence for what is still running
    /// ("A model download is still running."), or null. The shell asks every check and shows one dialog listing the
    /// answers; a check that throws or does not answer counts as "may be running", so the user is asked. Dispose the
    /// result when the page goes away (<c>AppPageBase.AddCloseCheckWhileShown</c> does both). Not asked in snapshot and
    /// walk runs. The shell already asks about llmfit's long command (download, run, bench, update, hf-search).</summary>
    public static IDisposable AddCloseCheck(Func<string?> whatIsStillRunning) => Hooks.AddCloseCheck(whatIsStillRunning);

    /// <summary>Runs once while the app shuts down, on a background thread, bounded at 10 s (stop work; do not touch the
    /// UI). Dispose the result to remove it. The shell already stops llmfit's commands (EngineHost).</summary>
    public static IDisposable AddShutdownStep(Func<Task> step) => Hooks.AddShutdownStep(step);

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
            // llmfit's parser details (why its output could not be read) go to the log; pages show a plain message.
            EngineDiagnostics.Detail += line => _log.LogWarning("llmfit detail: {Detail}", line);
            EngineHost.Shared.UseDefaults(() => Settings.Current.ToEngineDefaults());
            Hooks.AddCloseCheck(() => ShellHooks.EngineWork(EngineBusyKind()));
            Hooks.AddShutdownStep(() => EngineHost.Shared.Dispose());
            // Warm llmfit's version gate once, in the background, so the first long command does not wait for it. A
            // failure is logged; the pages show the engine's state themselves. Never in tool runs (no real llmfit work).
            if (!_options.IsToolRun) _ = WarmEngineAsync();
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

    /// <summary>What holds llmfit's one long-task slot now: a running download, run, bench or update, or a held
    /// hf-search.</summary>
    private static LlmFitCommandKind? EngineBusyKind() => EngineHost.Shared.Long.BusyKind;

    private async Task WarmEngineAsync()
    {
        try
        {
            var status = await EngineHost.Shared.CheckEngineAsync();
            _log.LogInformation("Engine check at start-up: {Status}", status);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogWarning(ex, "The engine check at start-up failed.");
        }
    }

    // ---- Shutdown: one idempotent path for the user's close and the snapshot tool. ----

    private bool _closeAllowed;
    private int _closeCheck;
    private bool _inClosingEvent;

    /// <summary>Marker written to the log when the window would be closed from inside its own Closing event (it never
    /// should be: test-launch.ps1 fails on it).</summary>
    internal const string ReentrantCloseMarker = "Shutdown ran inside the window's Closing event.";

    private void OnAppWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs e)
    {
        if (_closeAllowed) return;
        _inClosingEvent = true;
        try
        {
            e.Cancel = true;
            // Ask and stop work on a fresh dispatcher turn, after this event has returned, then close.
            if (_window?.DispatcherQueue.TryEnqueue(() => _ = CloseFromUserAsync()) != true) _ = CloseFromUserAsync();
        }
        finally { _inClosingEvent = false; }
    }

    private async Task CloseFromUserAsync()
    {
        if (Volatile.Read(ref _shutdownStarted) == 1) return;
        if (Interlocked.Exchange(ref _closeCheck, 1) == 1) return; // a second click while we ask
        try
        {
            if (!_options.IsToolRun && !await MayCloseAsync()) return;
        }
        finally { Volatile.Write(ref _closeCheck, 0); }
        await ShutdownAsync(ExitCode);
    }

    /// <summary>Asks every close check; when something runs (or a check could not answer), asks the user in one dialog.
    /// Anything that goes wrong while asking keeps the app open: closing would stop work without asking.</summary>
    private async Task<bool> MayCloseAsync()
    {
        try
        {
            var decision = await Hooks.DecideAsync();
            foreach (var p in decision.Problems) _log.LogWarning("Close check: {Problem}", p);
            if (!decision.MustAsk) return true;
            var root = _window?.Root.XamlRoot;
            if (root is null)
            {
                _log.LogWarning("Close cancelled: work may be running and there is no window to ask in.");
                return false;
            }
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = CloseDecision.Title,
                Content = decision.Message(ProductInfo.ProductName),
                PrimaryButtonText = CloseDecision.StopAndClose,
                CloseButtonText = CloseDecision.KeepRunning,
                DefaultButton = ContentDialogButton.Close,
            };
            var answer = await dialog.ShowAsync();
            _log.LogInformation("Close asked ({Running}): {Answer}", string.Join(" ", decision.Running), answer);
            return answer == ContentDialogResult.Primary;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // For example another dialog is already open. Treat it as "keep running", never as "close".
            _log.LogError(ex, "Could not ask before closing; the app stays open.");
            return false;
        }
    }

    /// <summary>Runs the shutdown steps (each on a background thread, bounded at 10 s, awaited so the UI thread keeps
    /// pumping), then closes the window and exits with <paramref name="exitCode"/>. Safe to call more than once.</summary>
    public async Task ShutdownAsync(int exitCode)
    {
        ExitCode = Math.Max(ExitCode, exitCode);
        if (Interlocked.Exchange(ref _shutdownStarted, 1) == 1) return;
        try
        {
            await Task.Yield(); // never close the window on the stack of a window event (Closing or Closed)
            _log.LogInformation("Shutting down.");
            try { Program.Single?.StopListening(); } catch (ObjectDisposedException) { }
            await Hooks.RunShutdownAsync((message, ex) =>
            {
                if (ex is null) _log.LogWarning("{Message}", message);
                else _log.LogError(ex, "{Message}", message);
            });
        }
        catch (Exception ex) { _log.LogError(ex, "Error while shutting down."); }
        finally
        {
            // Always exit, whatever failed above, so a failed start never leaves a windowless process.
            _closeAllowed = true;
            if (_inClosingEvent) _log.LogError(ReentrantCloseMarker);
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
