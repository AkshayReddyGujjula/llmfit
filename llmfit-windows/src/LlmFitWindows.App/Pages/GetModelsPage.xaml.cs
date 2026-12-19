using System.Runtime.InteropServices;
using LlmFitWindows.App.Themes;
using LlmFitWindows.App.Pages.GetModels;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Settings;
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
    private const string InstallCommand = "winget install --id ggml.llamacpp --exact";

    /// <summary>Set by a page that sends the user here for llama.cpp: the next visit opens at "Run with llama.cpp".</summary>
    internal static bool OpenAtRunCard { get; set; }

    private GetModelsSession? _session;
    private CancellationTokenSource? _runToolsCheck;
    private IReadOnlyList<ModelFile> _modelFiles = [];
    private ContentDialog? _question;
    private DownloadQuestion? _asked;
    private int _modelLooks;
    private bool _fillModel;
    private ModelFileBox _model = new();
    private bool _focusHandedOn;
    /// <summary>What the boxes held when the page was last left: they hold it again on the next visit.</summary>
    private static (string Query, string Limit, string Repo, string Quant, string Budget, string OutputDir, ModelFileBox Model, string Port, string Ngl, string Ctx)? _form;
    private bool _loaded;
    private bool _prefilled;
    private int _renderQueued;
    private readonly ResultScroll _scroll = new();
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
        if (StorePackage.IsPackaged) ModelsDirBox.PlaceholderText = ModelFiles.Folder(null); // not llmfit's usual folder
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
            var live = _session.State;
            var handoff = ModelDetailHandoff.Take();
            Prefill(live, handoff);
            _scroll.Opened(live); // an earlier result is no news: the page opens at its top
            Render(live);
            if (handoff is { Action: ModelHandoffAction.FindGguf }) FindGguf(handoff.ModelName);
            if (OpenAtRunCard)
            {
                OpenAtRunCard = false;
                ScrollTo(ServerCard, after: null);
            }
            _ = CheckRunToolsAsync(_session);
            _ = LoadModelFilesAsync(_session, fill: true);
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
        _question?.Hide();
        if (Live is not null)
            _form = (QueryBox.Text, LimitBox.Text, DownloadModelBox.Text, QuantBox.Text, BudgetBox.Text, OutputDirBox.Text, ModelNow(), PortBox.Text, NglBox.Text, CtxBox.Text);
        _runToolsCheck?.Cancel();
        if (_session is not null) _session.Changed -= OnSessionChanged;
        _session?.CancelSearch();
        _session = null;
    }

    /// <summary>False when llmfit gave no answer.</summary>
    private async Task<bool> CheckRunToolsAsync(GetModelsSession session)
    {
        using var check = new CancellationTokenSource();
        _runToolsCheck = check;
        try
        {
            return await session.RefreshRunToolsAsync(check.Token);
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
        return false;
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
        var form = Live is null ? null : _form;

        if (handoff is null && form is { Query.Length: > 0 }) QueryBox.Text = form.Value.Query;
        else if (s.Search.Query.Length > 0) QueryBox.Text = s.Search.Query;
        else if ((handoff?.ModelName ?? routeModel) is { } q) QueryBox.Text = q;
        LimitBox.Text = form?.Limit ?? s.Search.LimitText ?? s.Search.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

        // A search for a GGUF version leaves what was typed here alone: no file is known yet.
        var search = handoff is { Action: ModelHandoffAction.FindGguf };
        DownloadModelBox.Text = search ? form?.Repo ?? s.Download.Model
            : handoff is not null
            ? handoff.Repo ?? handoff.ModelName
            : form?.Repo ?? (s.Download.Model.Length > 0 ? s.Download.Model : routeModel ?? "");
        if (handoff is not null && !search) QuantBox.Text = handoff.Quant ?? "";
        else QuantBox.Text = form?.Quant ?? s.Download.Quant ?? "";
        BudgetBox.Text = form?.Budget ?? s.Download.Budget ?? "";
        OutputDirBox.Text = form?.OutputDir ?? s.Download.OutputDir ?? "";
        ModelsDirBox.Text = s.ModelsDir ?? "";

        // llmfit run matches part of a GGUF file name, so the catalogue name's last part is a good start.
        var model = form?.Model ?? new ModelFileBox(s.Server.Model);
        if (model.From == ModelNameFrom.Page && form is not null && routeModel is not null && !s.ServerRunning && !s.ChatRunning)
            model = model with { Text = "" }; // the page was opened for another model before
        if (handoff is { Action: ModelHandoffAction.Run }) model = model.Typed(LastPart(handoff.ModelName));
        else if (model.Text.Length == 0)
        {
            model = model.Look(s.Download, files: [], running: false);
            if (model.Text.Length == 0 && routeModel is not null) model = new(LastPart(routeModel)) { Taken = model.Taken };
        }
        SetModel(model);
        PortBox.Text = form is { Port.Length: > 0 } ? form.Value.Port : s.Server.Port ?? "";
        NglBox.Text = form?.Ngl ?? "";
        CtxBox.Text = form?.Ctx ?? "";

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
            "Windows reports no network connection. Search and download need Hugging Face.");
        else NetworkBar.Hide();

        RenderSearch(s.Search, blocked, s.Busy);
        RenderDownload(s);
        RunPrerequisite.Visibility = Vis(s.ShowRunSetup);
        LlamaCppFolderText.Text = s.LlamaCppFolderProblem ?? "";
        LlamaCppFolderText.Visibility = Vis(s.LlamaCppFolderProblem is not null);
        ServerBenchmarkText.Visibility = Vis(s.ServerRunning && s.BenchmarkRunning);
        RenderServer(s.Server, s.ServerNoticeText, s.ModelAndLlamaCppMissing);

        ChatStatusText.Text = s.ChatLine ?? "";
        ChatStatusText.Visibility = Vis(!string.IsNullOrEmpty(s.ChatLine));

        // When a download or the server starts or ends, bring its part of the page into view.
        FrameworkElement? target = _scroll.Changed(s, out var downloadDone) switch
        {
            ResultPlace.Download => DownloadButton,
            ResultPlace.Files => FilesPanel,
            ResultPlace.RunSetup => RunPrerequisite,
            ResultPlace.RunButtons => RunButtons,
            _ => null,
        };
        if (Live is { } live)
        {
            if (downloadDone) _ = LoadModelFilesAsync(live, fill: true);
            if (!ReferenceEquals(s.Download.Question, _asked)) _question?.Hide(); // Cancel or a new download has answered it
            if (s.Download.Question is { } question) _ = AskAsync(live, question);
        }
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

        if (!ReferenceEquals(_lastSearch, s)) // every search step makes a new one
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
        var type = Text(GgufSearch.RowLine(row), "AppCaptionTextStyle");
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
        }.Fill("SurfaceAltBrush").Stroke("CardStrokeBrush");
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
            DownloadResultBar.Show(NoticeKind.Warning, "Could not start", s.DownloadNotice);
        }
        else
        {
            switch (d.Phase)
            {
                case TaskPhase.Done:
                    DownloadResultBar.Show(NoticeKind.Success, "Download complete",
                        d.SavedLine ?? (d.SavedTo is null ? null : "Saved to: " + d.SavedTo));
                    break;
                case TaskPhase.Failed when d.RepositoryWithoutGguf is { } repo:
                    DownloadResultBar.Show(NoticeKind.Error, $"llmfit found no GGUF file in {repo}", GgufSearch.NoFileHelp);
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
        foreach (var (button, repo) in new[] { (DownloadFindGguf, d.RepositoryWithoutGguf), (FilesFindGguf, f.RepositoryWithoutGguf) })
        {
            button.Tag = repo;
            button.Visibility = Vis(repo is not null);
            button.IsEnabled = s.Busy is null;
            ToolTipService.SetToolTip(button, s.Busy);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, repo is null ? "Find a GGUF version" : $"Find a GGUF version of {repo}");
        }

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
                    if (f.Rows.Count > 0) FilesList.Children.Add(Text(GgufSearch.OneOfTheseHelp, "AppBodySmallSecondaryTextStyle"));
                    FilesList.Children.Add(Row(["Filename", "Size"], header: true, firstWeight: 4));
                    foreach (var r in f.Rows)
                    {
                        FilesList.Children.Add(Divider());
                        FilesList.Children.Add(Row([r.Filename, r.Size], firstWeight: 4));
                    }
                    break;
                case TaskPhase.Failed:
                    var noGguf = f.RepositoryWithoutGguf;
                    FilesTitle.Text = noGguf is null ? $"llmfit could not list the files in {f.Repo}" : $"llmfit found no GGUF file in {noGguf}";
                    FilesList.Children.Add(Text(noGguf is null ? f.Message ?? "" : GgufSearch.NoFileHelp, "AppBodySmallTextStyle", select: true));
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

    private void LlamaCppSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) App.MainWindow?.Navigate(AppPage.Settings);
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
            InstallStatus.Text = "Command copied.";
        }
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException)
        {
            InstallStatus.Text = "Could not copy the command.";
        }
    }

    private async void CheckAgain_Click(object sender, RoutedEventArgs e)
    {
        const string checking = "Checking...";
        if (Live is not { } s || InstallStatus.Text == checking) return;
        InstallStatus.Text = checking;
        var answered = await CheckRunToolsAsync(s);
        InstallStatus.Text = !_loaded ? "" : !answered ? "llmfit gave no answer. Try again."
            : s.State.LlamaCppRunToolsAvailable == true ? "" : "llama.cpp was not found.";
    }

    private void RenderServer(ServerState s, string? serverNotice, bool needsLlamaCpp)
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
                case ServerPhase.Failed when needsLlamaCpp:
                    ServerResultBar.Show(NoticeKind.Error, "This needs llama.cpp on this PC",
                        "Set it up as described above. llmfit looks for the model file first and said:");
                    break;
                case ServerPhase.Failed:
                    ServerResultBar.Show(NoticeKind.Error, s.ListeningLine is null ? "llmfit run did not start the model" : "The server stopped with an error", s.ErrorLines.Count > 0 ? "llmfit said:" : s.Message);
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
        var blank = string.IsNullOrWhiteSpace(QueryBox.Text);
        if (!CliNumber.TryParseUnsigned(LimitBox.Text, 0, ulong.MaxValue, out var limit, out var error, "Number of results") || blank)
        {
            ShowNoSearch(s, error is null ? "Nothing to search for" : "Invalid search option", error ?? "Type a model name first.");
            return;
        }
        try { await s.SearchAsync(QueryBox.Text, limit); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: search"); }
    }

    private void ShowNoSearch(GetModelsSession s, string title, string body)
    {
        _lastSearch = s.State.Search; // its rows stay hidden until the next search
        SearchResults.Visibility = Visibility.Collapsed;
        SearchLoading.Visibility = Visibility.Collapsed;
        SearchEmpty.Glyph = "\uE783";
        SearchEmpty.Title = title;
        SearchEmpty.Body = body;
        SearchEmpty.Visibility = Visibility.Visible;
    }

    /// <summary>Searches for a GGUF version of a model that has no GGUF file. While another long task runs it only fills
    /// in the words and says why.</summary>
    private void FindGguf(string modelName)
    {
        if (Live is not { } s) return;
        QueryBox.Text = GgufSearch.Words(modelName);
        ScrollTo(SearchCard, after: null);
        if (s.State is { Busy: { } busy, Search.Phase: not SearchPhase.Searching })
            ShowNoSearch(s, "The search has not started", busy + " Then choose Search.");
        else StartSearch();
    }

    private void FindGgufVersion_Click(object sender, RoutedEventArgs e)
    {
        if (Live is null || sender is not Button { Tag: string repo }) return;
        QueryBox.Focus(FocusState.Programmatic); // the button goes off while the search runs
        FindGguf(repo);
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

    /// <summary>Asks before a download that would replace a file or is probably not what the person wants. Leaving the
    /// page while the question is open is a No. One that comes while the page is away is asked on the next visit.</summary>
    private async Task AskAsync(GetModelsSession s, DownloadQuestion question)
    {
        if (ReferenceEquals(_asked, question)) return;
        _asked = question;
        ContentDialog? dialog = null;
        try
        {
            var answer = ContentDialogResult.None;
            while (true)
            {
                if (!_loaded || XamlRoot is not { } root || !ReferenceEquals(s.State.Download.Question, question)) return;
                dialog = _question = new ContentDialog
                {
                    XamlRoot = root,
                    Title = question.Title,
                    Content = question.Text,
                    PrimaryButtonText = question.Yes,
                    CloseButtonText = question.No,
                    DefaultButton = ContentDialogButton.Close,
                };
                try
                {
                    answer = await dialog.ShowAsync();
                    break;
                }
                catch (COMException) // only one question at a time, and the app may be asking whether to close
                {
                    await Task.Delay(500);
                }
            }
            await s.AnswerDownloadAsync(question, yes: answer == ContentDialogResult.Primary && _loaded);
            if (_loaded) (DownloadButton.IsEnabled ? DownloadButton : CancelDownloadButton).Focus(FocusState.Programmatic);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: question before a download"); }
        finally { if (ReferenceEquals(_question, dialog)) _question = null; }
    }

    // ---------------- model file ----------------

    /// <summary>The box as it is now: a text the app did not write came from the person.</summary>
    private ModelFileBox ModelNow() => RunModelBox.Text == _model.Text ? _model : _model = _model.Typed(RunModelBox.Text);

    private void SetModel(ModelFileBox model)
    {
        _model = model;
        RunModelBox.Text = model.Text;
    }

    private static bool ModelInUse(GetModelsSession s) => s.State is { ServerRunning: true } or { ChatRunning: true };

    /// <summary>Reads the models folder again. <paramref name="fill"/>: the Model file box may take a name from it.</summary>
    private async Task LoadModelFilesAsync(GetModelsSession s, bool fill)
    {
        var folder = s.ModelsDir;
        var look = ++_modelLooks;
        _fillModel |= fill;
        var reading = s.ListModelsAsync();
        if (await Task.WhenAny(reading, Task.Delay(1000)) != reading && _loaded && look == _modelLooks)
            ShowModelFilesStatus("Looking in the models folder...");
        var (files, problem) = await reading;
        // The page was left, another folder was chosen, or a newer look is under way, which then fills the box.
        if (!_loaded || look != _modelLooks || folder != s.ModelsDir) return;
        ShowModelFilesStatus(problem);
        _modelFiles = files;
        RunModelBox.PlaceholderText = folder is not null && !Path.IsPathFullyQualified(folder) ? ModelFiles.FullFolder
            : files.Count > 0 || problem is not null ? "Choose a model or type its name" : "No GGUF files in the models folder yet";
        if (!_fillModel) return;
        _fillModel = false;
        SetModel(ModelNow().Look(s.State.Download, files, ModelInUse(s)));
    }

    /// <summary>The line under the box, only while a models folder is slow or gives no answer.</summary>
    private void ShowModelFilesStatus(string? text)
    {
        ModelFilesStatus.Text = text ?? "";
        ModelFilesStatus.Visibility = Vis(!string.IsNullOrEmpty(text));
    }

    private void ShowModelFiles(string text)
    {
        RunModelBox.ItemsSource = ModelFiles.Find(_modelFiles, text).Select(file => file.Name).ToList();
        RunModelBox.IsSuggestionListOpen = true;
    }

    private async Task OpenModelListAsync()
    {
        if (Live is not { } s) return;
        UseModelsDir(); // a folder just typed counts, also when this box hears of the click before that one
        var folder = s.ModelsDir;
        var focus = FocusManager.GetFocusedElement(XamlRoot);
        await LoadModelFilesAsync(s, fill: false);
        if (!_loaded || folder != s.ModelsDir || MovedElsewhere(focus)) return;
        ShowModelFiles("");
    }

    /// <summary>True when the focus went to something outside the Model file box since it was at <paramref name="before"/>.
    /// The arrow in the box can be clicked while the focus is elsewhere: that alone is no move.</summary>
    private bool MovedElsewhere(object? before)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject now || now.Equals(before)) return false;
        for (var e = now; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e))
            if (e.Equals(RunModelBox)) return false;
        return true;
    }

    private static bool CanHoldFocus(UIElement element)
    {
        for (var e = element; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e) as UIElement)
            if (e is { Visibility: Visibility.Collapsed } or Control { IsEnabled: false }) return false;
        return true;
    }

    /// <summary>When Download goes off or a panel closes, Windows hands the focus on to this box: that is not a click here.</summary>
    private void RunModelBox_GettingFocus(UIElement sender, GettingFocusEventArgs e) =>
        _focusHandedOn = e.OldFocusedElement is FrameworkElement old && (!old.IsLoaded || !CanHoldFocus(old));

    /// <summary>A click in the box opens the whole list. Tab only moves through: there Enter opens it.</summary>
    private void RunModelBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (!_focusHandedOn && (e.OriginalSource as Control)?.FocusState == FocusState.Pointer) _ = OpenModelListAsync();
    }

    private void RunModelBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (sender.Text == _model.Text) return; // the app's own text, which can arrive here as UserInput
        ModelNow();
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) ShowModelFiles(sender.Text);
    }

    /// <summary>The arrow in the box, or Enter: open the whole list.</summary>
    private void RunModelBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is null) _ = OpenModelListAsync();
        else _model = _model.Typed(sender.Text); // also when it is the name that was there
    }

    /// <summary>After a start from this card: llama.cpp may have been installed since the note was shown, and a name
    /// that fits several files needs a choice.</summary>
    private void AfterRunStart(GetModelsSession s, string? folder, string? refusal)
    {
        if (!_loaded) return;
        if (s.State.LlamaCppRunToolsAvailable == false) _ = CheckRunToolsAsync(s);
        if (refusal != GetModelsSession.SeveralFiles || folder != s.ModelsDir) return;
        RunModelBox.Focus(FocusState.Programmatic);
        ShowModelFiles(RunModelBox.Text);
    }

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
        var folder = s.ModelsDir;
        try { AfterRunStart(s, folder, (await s.StartServerAsync(request!)).Reason); }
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
        var folder = s.ModelsDir;
        try { AfterRunStart(s, folder, (await s.OpenChatAsync(request!)).Reason); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: chat"); }
    }

    private void StopChatButton_Click(object sender, RoutedEventArgs e) => Live?.StopChat();

    private void ModelsDirBox_LostFocus(object sender, RoutedEventArgs e) => UseModelsDir();

    private void UseModelsDir()
    {
        if (Live is not { } s) return;
        var before = s.ModelsDir;
        s.ModelsDir = ModelsDirBox.Text;
        if (s.ModelsDir == before) return;
        if (ModelNow().From == ModelNameFrom.Folder && !ModelInUse(s)) SetModel(_model with { Text = "" }); // a file of the other folder
        _ = LoadModelFilesAsync(s, fill: true);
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
                UseModelsDir();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "GetModels: choose folder"); }
    }
}
