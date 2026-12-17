using System.Globalization;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text.Json;
using LlmFitWindows.App.Controls;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.About;
using LlmFitWindows.Core.ViewState.Updates;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Pages;

public sealed partial class UpdatesPage : AppPageBase
{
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
        EngineVersionText.Text = "-";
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
        Runner.BusyChanged += OnBusyChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        if (Runner.Current is { Kind: LlmFitCommandKind.Update } command)
            Observe(command, refreshOnCompletion: command.IsRunning);
        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_onPage) return;
        _onPage = false;
        Runner.BusyChanged -= OnBusyChanged;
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

        try
        {
            StatusLoading.Visibility = Visibility.Visible;
            RenderActions();
            var engine = await EngineHost.Shared.CheckEngineAsync(refresh.Token);
            var manifest = await Task.Run(() => EngineManifestReader.ReadFile(
                Path.Combine(Path.GetDirectoryName(engine.ExePath) ?? "", AboutLoader.EngineManifestFileName)), refresh.Token);
            if (refresh.IsCancellationRequested) return;

            _engineReady = engine.State == EngineState.Ready;
            ShowEngineVersion(engine, manifest);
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
            try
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
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Program.Log.LogWarning(ex, "Updates: could not show the end of the engine and cache check.");
            }
        }
    }

    private async Task<CatalogueStatus> ReadCacheAsync(CancellationToken ct)
    {
        var result = await _workflow.ReadStatusAsync(ct);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>The same engine line and details as About.</summary>
    private void ShowEngineVersion(EngineStatus status, EngineManifestReader.ReadResult manifest)
    {
        var info = AboutViewStateBuilder.BuildEngineInfo(status, manifest);
        EngineVersionText.Text = info.VersionSummary;
        EngineDetailsText.Text = info.Details ?? "";
        EngineDetailsPanel.Visibility = info.Details is null ? Visibility.Collapsed : Visibility.Visible;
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
        CacheMeaning.Text = status?.Meaning ?? "";
        CacheMeaning.Visibility = status?.Meaning is null ? Visibility.Collapsed : Visibility.Visible;
        CacheText.Text = string.IsNullOrWhiteSpace(status?.Text) ? "-" : status.Text;
    }

    // Follows whatever holds the shared long-task slot (BusyKind), so an hf-search started on Get models also
    // blocks Update and Clear cache here.
    private void RenderActions() => ApplyAvailability(Runner.BusyKind, _workflow.HasNetwork);

    private void ApplyAvailability(LlmFitCommandKind? busyKind, bool hasNetwork)
    {
        var actions = UpdatesAvailability.For(busyKind, _engineReady, checking: _refresh is not null,
            _confirmingClear, hasNetwork, _cancelling);
        UpdateButton.IsEnabled = actions.CanUpdate;
        ClearButton.IsEnabled = actions.CanClear;
        StatusButton.IsEnabled = actions.CanCheckStatus;
        CancelButton.Visibility = actions.ShowCancel ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = actions.CanCancel;
        UpdateReason.Text = actions.Reason ?? "";
        UpdateReason.Visibility = actions.Reason is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>True (and the controls redrawn) when another long task took the slot since they were last drawn.</summary>
    private bool SlotTakenSinceRender()
    {
        if (Runner.BusyKind is null) return false;
        RenderActions();
        return true;
    }

    private void OnBusyChanged() => QueueAvailability();

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e) => QueueAvailability();

    private void QueueAvailability() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_onPage) RenderActions();
    });

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun || !UpdateButton.IsEnabled || SlotTakenSinceRender()) return;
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
        UpdateButton.IsEnabled = false; // until the start is decided (the version check may still run)
        LongStart start;
        try { start = await _workflow.TryUpdateAsync(new(trending, downloads, TokenBox.Password)); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "Updates: start");
            RenderActions();
            return;
        }
        if (!_onPage) return;
        if (!start.Started)
        {
            ShowOperation("Update could not start", start.Reason, "", running: false);
            RenderActions();
            return;
        }

        TokenBox.Password = "";
        Observe(start.Command!, refreshOnCompletion: true);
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
        if (IsToolRun || !ClearButton.IsEnabled || XamlRoot is not { } root || SlotTakenSinceRender()) return;
        _confirmingClear = true;
        RenderActions();
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = "Clear the updated model list?",
                Content = "llmfit deletes the model list that Update downloaded and uses its built-in list again. Models you have downloaded stay on this PC.",
                PrimaryButtonText = "Clear cache",
                CloseButtonText = "Keep cache",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !_onPage) return;

            var start = await _workflow.TryClearAsync();
            if (!_onPage) return;
            if (start.Started) Observe(start.Command!, refreshOnCompletion: true);
            else ShowOperation("Clear cache could not start", start.Reason, "", running: false);
        }
        finally
        {
            _confirmingClear = false;
            if (_onPage)
            {
                RenderActions();
                (ClearButton.IsEnabled ? ClearButton : CancelButton).Focus(FocusState.Programmatic); // it was off while the question was open, so the focus left it
            }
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
        try
        {
            var outcome = await command.Completion;
            LlmFitWindows.Core.ViewState.Models.CatalogueRevision.AdvanceAfter(outcome);
            if (!ReferenceEquals(_operation, command)) return;
            command.Event -= OnCommandEvent;
            _cancelling = false;
            var clearing = UpdatesWorkflow.IsClear(command);
            ShowCompleted(CatalogueResult.FromOutcome(outcome, clearing), clearing);
            if (refreshOnCompletion) await RefreshAsync();
            else RenderActions();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Updates: could not show the end of an update or cache clear.");
            try { StopShowingRun(command); }
            catch (Exception again) when (again is not OutOfMemoryException)
            {
                Program.Log.LogWarning(again, "Updates: could not show that an update or cache clear is over.");
            }
        }
    }

    /// <summary>After an error in showing the end: the command is over, so nothing may look as if it still ran.</summary>
    private void StopShowingRun(LongCommand command)
    {
        if (!ReferenceEquals(_operation, command)) return;
        command.Event -= OnCommandEvent;
        _cancelling = false;
        RenderActions();
        if (ActivityBar.Visibility == Visibility.Visible)
            ShowOperation("The result could not be shown", "Check the status to see the catalogue as it is now.", "", running: false);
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
        if (StateData is { ValueKind: JsonValueKind.Object } engineData)
        {
            var (status, manifest) = AboutViewStateBuilder.EngineFromStateData(engineData);
            ShowEngineVersion(status, manifest);
        }
        ShowCache(Value("cache") is { } cache ? new CatalogueStatus(cache, Failed: false) : null);
        UpdateOptionsPanel.IsExpanded = state == "options";
        LlmFitCommandKind? busyKind = state switch
        {
            "running" => LlmFitCommandKind.Update,
            "busy" => Value("busyKind") == "hf-search" ? LlmFitCommandKind.HfSearch : LlmFitCommandKind.Download,
            _ => null,
        };
        ApplyAvailability(busyKind, hasNetwork: state != "no-network");

        var progress = Value("progress") ?? "";
        var detail = Value("detail") ?? "";
        if (state == "running") ShowOperation("Updating catalogue...", detail, progress, running: true);
        else if (Enum.TryParse<LongCommandState>(state, ignoreCase: true, out var end))
            ShowCompleted(new CatalogueResult(end, detail, progress), clearing: false);
    }
}
