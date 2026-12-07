using System.Globalization;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text.Json;
using LlmFitWindows.App.Controls;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Updates;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages;

public sealed partial class UpdatesPage : AppPageBase
{
    private sealed record EngineMetadata(string? Version, string? Commit);

    private static bool s_registeredCloseChecks;
    private static LongCommandRunner Runner => EngineHost.Shared.Long;
    private static LongCommand? ActiveCatalogueCommand => Runner.Current is
        { Kind: LlmFitCommandKind.Update, IsRunning: true } command ? command : null;

    private readonly UpdatesWorkflow _workflow = new(EngineHost.Shared, new WindowsNetworkStatus());
    private CancellationTokenSource? _refresh;
    private LongCommand? _operation;
    private bool _onPage;
    private bool _engineReady;
    private bool _confirmingClear;
    private bool _cancelling;

    public UpdatesPage()
    {
        InitializeComponent();
        var assembly = typeof(UpdatesPage).Assembly;
        var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        AppVersionText.Text = "App version: " + (informationalVersion?.Split('+')[0] ?? assembly.GetName().Version?.ToString(3) ?? "-");
        ShowEngineVersions(null, null, null);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (IsToolRun)
        {
            ShowSnapshot();
            IsReady = true;
            return;
        }

        _onPage = true;
        if (!s_registeredCloseChecks)
        {
            App.AddCloseCheck(ConfirmStopOnCloseAsync);
            App.AddShutdownStep(StopOnShutdownAsync);
            s_registeredCloseChecks = true;
        }

        Runner.RunningChanged += OnRunnerChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        if (Runner.Current is { Kind: LlmFitCommandKind.Update } command)
            Observe(command, refreshOnCompletion: command.IsRunning);
        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_onPage) return;
        _onPage = false;
        Runner.RunningChanged -= OnRunnerChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        _refresh?.Cancel();
        if (_operation is not null) _operation.Event -= OnCommandEvent;
        _operation = null;
        TokenBox.Password = "";
    }

    private async Task RefreshAsync()
    {
        _refresh?.Cancel();
        using var refresh = new CancellationTokenSource();
        _refresh = refresh;
        StatusLoading.Visibility = Visibility.Visible;
        RenderActions();

        try
        {
            var engine = await EngineHost.Shared.CheckEngineAsync(refresh.Token);
            var metadata = await ReadEngineMetadataAsync(engine.ExePath, refresh.Token);
            if (refresh.IsCancellationRequested) return;

            _engineReady = engine.State == EngineState.Ready;
            ShowEngineVersions(engine.VersionText, metadata?.Version, metadata?.Commit);
            ShowEngineError(_engineReady ? null : engine.Message);
            if (!_engineReady) ShowCache(null);
            else if (ActiveCatalogueCommand is null) ShowCache(await ReadCacheAsync(refresh.Token));
        }
        catch (OperationCanceledException) when (refresh.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (refresh.IsCancellationRequested) return;
            _engineReady = false;
            ShowEngineError("The llmfit engine could not be checked.");
            ShowCache(null);
            ErrorReporter.Report(ex, "Updates: check engine or cache status");
        }
        finally
        {
            if (ReferenceEquals(_refresh, refresh))
            {
                _refresh = null;
                StatusLoading.Visibility = Visibility.Collapsed;
                if (_onPage)
                {
                    RenderActions();
                    IsReady = true;
                }
            }
        }
    }

    private static async Task<EngineMetadata?> ReadEngineMetadataAsync(string exePath, CancellationToken ct)
    {
        var path = Path.Combine(Path.GetDirectoryName(exePath) ?? "", "engine.json");
        try
        {
            var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<EngineMetadata>(json, JsonSerializerOptions.Web);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private async Task<CatalogueStatus> ReadCacheAsync(CancellationToken ct)
    {
        var result = await _workflow.ReadStatusAsync(ct);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    private void ShowEngineVersions(string? cliVersion, string? manifestVersion, string? commit)
    {
        EngineVersionText.Text = "Engine (llmfit --version): " + (cliVersion ?? "-");
        ManifestVersionText.Text = "Engine version (engine.json): " + (manifestVersion ?? "-");
        CommitText.Text = "Engine commit: " + (commit ?? "-");
    }

    private void ShowEngineError(string? text)
    {
        EngineErrorView.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        EngineErrorView.Body = text ?? "";
    }

    private void ShowCache(CatalogueStatus? status)
    {
        CacheError.IsOpen = status?.Failed == true;
        CacheError.Visibility = CacheError.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        CacheText.Text = string.IsNullOrWhiteSpace(status?.Text) ? "-" : status.Text;
    }

    private void RenderActions()
    {
        var command = Runner.Current;
        var busy = command?.IsRunning == true;
        var ownCommand = busy && command!.Kind == LlmFitCommandKind.Update;
        var blocked = command switch
        {
            { IsRunning: true, Kind: LlmFitCommandKind.Update } => "A cache command is running.",
            { IsRunning: true } => $"Another task is running ({command.Kind.ToString().ToLowerInvariant()}).",
            _ => null,
        };
        ApplyAvailability(blocked, ownCommand, _workflow.HasNetwork);
    }

    private void ApplyAvailability(string? blocked, bool ownCommand, bool hasNetwork)
    {
        var checking = _refresh is not null;
        var canWrite = _engineReady && !checking && blocked is null && !_confirmingClear;
        UpdateButton.IsEnabled = canWrite && hasNetwork;
        ClearButton.IsEnabled = canWrite;
        StatusButton.IsEnabled = !checking && !ownCommand && !_confirmingClear;
        CancelButton.Visibility = ownCommand ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = !_cancelling;

        var reason = blocked ?? (checking ? "Checking the engine and cache status..."
            : !_engineReady ? "A working llmfit engine is required."
            : !hasNetwork ? UpdatesWorkflow.NoNetworkMessage : null);
        UpdateReason.Text = reason ?? "";
        UpdateReason.Visibility = reason is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnRunnerChanged(LongCommand _) => QueueAvailability();

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e) => QueueAvailability();

    private void QueueAvailability() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_onPage) RenderActions();
    });

    private void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun || !UpdateButton.IsEnabled) return;
        var trendingValid = TryCount(TrendingBox.Text, out var trending);
        var downloadsValid = TryCount(DownloadsBox.Text, out var downloads);
        if (!trendingValid || !downloadsValid)
        {
            UpdateOptionsPanel.IsExpanded = true;
            OptionsError.Text = "Enter a whole number of zero or more for each model count, or leave it blank to use the default.";
            OptionsError.Visibility = Visibility.Visible;
            (trendingValid ? DownloadsBox : TrendingBox).Focus(FocusState.Programmatic);
            return;
        }

        OptionsError.Visibility = Visibility.Collapsed;
        if (!_workflow.TryUpdate(new(trending, downloads, TokenBox.Password), out var command, out var reason))
        {
            ShowOperation("Update could not start", reason, "", running: false);
            RenderActions();
            return;
        }

        TokenBox.Password = "";
        Observe(command!, refreshOnCompletion: true);
    }

    private static bool TryCount(string text, out ulong? count)
    {
        count = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!ulong.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return false;
        count = value;
        return true;
    }

    private async void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun || !ClearButton.IsEnabled || XamlRoot is not { } root) return;
        _confirmingClear = true;
        RenderActions();
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = "Clear cached models?",
                Content = "llmfit will remove the cached catalogue entries and return to its built-in catalogue.",
                PrimaryButtonText = "Clear cache",
                CloseButtonText = "Keep cache",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !_onPage) return;

            if (_workflow.TryClear(out var command, out var reason)) Observe(command!, refreshOnCompletion: true);
            else ShowOperation("Clear cache could not start", reason, "", running: false);
        }
        finally
        {
            _confirmingClear = false;
            if (_onPage) RenderActions();
        }
    }

    private void StatusButton_Click(object sender, RoutedEventArgs e) => HandleShortcut(AppShortcut.Refresh);

    private void CancelButton_Click(object sender, RoutedEventArgs e) => HandleShortcut(AppShortcut.Cancel);

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        if (IsToolRun) return false;
        switch (shortcut)
        {
            case AppShortcut.Refresh when StatusButton.IsEnabled:
                _ = RefreshAsync();
                return true;
            case AppShortcut.Cancel when _operation is { IsRunning: true } command && !_cancelling:
                _cancelling = true;
                OperationTitle.Text = "Cancelling...";
                RenderActions();
                command.Cancel();
                return true;
            default:
                return false;
        }
    }

    private void Observe(LongCommand command, bool refreshOnCompletion)
    {
        if (_operation is not null) _operation.Event -= OnCommandEvent;
        _operation = command;
        _cancelling = false;
        ProgressLog.IsExpanded = false;
        command.Event += OnCommandEvent;
        if (command.IsRunning) ShowRunning(command);
        RenderActions();
        _ = CompleteAsync(command, refreshOnCompletion);
    }

    private void OnCommandEvent(LongCommandEvent message)
    {
        if (message is not OutputLineEvent) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_onPage && _operation is { IsRunning: true } command && !_cancelling) ShowRunning(command);
        });
    }

    private void ShowRunning(LongCommand command)
    {
        var lines = command.StdoutLines;
        ShowOperation(UpdatesWorkflow.IsClear(command) ? "Clearing cache..." : "Updating catalogue...",
            lines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l)), string.Join('\n', lines), running: true);
    }

    private async Task CompleteAsync(LongCommand command, bool refreshOnCompletion)
    {
        var outcome = await command.Completion;
        if (!ReferenceEquals(_operation, command)) return;
        command.Event -= OnCommandEvent;
        _cancelling = false;
        var clearing = UpdatesWorkflow.IsClear(command);
        ShowCompleted(CatalogueResult.FromOutcome(outcome, clearing), clearing);
        if (refreshOnCompletion) await RefreshAsync();
        else RenderActions();
    }

    private void ShowCompleted(CatalogueResult result, bool clearing)
    {
        var action = clearing ? "Clear cache" : "Update";
        var state = result.State switch
        {
            LongCommandState.Done => "complete",
            LongCommandState.Cancelled => "cancelled",
            _ => "failed",
        };
        ShowOperation($"{action} {state}", result.Detail, result.Progress, running: false);
    }

    private void ShowOperation(string title, string? detail, string progress, bool running)
    {
        OperationPanel.Visibility = Visibility.Visible;
        OperationTitle.Text = title;
        ActivityBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        ActivityBar.IsIndeterminate = running && Motion.Enabled;
        OperationDetail.Text = detail ?? "";
        OperationDetail.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
        ProgressText.Text = progress;
        ProgressLog.Visibility = string.IsNullOrWhiteSpace(progress) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowSnapshot()
    {
        string? Value(string key) => StateData is { ValueKind: JsonValueKind.Object } data &&
            data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        var state = Value("state");
        _engineReady = state != "no-engine";
        ShowEngineError(Value("engineError"));
        ShowEngineVersions(Value("engineVersion"), Value("manifestVersion"), Value("commit"));
        ShowCache(Value("cache") is { } cache ? new CatalogueStatus(cache, Failed: false) : null);
        UpdateOptionsPanel.IsExpanded = state == "options";
        ApplyAvailability(state switch { "running" => "A cache command is running.", "busy" => "Another task is running (download).", _ => null },
            ownCommand: state == "running", hasNetwork: state != "no-network");

        var progress = Value("progress") ?? "";
        var detail = Value("detail") ?? "";
        if (state == "running") ShowOperation("Updating catalogue...", detail, progress, running: true);
        else if (Enum.TryParse<LongCommandState>(state, ignoreCase: true, out var end))
            ShowCompleted(new CatalogueResult(end, detail, progress), clearing: false);
    }

    private static async Task<bool> ConfirmStopOnCloseAsync()
    {
        if (ActiveCatalogueCommand is not { } command || App.MainWindow?.Content?.XamlRoot is not { } root) return true;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "A cache command is running",
            Content = "Stop the command and close the app?",
            PrimaryButtonText = "Stop and close",
            CloseButtonText = "Keep open",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        command.Cancel();
        return true;
    }

    private static async Task StopOnShutdownAsync()
    {
        if (ActiveCatalogueCommand is not { } command) return;
        command.Cancel();
        await command.Completion;
    }
}
