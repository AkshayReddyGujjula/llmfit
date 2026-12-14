using System.Runtime.InteropServices;
using LlmFitWindows.App.Pages.GetModels;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.ViewState.ModelDetail;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using static LlmFitWindows.App.Pages.GetModels.PageLayout;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// The Get models page: llmfit's <c>hf-search</c>, <c>download</c> (live progress, Cancel, done, failed or cancelled)
/// and <c>run</c> (a terminal chat, or a background llama-server with Stop). The work lives in
/// <see cref="GetModelsSession.Shared"/>, so a download or a server keeps showing after the user leaves and comes back.
/// In UI walk runs the page draws <see cref="AppPageBase.StateData"/> and never runs llmfit.
/// </summary>
public sealed partial class GetModelsPage : AppPageBase
{
    private const string InstallCommand = "winget install llama.cpp";
    private GetModelsSession? _session;
    private CancellationTokenSource? _runToolsCheck;
    private bool? _runToolsAvailable;
    private bool _loaded;
    private bool _prefilled;
    private int _renderQueued;
    private string? _downloadKey;
    private string? _serverKey;
    private SearchState? _lastSearch;
    private FileListState? _lastFiles;
    private readonly List<Button> _searchRowButtons = [];
    private IReadOnlyList<string> _latestDownloadLog = [];
    private IReadOnlyList<string>? _renderedDownloadLog;
    private IReadOnlyList<string> _latestServerLog = [];
    private IReadOnlyList<string>? _renderedServerLog;

    public GetModelsPage()
    {
        InitializeComponent();
        InstallCommandText.Text = InstallCommand;
        PageColumn.SizeChanged += (_, e) => Relayout(e.NewSize.Width);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _prefilled = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        try
        {
            if (IsToolRun)
            {
                var state = GetModelsStateData.FromJson(StateData);
                _runToolsAvailable = state.LlamaCppRunToolsAvailable;
                Prefill(state, handoff: null);
                var showRunSetup = StateData is { } data && data.ValueKind == System.Text.Json.JsonValueKind.Object
                    && data.TryGetProperty("showRunSetup", out var show) && show.ValueKind == System.Text.Json.JsonValueKind.True;
                Render(state, onScrolled: () =>
                {
                    if (showRunSetup) ScrollTo(ServerCard, () => IsReady = true);
                    else IsReady = true;
                });
                return;
            }
            _session = GetModelsSession.Shared;
            _session.Changed += OnSessionChanged;
            _runToolsAvailable = null;
            var live = _session.State;
            Prefill(live, ModelDetailHandoff.Take());
            Render(live);
            _ = CheckRunToolsAsync(_session);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "GetModels: load");
        }
        IsReady = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        _runToolsCheck?.Cancel();
        if (_session is not null) _session.Changed -= OnSessionChanged;
        _session?.CancelSearch();
        _session = null;
    }

    private async Task CheckRunToolsAsync(GetModelsSession session)
    {
        using var check = new CancellationTokenSource();
        _runToolsCheck = check;
        try
        {
            var available = await session.CheckLlamaCppRunToolsAsync(check.Token);
            if (check.IsCancellationRequested) return;
            _runToolsAvailable = available;
            RenderRunPrerequisite(session.State.Server);
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "GetModels: check llama.cpp");
        }
        finally
        {
            if (ReferenceEquals(_runToolsCheck, check)) _runToolsCheck = null;
        }
    }

    private void OnSessionChanged()
    {
        if (Interlocked.Exchange(ref _renderQueued, 1) != 0) return;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            Volatile.Write(ref _renderQueued, 0);
            if (_loaded && _session is { } s) Render(s.State);
        }))
        {
            Volatile.Write(ref _renderQueued, 0);
        }
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        switch (shortcut)
        {
            case AppShortcut.Search:
                QueryBox.Focus(FocusState.Keyboard);
                return true;
            case AppShortcut.Cancel:
                if (_session is not { } s) return false;
                var st = s.State;
                if (st.Search.Phase == SearchPhase.Searching) { s.CancelSearch(); return true; }
                if (st.DownloadRunning) { s.CancelDownload(); return true; }
                if (st.ChatRunning) { s.StopChat(); return true; }
                return false;
            default:
                return false;
        }
    }

    // ---------------- prefill ----------------

    /// <summary>Fills the boxes once per visit: from Model detail's Download or Run button, the route's model name,
    /// or what the session last used. Only text the user can still change.</summary>
    private void Prefill(GetModelsViewState s, ModelHandoffRequest? handoff)
    {
        if (_prefilled) return;
        _prefilled = true;
        var routeModel = Route?.Parameter;

        if (s.Search.Query.Length > 0) QueryBox.Text = s.Search.Query;
        else if ((handoff?.ModelName ?? routeModel) is { } q) QueryBox.Text = q;
        LimitBox.Text = s.Search.LimitText ?? s.Search.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

        DownloadModelBox.Text = handoff is { Action: ModelHandoffAction.Download }
            ? handoff.Repo ?? handoff.ModelName
            : s.Download.Model.Length > 0 ? s.Download.Model : routeModel ?? "";
        if (handoff is { Action: ModelHandoffAction.Download, Quant: { } hq }) QuantBox.Text = hq;
        else if (s.Download.Quant is { } quant) QuantBox.Text = quant;
        BudgetBox.Text = s.Download.Budget ?? "";
        if (s.Download.OutputDir is { } od) OutputDirBox.Text = od;
        ModelsDirBox.Text = s.ModelsDir ?? "";

        // llmfit run matches part of a GGUF file name, so the catalogue name's last part is a good start.
        string? runModel = s.Server.Model.Length > 0 ? s.Server.Model : null;
        if (handoff is { Action: ModelHandoffAction.Run }) runModel = LastPart(handoff.ModelName);
        else if (runModel is null && s.Download is { Phase: TaskPhase.Done })
            runModel = s.Download.RunTarget
                ?? (!s.Download.IsSharded && s.Download.SavedTo is { } saved && !Directory.Exists(saved) ? saved : null);
        else if (runModel is null && routeModel is not null) runModel = LastPart(routeModel);
        RunModelBox.Text = runModel ?? "";
        PortBox.Text = s.Server.Port ?? "";

        if (handoff is { Action: ModelHandoffAction.Download }) DownloadButton.StartBringIntoView();
        else if (handoff is { Action: ModelHandoffAction.Run }) ScrollTo(ServerCard, after: null);
    }

    private static string LastPart(string name)
    {
        var slash = name.LastIndexOf('/');
        return slash >= 0 && slash < name.Length - 1 ? name[(slash + 1)..] : name;
    }

    // ---------------- render ----------------

    private void Render(GetModelsViewState s, Action? onScrolled = null)
    {
        var searching = s.Search.Phase == SearchPhase.Searching;
        var ours = searching || s.DownloadRunning || s.ServerRunning || s.ChatRunning;
        var blocked = s.Busy is not null;
        if (blocked && !ours) BusyBar.Show(NoticeKind.Info, "One task at a time", s.Busy);
        else BusyBar.Hide();

        DownloadButton.IsEnabled = !blocked;
        ListFilesButton.IsEnabled = !blocked;
        StartServerButton.IsEnabled = !blocked;
        ChatButton.IsEnabled = !blocked;
        foreach (var b in new Control[] { DownloadButton, StartServerButton, ChatButton })
            ToolTipService.SetToolTip(b, blocked ? s.Busy : null);
        ToolTipService.SetToolTip(ListFilesButton, s.Busy ?? "--list");
        CancelDownloadButton.Visibility = Vis(s.DownloadRunning);
        StopServerButton.Visibility = Vis(s.ServerRunning);
        StopChatButton.Visibility = Vis(s.ChatRunning);

        if (!s.NetworkAvailable) NetworkBar.Show(NoticeKind.Warning, "No network",
            "Windows reports no network connection. Search and download need HuggingFace.");
        else NetworkBar.Hide();

        RenderSearch(s.Search, blocked, s.Busy);
        RenderDownload(s);
        RenderRunPrerequisite(s.Server);
        RenderServer(s.Server, s.ServerNotice);

        ChatStatusText.Text = s.Chat.Message ?? "";
        ChatStatusText.Visibility = Vis(!string.IsNullOrEmpty(s.Chat.Message));

        // When a download or the server starts or ends, bring its part of the page into view (once per change, so
        // the user's own scrolling is never fought).
        var downloadKey = s.Download.Phase == TaskPhase.Idle && s.Files.Phase == TaskPhase.Idle ? null : $"{s.Download.Phase}|{s.Files.Phase}";
        var serverKey = s.Server.Phase == ServerPhase.Idle ? null : s.Server.Phase.ToString();
        FrameworkElement? target = null;
        if (serverKey is not null && serverKey != _serverKey) target = s.Server.LlamaCppMissing ? RunPrerequisite : RunButtons;
        else if (downloadKey is not null && downloadKey != _downloadKey)
            target = s.Download.Phase == TaskPhase.Idle && s.Files.Phase != TaskPhase.Running ? FilesPanel : DownloadButton;
        _downloadKey = downloadKey;
        _serverKey = serverKey;
        if (target is not null) ScrollTo(target, onScrolled);
        else onScrolled?.Invoke();
    }

    /// <summary>Scrolls so <paramref name="target"/> is near the top, after layout, without animation.</summary>
    private void ScrollTo(FrameworkElement target, Action? after)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (_loaded && target.Visibility == Visibility.Visible)
                {
                    Scroller.UpdateLayout();
                    var y = target.TransformToVisual(Scroller).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                    Scroller.ChangeView(null, Math.Max(0, Scroller.VerticalOffset + y - 16), null, disableAnimation: true);
                }
            }
            finally { after?.Invoke(); }
        });
    }

    private void RenderSearch(SearchState s, bool blocked, string? busy)
    {
        var searching = s.Phase == SearchPhase.Searching;
        SearchButton.IsEnabled = !blocked && !searching;
        ToolTipService.SetToolTip(SearchButton, blocked && !searching ? busy : null);
        CancelSearchButton.Visibility = Vis(searching);
        SearchLoading.Visibility = Vis(searching);

        var changed = _lastSearch is null
            || _lastSearch.Phase != s.Phase
            || !string.Equals(_lastSearch.Query, s.Query, StringComparison.Ordinal)
            || !string.Equals(_lastSearch.Message, s.Message, StringComparison.Ordinal)
            || !ReferenceEquals(_lastSearch.Rows, s.Rows);

        if (changed)
        {
            _lastSearch = s;
            _searchRowButtons.Clear();
            SearchResults.Children.Clear();
            SearchResults.Visibility = Vis(s.Phase == SearchPhase.Results);
            SearchEmpty.Visibility = Vis(s.Phase is SearchPhase.NoResults or SearchPhase.NoNetwork or SearchPhase.Failed);
            switch (s.Phase)
            {
                case SearchPhase.NoResults:
                    SearchEmpty.Glyph = "\uE721";
                    SearchEmpty.Title = "No GGUF models found";
                    SearchEmpty.Body = s.Message ?? "";
                    break;
                case SearchPhase.NoNetwork:
                    SearchEmpty.Glyph = "\uF384";
                    SearchEmpty.Title = "No network";
                    SearchEmpty.Body = "Windows reports no network connection, so the app did not run hf-search. llmfit prints the same \"No GGUF models found\" line offline as for a search with no hits.";
                    break;
                case SearchPhase.Failed:
                    SearchEmpty.Glyph = "\uE783";
                    SearchEmpty.Title = "The search did not finish";
                    SearchEmpty.Body = s.Message ?? "";
                    break;
                case SearchPhase.Results:
                    SearchResults.Children.Add(Text($"{s.Rows.Count} repositories for \"{s.Query}\"", "AppBodySmallSecondaryTextStyle"));
                    foreach (var row in s.Rows) SearchResults.Children.Add(ResultRow(row));
                    break;
            }
        }

        foreach (var btn in _searchRowButtons)
        {
            btn.IsEnabled = !blocked;
            ToolTipService.SetToolTip(btn, blocked ? busy : null);
        }
    }

    private Border ResultRow(Core.Wire.HfSearchRow row)
    {
        var name = Text(row.Repository, "AppBodyTextStyle", semiBold: true, select: true);
        var type = Text(row.Type.Length > 0 ? row.Type : "-", "AppCaptionTextStyle");
        var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(name);
        info.Children.Add(type);

        var download = new Button { Content = "Download", Tag = row.Repository };
        download.Click += RowDownload_Click;
        AutomationName(download, $"Download {row.Repository}");
        var files = new Button { Content = "List files", Tag = row.Repository };
        files.Click += RowFiles_Click;
        AutomationName(files, $"List the GGUF files in {row.Repository}");
        _searchRowButtons.Add(files);
        _searchRowButtons.Add(download);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(files);
        buttons.Children.Add(download);

        var g = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(info);
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        return new Border
        {
            Child = g,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeBrush"],
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SurfaceAltBrush"],
        };
    }

    private static void AutomationName(DependencyObject o, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(o, name);

    private void RenderDownload(GetModelsViewState s)
    {
        var d = s.Download;
        var f = s.Files;
        var listing = f.Phase == TaskPhase.Running;
        ProgressPanel.Visibility = Vis(d.Phase == TaskPhase.Running || listing);
        if (d.Phase == TaskPhase.Running)
        {
            // Before llmfit's first percent line: a small ring, not an animated bar (nothing is invented).
            DownloadProgress.Visibility = Vis(d.Percent is not null);
            WaitRing.IsActive = d.Percent is null;
            WaitRing.Visibility = Vis(d.Percent is null);
            if (d.Percent is { } p) DownloadProgress.Value = Math.Clamp(p, 0, 100);
            ProgressPercentText.Text = d.PercentText is null ? "" : d.PercentText + "%";
            ProgressStatusText.Text = d.Status ?? $"Starting llmfit download {d.Model}...";
            ChosenRepoText.Text = d.ChosenRepo is null ? "" : $"llmfit chose the first search result: {d.ChosenRepo}";
            ChosenRepoText.Visibility = Vis(d.ChosenRepo is not null);
        }
        else if (listing)
        {
            DownloadProgress.Visibility = Visibility.Collapsed;
            WaitRing.IsActive = true;
            WaitRing.Visibility = Visibility.Visible;
            ProgressPercentText.Text = "";
            ProgressStatusText.Text = $"Listing the GGUF files in {f.Repo}...";
            ChosenRepoText.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrEmpty(s.DownloadNotice))
        {
            DownloadResultBar.Show(NoticeKind.Warning, "The download did not start", s.DownloadNotice);
        }
        else
        {
            switch (d.Phase)
            {
                case TaskPhase.Done:
                    DownloadResultBar.Show(NoticeKind.Success, "Download complete",
                        d.SavedLine ?? (d.SavedTo is null ? null : "Saved to: " + d.SavedTo));
                    break;
                case TaskPhase.Failed:
                    DownloadResultBar.Show(NoticeKind.Error, "The download did not finish", d.ErrorLines.Count > 0 ? "llmfit said:" : d.Message);
                    break;
                case TaskPhase.Cancelled:
                    DownloadResultBar.Show(NoticeKind.Info, "Download cancelled", d.Message);
                    break;
                default:
                    DownloadResultBar.Hide();
                    break;
            }
        }
        var errorLines = d.Phase is TaskPhase.Failed or TaskPhase.Cancelled ? d.ErrorLines : [];
        DownloadErrorText.Text = string.Join("\n", errorLines);
        DownloadErrorSurface.Visibility = Vis(errorLines.Count > 0);

        // download --list (rebuild only when file-list data changes so focus is preserved)
        var filesChanged = _lastFiles is null
            || _lastFiles.Phase != f.Phase
            || !string.Equals(_lastFiles.Repo, f.Repo, StringComparison.Ordinal)
            || !string.Equals(_lastFiles.Message, f.Message, StringComparison.Ordinal)
            || !ReferenceEquals(_lastFiles.Rows, f.Rows)
            || !ReferenceEquals(_lastFiles.ErrorLines, f.ErrorLines);
        if (filesChanged)
        {
            _lastFiles = f;
            FilesPanel.Visibility = Vis(f.Phase is TaskPhase.Done or TaskPhase.Failed or TaskPhase.Cancelled);
            FilesList.Children.Clear();
            switch (f.Phase)
            {
                case TaskPhase.Done:
                    FilesTitle.Text = $"GGUF files in {f.Repo}";
                    FilesList.Children.Add(Row(["Filename", "Size"], header: true, firstWeight: 4));
                    foreach (var r in f.Rows)
                    {
                        FilesList.Children.Add(Divider());
                        FilesList.Children.Add(Row([r.Filename, r.Size], firstWeight: 4));
                    }
                    break;
                case TaskPhase.Failed:
                    FilesTitle.Text = $"llmfit could not list the files in {f.Repo}";
                    FilesList.Children.Add(Text(f.Message ?? "", "AppBodySmallTextStyle", select: true));
                    if (f.ErrorLines.Count > 0)
                        FilesList.Children.Add(new Border
                        {
                            Style = (Style)Resources["CodeSurfaceStyle"],
                            Child = new TextBlock { Style = (Style)Resources["CodeTextStyle"], Text = string.Join("\n", f.ErrorLines) },
                        });
                    break;
                case TaskPhase.Cancelled:
                    FilesTitle.Text = "Listing cancelled";
                    break;
            }
        }

        _latestDownloadLog = d.Log;
        DownloadLogExpander.Visibility = Vis(d.Log.Count > 0);
        if (DownloadLogExpander.IsExpanded && !ReferenceEquals(_renderedDownloadLog, d.Log))
        {
            _renderedDownloadLog = d.Log;
            DownloadLogText.Text = string.Join("\n", d.Log);
        }
    }

    private void RenderRunPrerequisite(ServerState server)
    {
        var missing = server.LlamaCppMissing || _runToolsAvailable == false;
        RunPrerequisite.Visibility = Vis(missing || _runToolsAvailable is null);
        RunPrerequisiteHeading.Text = missing ? "This needs llama.cpp on this PC." : "Run and chat need llama.cpp.";
        RunPrerequisiteText.Text = missing ? "To install it, run this command in Terminal." : "If needed, install it in Terminal.";
    }

    private void CopyInstallCommand_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetText(InstallCommand);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            InstallCopyStatus.Text = "Command copied.";
        }
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException)
        {
            InstallCopyStatus.Text = "Could not copy the command.";
        }
    }

    private void RenderServer(ServerState s, string? serverNotice)
    {
        ServerStarting.Visibility = Vis(s.Phase == ServerPhase.Starting);
        if (s.Phase == ServerPhase.Starting)
            ServerStarting.Text = string.IsNullOrEmpty(s.StartLine) ? "Starting llmfit run..." : s.StartLine;
        ServerRunningPanel.Visibility = Vis(s.Phase == ServerPhase.Running);
        if (s.Phase == ServerPhase.Running)
        {
            ServerPortText.Text = s.Port is null ? "llama-server" : $"llama-server on port {s.Port}";
            ServerWhereText.Text = s.ListeningLine is null ? s.StartLine ?? "" : $"{s.StartLine}\n{s.ListeningLine}";
        }
        if (!string.IsNullOrEmpty(serverNotice))
        {
            ServerResultBar.Show(NoticeKind.Warning, "Could not start", serverNotice);
        }
        else
        {
            switch (s.Phase)
            {
                case ServerPhase.Stopped:
                    ServerResultBar.Show(NoticeKind.Info, "Server stopped", s.Message);
                    break;
                case ServerPhase.Ended:
                    ServerResultBar.Show(NoticeKind.Info, "Server ended", s.Message);
                    break;
                case ServerPhase.Failed:
                    ServerResultBar.Show(NoticeKind.Error, "llmfit run did not start the model", s.ErrorLines.Count > 0 ? "llmfit said:" : s.Message);
                    break;
                default:
                    ServerResultBar.Hide();
                    break;
            }
        }
        var lines = s.Phase == ServerPhase.Failed ? s.ErrorLines : [];
        ServerErrorText.Text = string.Join("\n", lines);
        ServerErrorSurface.Visibility = Vis(lines.Count > 0);
        _latestServerLog = s.Log;
        ServerLogExpander.Visibility = Vis(s.Log.Count > 0);
        if (ServerLogExpander.IsExpanded && !ReferenceEquals(_renderedServerLog, s.Log))
        {
            _renderedServerLog = s.Log;
            ServerLogText.Text = string.Join("\n", s.Log.TakeLast(200));
        }
    }

    private void DownloadLogExpander_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (!ReferenceEquals(_renderedDownloadLog, _latestDownloadLog))
        {
            _renderedDownloadLog = _latestDownloadLog;
            DownloadLogText.Text = string.Join("\n", _latestDownloadLog);
        }
    }

    private void ServerLogExpander_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (!ReferenceEquals(_renderedServerLog, _latestServerLog))
        {
            _renderedServerLog = _latestServerLog;
            ServerLogText.Text = string.Join("\n", _latestServerLog.TakeLast(200));
        }
    }

    private void Relayout(double width)
    {
        if (width <= 0) return;
        Flow(DownloadOptionsGrid, [QuantPanel, BudgetPanel, OutputDirPanel, ModelsDirPanel], width < 640 ? 1 : 2);
        Flow(RunOptionsGrid, [PortPanel, NglPanel, CtxPanel], width < 560 ? 1 : 3);
    }

    // ---------------- actions ----------------

    private GetModelsSession? Live => IsToolRun ? null : _session;

    private void QueryBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        if (Live is not { } s) return;
        var st = s.State;
        if (st.Busy is not null && st.Search.Phase != SearchPhase.Searching) return;
        StartSearch();
    }

    private void SearchButton_Click(object sender, RoutedEventArgs e) => StartSearch();

    private void CancelSearchButton_Click(object sender, RoutedEventArgs e) => Live?.CancelSearch();

    private async void StartSearch()
    {
        if (Live is not { } s) return;
        if (!CliNumber.TryParseUnsigned(LimitBox.Text, 0, ulong.MaxValue, out var limit, out var error, "Number of results"))
        {
            _lastSearch = null;
            SearchResults.Visibility = Visibility.Collapsed;
            SearchLoading.Visibility = Visibility.Collapsed;
            SearchEmpty.Glyph = "\uE783";
            SearchEmpty.Title = "Invalid search option";
            SearchEmpty.Body = error ?? "";
            SearchEmpty.Visibility = Visibility.Visible;
            return;
        }
        try { await s.SearchAsync(QueryBox.Text, limit); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: search"); }
    }

    private bool TryBuildDownloadRequest(out DownloadRequest? request, out string? error)
    {
        request = null;
        if (!CliNumber.TryParseDouble(BudgetBox.Text, out var budget, out error, "Memory budget"))
            return false;
        request = new DownloadRequest
        {
            Model = DownloadModelBox.Text,
            Quant = QuantBox.Text,
            Budget = budget,
            OutputDir = OutputDirBox.Text,
        };
        return true;
    }

    private async void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (Live is not { } s) return;
        if (!TryBuildDownloadRequest(out var request, out var error))
        {
            s.SetDownloadNotice(error);
            return;
        }
        s.ModelsDir = ModelsDirBox.Text;
        try { await s.StartDownloadAsync(request!); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: download"); }
    }

    private async void ListFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (Live is not { } s) return;
        s.ModelsDir = ModelsDirBox.Text;
        try { await s.ListFilesAsync(DownloadModelBox.Text); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: list files"); }
    }

    private void RowDownload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string repo }) return;
        DownloadModelBox.Text = repo;
        DownloadButton.StartBringIntoView();
        DownloadButton_Click(sender, e);
    }

    private void RowFiles_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string repo }) return;
        DownloadModelBox.Text = repo;
        DownloadButton.StartBringIntoView();
        ListFilesButton_Click(sender, e);
    }

    private void CancelDownloadButton_Click(object sender, RoutedEventArgs e) => Live?.CancelDownload();

    private bool TryBuildRunRequest(bool server, out RunRequest? request, out string? error)
    {
        request = null;
        ulong? port = null;
        if (server && !CliNumber.TryParseUnsigned(PortBox.Text, 0, ushort.MaxValue, out port, out error, "Port"))
            return false;
        if (!CliNumber.TryParseInt32(NglBox.Text, out var ngl, out error, "GPU layers"))
            return false;
        if (!CliNumber.TryParseUnsigned(CtxBox.Text, 0, uint.MaxValue, out var ctx, out error, "Context size"))
            return false;
        request = new RunRequest
        {
            Model = RunModelBox.Text,
            Port = port is { } p ? (int)p : null,
            Ngl = ngl,
            CtxSizeU32 = ctx is { } c ? (uint)c : null,
        };
        error = null;
        return true;
    }

    private async void StartServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (Live is not { } s) return;
        if (!TryBuildRunRequest(server: true, out var request, out var error))
        {
            s.SetServerNotice(error);
            return;
        }
        s.ModelsDir = ModelsDirBox.Text;
        try { await s.StartServerAsync(request!); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: start server"); }
    }

    private void StopServerButton_Click(object sender, RoutedEventArgs e) => Live?.StopServer();

    private async void ChatButton_Click(object sender, RoutedEventArgs e)
    {
        if (Live is not { } s) return;
        if (!TryBuildRunRequest(server: false, out var request, out var error))
        {
            s.SetServerNotice(error);
            return;
        }
        s.ModelsDir = ModelsDirBox.Text;
        try { await s.OpenChatAsync(request!); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: chat"); }
    }

    private void StopChatButton_Click(object sender, RoutedEventArgs e) => Live?.StopChat();

    private void ModelsDirBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Live is { } s) s.ModelsDir = ModelsDirBox.Text;
    }

    private async void OutputDirBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        try { if (await PickFolderAsync() is { } p) OutputDirBox.Text = p; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: choose folder"); }
    }

    private async void ModelsDirBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        try
        {
            if (await PickFolderAsync() is { } p)
            {
                ModelsDirBox.Text = p;
                if (Live is { } s) s.ModelsDir = p;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: choose folder"); }
    }
}
