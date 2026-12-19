using System.Runtime.InteropServices;
using LlmFitWindows.App.Controls;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace LlmFitWindows.App.Pages;

/// <summary>Model detail page backed by <c>llmfit info &lt;model&gt; --json --no-dashboard</c>.</summary>
public sealed partial class ModelDetailPage : AppPageBase
{
    private CancellationTokenSource? _loadCts;
    private int _loadGen;
    private ModelDetailViewState? _state;
    private bool _loaded;
    private int _metricsCols = -1;
    private int _twoColMode = -1;
    private bool _narrowHeader;

    public ModelDetailPage()
    {
        InitializeComponent();
        PageColumn.SizeChanged += (_, e) => Relayout(e.NewSize.Width);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_loaded) _ = StartLoadAsync();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        InstalledRevision.Changed -= OnDownloadDone;
        if (!IsToolRun) InstalledRevision.Changed += OnDownloadDone;
        if (!IsToolRun) BackButton.Focus(FocusState.Programmatic); // the row that opened the page is gone
        _ = StartLoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        InstalledRevision.Changed -= OnDownloadDone;
        CancelInFlight();
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        switch (shortcut)
        {
            case AppShortcut.Refresh:
                if (IsToolRun) return false;
                _ = StartLoadAsync();
                return true;
            case AppShortcut.Cancel:
                // Esc stops a load in progress and leaves a visible Cancelled state: never a spinner with no way out.
                if (_state?.Kind != ModelDetailStateKind.Loading) return false;
                CancelInFlight();
                ApplyState(new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.Cancelled,
                    RequestedModel = _state.RequestedModel,
                    ErrorTitle = "Cancelled",
                    ErrorBody = "Stopped before llmfit finished loading this model.",
                });
                IsReady = true;
                return true;
            default:
                return false;
        }
    }

    private void CancelInFlight()
    {
        _loadGen++;
        try { _loadCts?.Cancel(); } catch (ObjectDisposedException) { }
        _loadCts?.Dispose();
        _loadCts = null;
    }

    private async Task StartLoadAsync()
    {
        CancelInFlight();
        CopyStatusText.Visibility = Visibility.Collapsed;
        CopyStatusText.Text = "";

        if (IsToolRun)
        {
            var toolState = ModelDetailViewStateBuilder.FromStateData(Route?.Parameter, StateData);
            ApplyState(toolState);
            IsReady = true;
            return;
        }

        var modelName = Route?.Parameter;
        if (string.IsNullOrWhiteSpace(modelName))
        {
            ApplyState(ModelDetailViewStateBuilder.NoModelSelected());
            IsReady = true;
            return;
        }

        ApplyState(ModelDetailViewStateBuilder.Loading(modelName));
        var gen = ++_loadGen;
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var client = EngineHost.Shared.Client;

        try
        {
            var loaded = await ModelDetailLoader.LoadAsync(
                client, modelName, ct: cts.Token);
            if (!_loaded || gen != _loadGen || cts.IsCancellationRequested) return;
            if (loaded.Model is { } m) loaded = loaded with { Model = m with { Installed = ModelsPage.IsInstalled(m.Name) ?? (m.Installed == true ? true : null) } };
            ApplyState(loaded);
            if (loaded.Model is { Installed: null, Provider: not LlmNumber.Missing } model)
            {
                IsReady = true;
                await AskInstalledAsync(model, gen, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_loaded || gen != _loadGen) return;
            ApplyState(new ModelDetailViewState
            {
                Kind = ModelDetailStateKind.Cancelled,
                RequestedModel = modelName,
                ErrorTitle = "Cancelled",
                ErrorBody = "Stopped before llmfit finished loading this model.",
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never leave the page on Loading: show the error state, with the details in the log only.
            Program.Log.LogError(ex, "Model detail: the call failed unexpectedly.");
            if (!_loaded || gen != _loadGen) return;
            ApplyState(ModelDetailViewStateBuilder.Unexpected(modelName));
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) _loadCts = null;
            if (_loaded && gen == _loadGen) IsReady = true;
        }
    }

    private void OnDownloadDone() => DispatcherQueue.TryEnqueue(AskAgainAfterDownload);

    /// <summary>A download finished while this page is open: it may be this model. A page that is still loading asks by itself
    /// when it is there.</summary>
    private async void AskAgainAfterDownload()
    {
        if (!_loaded || _state is not { HasModel: true, Model: { Installed: not true, Provider: not LlmNumber.Missing } model }) return;
        CancelInFlight(); // a question from before this download
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        await AskInstalledAsync(model, _loadGen, cts.Token);
        if (ReferenceEquals(_loadCts, cts)) _loadCts = null;
    }

    /// <summary>After a download the mark from the last table is no answer: the page is there already, and the mark follows
    /// when llmfit has looked. Without a download this asks nothing.</summary>
    private async Task AskInstalledAsync(ModelDetailData model, int gen, CancellationToken ct)
    {
        try
        {
            var installed = await ModelsPage.AskInstalledAsync(model.Name, model.Provider, ct);
            if (installed is null || installed == model.Installed || !_loaded || gen != _loadGen || _state is not { HasModel: true }) return;
            var told = model with { Installed = installed };
            _state = _state with { Model = told };
            BuildBadges(told);
            BuildSpecsAndSources(told);
            _twoColMode = -1;
            Relayout(PageColumn.ActualWidth);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The page stays as it is, with "-" for Installed.
            Program.Log.LogError(ex, "Model detail: could not ask whether the model is installed.");
        }
    }

    // ---- Actions ----

    private void BackButton_Click(object sender, RoutedEventArgs e) =>
        App.MainWindow?.BackTo(AppPage.Models);

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _ = StartLoadAsync();
    }

    private void CopyIdButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state?.Model is not { } model) return;
        CopyToClipboard(model.Name, $"Copied '{model.Name}' to clipboard");
    }

    private void PlanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state?.Model is not { } model) return;
        // The route registry builds "plan:<model>"; Routes.TryParse splits at the first ':' only, so a model name
        // with ':' or '/' survives. See ModelDetailRoutes for the tested text.
        if (App.MainWindow is { } win && !win.Navigate(ModelDetailRoutes.Plan(model.Name)))
        {
            win.Navigate(AppPage.Plan, model.Name);
        }
    }

    private void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state?.Model is not { CanDownload: true } model) return;
        ModelDetailHandoff.Set(new ModelHandoffRequest(
            model.Name,
            ModelHandoffAction.Download,
            model.PreferredDownloadRepo,
            model.PreferredDownloadQuant));
        NavigateToGetModels(model.Name);
    }

    private void RunButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state?.Model is not { CanRun: true } model) return;
        ModelDetailHandoff.Set(new ModelHandoffRequest(
            model.Name,
            ModelHandoffAction.Run,
            model.PreferredDownloadRepo,
            model.PreferredDownloadQuant));
        NavigateToGetModels(model.Name);
    }

    private void FindGgufButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun || _state?.Model is not { NoGgufNote: not null } model) return;
        ModelDetailHandoff.Set(new ModelHandoffRequest(model.Name, ModelHandoffAction.FindGguf));
        App.MainWindow?.Navigate(AppPage.GetModels); // without the model: its name must not land in the other boxes
    }

    private static void NavigateToGetModels(string modelName)
    {
        if (App.MainWindow is not { } win) return;
        if (!win.Navigate(AppPage.GetModels, modelName))
        {
            win.Navigate(AppPage.GetModels);
        }
    }

    private void ErrorView_ActionClicked(object? sender, EventArgs e)
    {
        if (_state is null) return;
        if (_state.Kind is ModelDetailStateKind.NoModelSelected or ModelDetailStateKind.NotFound or ModelDetailStateKind.Ambiguous)
        {
            App.MainWindow?.BackTo(AppPage.Models);
            return;
        }
        if (!IsToolRun) _ = StartLoadAsync();
    }

    private void CopyToClipboard(string text, string confirmation)
    {
        try
        {
            var pkg = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            pkg.SetText(text);
            Clipboard.SetContent(pkg);
            Clipboard.Flush();
            CopyStatusText.Text = confirmation;
            CopyStatusText.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException)
        {
            CopyStatusText.Text = "Could not copy to clipboard.";
            CopyStatusText.Visibility = Visibility.Visible;
        }
    }

    // ---- Rendering ----

    private void ApplyState(ModelDetailViewState state)
    {
        _state = state;
        RefreshButton.IsEnabled = !IsToolRun && state.Kind != ModelDetailStateKind.Loading;

        LoadingView.Visibility = Visibility.Collapsed;
        ErrorView.Visibility = Visibility.Collapsed;
        ErrorDetailBox.Visibility = Visibility.Collapsed;
        LayoutRefusalBar.IsOpen = false;
        LayoutRefusalBar.Visibility = Visibility.Collapsed;
        DetailBody.Visibility = Visibility.Collapsed;
        SubtitleText.Visibility = Visibility.Collapsed;
        BadgesPanel.Visibility = Visibility.Collapsed;
        ActionsPanel.Visibility = Visibility.Collapsed;
        FindGgufPanel.Visibility = Visibility.Collapsed;
        ScoreCard.Visibility = Visibility.Collapsed;
        BadgesPanel.Children.Clear();

        if (state.Kind == ModelDetailStateKind.Loading)
        {
            PageTitle.Text = string.IsNullOrWhiteSpace(state.RequestedModel) ? "Model" : state.RequestedModel;
            LoadingView.Visibility = Visibility.Visible;
            return;
        }

        if (!state.HasModel || state.Model is null)
        {
            PageTitle.Text = string.IsNullOrWhiteSpace(state.RequestedModel) ? "Model" : state.RequestedModel;
            ErrorView.Glyph = state.Kind switch
            {
                ModelDetailStateKind.EngineMissing => "\uE7BA",
                ModelDetailStateKind.EngineCrashed or ModelDetailStateKind.BadOutput => "\uEA39",
                ModelDetailStateKind.NotFound or ModelDetailStateKind.Ambiguous => "\uE721",
                _ => "\uE946",
            };
            ErrorView.Title = state.ErrorTitle;
            ErrorView.Body = state.ErrorBody;
            var goBack = state.Kind is ModelDetailStateKind.NoModelSelected
                or ModelDetailStateKind.NotFound
                or ModelDetailStateKind.Ambiguous;
            ErrorView.ActionText = goBack ? "Back to Models" : "Try again";
            ErrorView.ActionAutomationId = goBack ? "ModelDetail_BackToModels" : "ModelDetail_Retry";
            ErrorView.Visibility = Visibility.Visible;

            if (!string.IsNullOrWhiteSpace(state.ErrorDetail))
            {
                ErrorDetailText.Text = state.ErrorDetail;
                ErrorDetailBox.Visibility = Visibility.Visible;
            }
            return;
        }

        var m = state.Model;
        PageTitle.Text = m.Name;

        // Subtitle: provider, parameter count, category, use case
        var subParts = new List<string>();
        if (m.Provider != LlmNumber.Missing) subParts.Add(m.Provider);
        if (m.ParameterCount != LlmNumber.Missing) subParts.Add(m.ParameterCount);
        if (m.Category != LlmNumber.Missing) subParts.Add(m.Category);
        if (m.UseCase != LlmNumber.Missing) subParts.Add(m.UseCase);
        if (subParts.Count > 0)
        {
            SubtitleText.Text = string.Join("  |  ", subParts);
            SubtitleText.Visibility = Visibility.Visible;
        }

        BuildBadges(m);

        // Actions
        DownloadButton.Visibility = m.CanDownload ? Visibility.Visible : Visibility.Collapsed;
        RunButton.Visibility = m.CanRun ? Visibility.Visible : Visibility.Collapsed;
        ActionsPanel.Visibility = Visibility.Visible;
        NoGgufText.Text = m.NoGgufNote ?? "";
        FindGgufPanel.Visibility = m.NoGgufNote is null ? Visibility.Collapsed : Visibility.Visible;

        // Score card
        OverallScoreRun.Text = m.ScoreText;
        ScoreConfidenceText.Text = m.EstimateConfidenceLabel;
        ScoreCard.Visibility = Visibility.Visible;

        // Layout refusal banner
        if (m.LayoutRefusal is { } refusal)
        {
            LayoutRefusalBar.Title = "Layout refused";
            LayoutRefusalBar.Message = refusal.Message;
            LayoutRefusalBar.IsOpen = true;
            LayoutRefusalBar.Visibility = Visibility.Visible;
        }

        BuildMetrics(m);
        BuildAnalysis(m);
        BuildMoe(m);
        BuildSpecsAndSources(m);
        BuildNotes(m);

        if (!string.IsNullOrWhiteSpace(state.SystemSummary))
        {
            SystemFooterText.Text = "Scored for: " + state.SystemSummary;
            SystemFooterText.Visibility = Visibility.Visible;
        }
        else
        {
            SystemFooterText.Visibility = Visibility.Collapsed;
        }

        DetailBody.Visibility = Visibility.Visible;
        _metricsCols = -1;
        _twoColMode = -1;
        Relayout(PageColumn.ActualWidth);
    }

    private void BuildBadges(ModelDetailData m)
    {
        // Fit pill + run mode + runtime + capabilities/status badges
        BadgesPanel.Children.Clear();
        BadgesPanel.Children.Add(BuildFitPill(m.FitLevel, m.FitLabel));
        BadgesPanel.Children.Add(new LabelChip { Text = $"Run mode: {m.RunModeLabel}" });
        BadgesPanel.Children.Add(new LabelChip { Text = $"Runtime: {m.RuntimeLabel}" });
        if (m.Installed == true) BadgesPanel.Children.Add(new LabelChip { Text = "Installed" });
        if (m.IsMoe) BadgesPanel.Children.Add(new LabelChip { Text = "MoE" });
        foreach (var cap in m.Capabilities)
        {
            BadgesPanel.Children.Add(new LabelChip { Text = cap });
        }
        BadgesPanel.Visibility = Visibility.Visible;
    }

    private Border BuildFitPill(FitLevel? level, string label)
    {
        var (pillKey, textKey, iconKey, glyph) = level switch
        {
            FitLevel.Perfect => ("FitPillPerfect", "FitTextPerfect", "FitIconPerfect", "\uE73E"),
            FitLevel.Good => ("FitPillGood", "FitTextGood", "FitIconGood", "\uE73E"),
            FitLevel.Marginal => ("FitPillMarginal", "FitTextMarginal", "FitIconMarginal", "\uE7BA"),
            FitLevel.TooTight => ("FitPillTooTight", "FitTextTooTight", "FitIconTooTight", "\uEA39"),
            _ => ("FitPillNeutral", "FitTextNeutral", "FitIconNeutral", "\uE946"),
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 12,
            Style = (Style)Resources[iconKey],
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            Style = (Style)Resources[textKey],
            VerticalAlignment = VerticalAlignment.Center,
        });
        var pill = new Border
        {
            Style = (Style)Resources[pillKey],
            Child = row,
        };
        AutomationProperties.SetName(pill, "Fit level: " + label);
        AutomationProperties.SetAutomationId(pill, "ModelDetail_FitPill");
        return pill;
    }

    private void BuildMetrics(ModelDetailData m)
    {
        MetricsGrid.Children.Clear();

        // 1. Memory card with utilization bar
        var memStack = new StackPanel { Spacing = 8 };
        memStack.Children.Add(Caption("Memory"));
        memStack.Children.Add(ValueLine(
            m.MemoryRequiredGbText,
            m.MemoryRequiredGbText == LlmNumber.Missing ? "" : " GB",
            m.MemoryAvailableGbText == LlmNumber.Missing ? "" : $"of {m.MemoryAvailableGbText} GB"));
        memStack.Children.Add(BuildMemoryBar(m.UtilizationPctValue, m.UtilizationPctText));
        var utilNote = m.UtilizationPctText == LlmNumber.Missing
            ? LlmNumber.Missing
            : $"{m.UtilizationPctText}% utilization";
        memStack.Children.Add(Caption(utilNote));
        var memCard = WrapCard(memStack, "ModelDetail_Tile_Memory");

        // 2. Estimated speed
        var speedStack = new StackPanel { Spacing = 6 };
        speedStack.Children.Add(Caption("Estimated speed"));
        var speedUnit = m.LayoutRefusal is null && m.EstimatedTpsText != LlmNumber.Missing ? " tok/s" : "";
        speedStack.Children.Add(ValueLine(m.EstimatedTpsText, speedUnit, ""));
        speedStack.Children.Add(Caption($"Confidence: {m.EstimateConfidenceLabel}"));
        if (m.MeasuredTps is { } meas)
        {
            speedStack.Children.Add(Caption(meas.TokSText == LlmNumber.Missing
                ? "Measured: -"
                : $"Measured: {meas.TokSText} tok/s ({meas.Source})"));
        }
        var speedCard = WrapCard(speedStack, "ModelDetail_Tile_Speed");

        // 3. Quantization & disk
        var quantStack = new StackPanel { Spacing = 6 };
        quantStack.Children.Add(Caption("Best quantization"));
        quantStack.Children.Add(ValueLine(m.BestQuantText, "", ""));
        quantStack.Children.Add(Caption($"Catalogue default: {m.QuantizationText}"));
        var diskLine = m.DiskSizeGbText == LlmNumber.Missing
            ? "Disk (est.): -"
            : $"Disk (est.): {m.DiskSizeGbText} GB";
        quantStack.Children.Add(Caption(diskLine));
        var quantCard = WrapCard(quantStack, "ModelDetail_Tile_Quant");

        // 4. Context
        var ctxStack = new StackPanel { Spacing = 6 };
        ctxStack.Children.Add(Caption("Effective context"));
        var ctxUnit = m.EffectiveContextLengthText == LlmNumber.Missing ? "" : " tokens";
        ctxStack.Children.Add(ValueLine(m.EffectiveContextLengthText, ctxUnit, ""));
        ctxStack.Children.Add(Caption($"Usable: {WithUnit(m.UsableContextText, " tokens")}"));
        ctxStack.Children.Add(Caption($"Model max: {WithUnit(m.ContextLengthText, " tokens")}"));
        var ctxCard = WrapCard(ctxStack, "ModelDetail_Tile_Context");

        MetricsGrid.Children.Add(memCard);
        MetricsGrid.Children.Add(speedCard);
        MetricsGrid.Children.Add(quantCard);
        MetricsGrid.Children.Add(ctxCard);
    }

    private UIElement BuildMemoryBar(double? pct, string pctText)
    {
        var bar = new Grid { Height = 8 };
        var track = new Border { Style = (Style)Resources["MemoryTrackStyle"] };
        bar.Children.Add(track);

        if (pct is double p && p > 0)
        {
            var clamped = Math.Clamp(p / 100.0, 0.0, 1.0);
            var fillGrid = new Grid();
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(clamped, GridUnitType.Star) });
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1.0 - clamped), GridUnitType.Star) });
            var fill = new Border
            {
                Style = (Style)Resources[p > 100.0 ? "MemoryOverFillStyle" : "MemoryFillStyle"],
            };
            Grid.SetColumn(fill, 0);
            fillGrid.Children.Add(fill);
            bar.Children.Add(fillGrid);
        }

        AutomationProperties.SetName(bar, pctText == LlmNumber.Missing ? "Memory utilization unknown" : $"Memory utilization {pctText} percent");
        return bar;
    }

    private void BuildAnalysis(ModelDetailData m)
    {
        AnalysisGrid.Children.Clear();

        // Left: Score breakdown (4 BarMeters plotting llmfit's 0-100 component scores)
        var scorePanel = new StackPanel { Spacing = 12 };
        scorePanel.Children.Add(SectionHeading("Score breakdown"));
        scorePanel.Children.Add(ScoreMeter("Quality", m.QualityScoreText, m.QualityScoreValue));
        scorePanel.Children.Add(ScoreMeter("Speed", m.SpeedScoreText, m.SpeedScoreValue));
        scorePanel.Children.Add(ScoreMeter("Fit", m.FitScoreText, m.FitScoreValue));
        scorePanel.Children.Add(ScoreMeter("Context", m.ContextScoreText, m.ContextScoreValue));
        var scoreCard = WrapCard(scorePanel, "ModelDetail_ScoreBreakdown");

        // Right: Estimate basis, prefill/TTFT, measured benchmark, verify command
        var basisPanel = new StackPanel { Spacing = 10 };
        basisPanel.Children.Add(SectionHeading("Estimate basis"));
        var kv = BuildKvGrid(
        [
            ("Confidence", m.EstimateConfidenceLabel),
            ("Method", m.EstimateBasis.MethodDescription),
            ("GPU bandwidth", WithUnit(m.EstimateBasis.GpuBandwidthGbpsText, " GB/s")),
            ("DDR bandwidth", WithUnit(m.EstimateBasis.DdrBandwidthGbpsText, " GB/s")),
            ("Efficiency", m.EstimateBasis.EfficiencyText),
            ("Assumed context", WithUnit(m.EstimateBasis.AssumedContextText, " tokens")),
            ("Local calibration", m.EstimateBasis.LocalCalibrationText),
            ("Prefill (est.)", WithUnit(m.PrefillTpsText, " tok/s")),
            ("TTFT (est.)", WithUnit(m.TtftMsText, " ms")),
        ]);
        basisPanel.Children.Add(kv);

        if (m.MeasuredTps is { } meas)
        {
            var measRows = new List<(string, string)>
            {
                ("Measured speed", WithUnit(meas.TokSText, " tok/s")),
                ("Samples", meas.SampleCountText),
                ("Hardware", meas.HardwareLabel),
                ("Source", meas.Source),
            };
            if (meas.MatchGrade is not null) measRows.Add(("PCIe match", meas.MatchGrade));
            basisPanel.Children.Add(SubHeading("Stored benchmark"));
            basisPanel.Children.Add(BuildKvGrid(measRows));
        }

        if (m.VerifyCommand is { } verifyCmd)
        {
            basisPanel.Children.Add(SubHeading("Verify on this PC"));
            var cmdGrid = new Grid { ColumnSpacing = 8 };
            cmdGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cmdGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var codeBox = new Border
            {
                Style = (Style)Resources["CodeBoxStyle"],
                Child = new TextBlock
                {
                    Text = verifyCmd,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                },
            };
            Grid.SetColumn(codeBox, 0);
            var copyCmdBtn = new Button
            {
                Content = "Copy",
                VerticalAlignment = VerticalAlignment.Top,
            };
            AutomationProperties.SetAutomationId(copyCmdBtn, "ModelDetail_CopyVerifyCommand");
            AutomationProperties.SetName(copyCmdBtn, "Copy verify command");
            copyCmdBtn.Click += (_, _) => CopyToClipboard(verifyCmd, "Copied verify command to clipboard");
            Grid.SetColumn(copyCmdBtn, 1);
            cmdGrid.Children.Add(codeBox);
            cmdGrid.Children.Add(copyCmdBtn);
            basisPanel.Children.Add(cmdGrid);
            basisPanel.Children.Add(Caption("For a terminal with llama-bench from llama.cpp and a downloaded model file. In this app, use Benchmark with a running server."));
        }

        var basisCard = WrapCard(basisPanel, "ModelDetail_EstimateBasis");

        AnalysisGrid.Children.Add(scoreCard);
        AnalysisGrid.Children.Add(basisCard);
    }

    private void BuildMoe(ModelDetailData m)
    {
        MoeContent.Children.Clear();
        if (!m.IsMoe)
        {
            MoeCard.Visibility = Visibility.Collapsed;
            return;
        }
        MoeContent.Children.Add(SectionHeading("MoE architecture"));
        MoeContent.Children.Add(BuildKvGrid(m.MoeMemoryRows));

        if (m.MoeTextLines.Count > 0)
        {
            var lines = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var line in m.MoeTextLines)
            {
                lines.Children.Add(new TextBlock
                {
                    Text = line,
                    Style = AppStyle("AppBodySmallTextStyle"),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                });
            }
            AutomationProperties.SetAutomationId(lines, "ModelDetail_MoeText");
            MoeContent.Children.Add(lines);
        }

        MoeCard.Visibility = Visibility.Visible;
    }

    private void BuildSpecsAndSources(ModelDetailData m)
    {
        SpecsAndSourcesGrid.Children.Clear();

        var specsPanel = new StackPanel { Spacing = 10 };
        specsPanel.Children.Add(SectionHeading("Model details"));
        var specRows = new List<(string, string)>
        {
            ("Provider", m.Provider),
            // llmfit's detail prints only the display size, "Parameters: 7.6B" (display.rs display_model_detail).
            ("Parameters", m.ParameterCount),
            ("Format", m.Format),
            ("Quantization", m.QuantizationText),
            ("Best quant", m.BestQuantText),
            ("Context length", WithUnit(m.ContextLengthText, " tokens")),
            ("Usable context", WithUnit(m.UsableContextText, " tokens")),
            ("Effective context", WithUnit(m.EffectiveContextLengthText, " tokens")),
            ("Category", m.Category),
            ("Use case", m.UseCase),
            ("Capabilities", m.CapabilitiesText),
            ("Licence", m.License),
            ("Released", m.ReleaseDate),
            ("Runnable", m.RunnableText),
            ("Installed", m.InstalledText),
            ("Ollama name", m.OllamaName),
            ("Tensor parallel sizes", m.SupportsTpText),
        };
        if (m.TpSizeText != LlmNumber.Missing) specRows.Add(("TP size", m.TpSizeText));
        if (m.PpSizeText != LlmNumber.Missing) specRows.Add(("PP size", m.PpSizeText));
        specsPanel.Children.Add(BuildKvGrid(specRows));
        var specsCard = WrapCard(specsPanel, "ModelDetail_Specs");

        var sourcesPanel = new StackPanel { Spacing = 10 };
        sourcesPanel.Children.Add(SectionHeading("Providers and GGUF sources"));
        if (m.GgufSources.Count == 0 && m.OllamaName == LlmNumber.Missing)
        {
            sourcesPanel.Children.Add(SecondaryText("No GGUF download repositories or Ollama tag reported by llmfit for this model."));
        }
        else
        {
            if (m.OllamaName != LlmNumber.Missing)
            {
                sourcesPanel.Children.Add(BuildKvGrid([("Ollama tag", m.OllamaName)]));
            }
            foreach (var src in m.GgufSources)
            {
                var item = new StackPanel { Spacing = 4 };
                var head = new TextBlock
                {
                    Text = $"{src.Provider}: {src.Repo}",
                    Style = AppStyle("AppBodySmallTextStyle"),
                    FontWeight = FontWeights.SemiBold,
                    IsTextSelectionEnabled = true,
                };
                item.Children.Add(head);
                if (!IsToolRun && Uri.TryCreate(src.Url, UriKind.Absolute, out var uri))
                {
                    var link = new HyperlinkButton
                    {
                        NavigateUri = uri,
                        Padding = new Thickness(0),
                        Content = new TextBlock
                        {
                            Text = src.Url,
                            Style = AppStyle("AppCaptionTextStyle"),
                            TextWrapping = TextWrapping.Wrap,
                        },
                    };
                    AutomationProperties.SetName(link, $"Open {src.Repo} on Hugging Face");
                    item.Children.Add(link);
                }
                else
                {
                    item.Children.Add(Caption(src.Url));
                }
                if (src.DownloadCommand is { } tip)
                {
                    item.Children.Add(new Border
                    {
                        Style = (Style)Resources["CodeBoxStyle"],
                        Child = new TextBlock
                        {
                            Text = tip,
                            FontFamily = new FontFamily("Consolas"),
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                        },
                    });
                }
                sourcesPanel.Children.Add(item);
            }
            if (m.GgufSources.Any(src => src.DownloadCommand is not null))
                sourcesPanel.Children.Add(Caption("For a terminal where llmfit is installed on its own. In this app, use Get models."));
        }
        var sourcesCard = WrapCard(sourcesPanel, "ModelDetail_Sources");

        SpecsAndSourcesGrid.Children.Add(specsCard);
        SpecsAndSourcesGrid.Children.Add(sourcesCard);
    }

    private void BuildNotes(ModelDetailData m)
    {
        NotesContent.Children.Clear();
        if (m.Notes.Count == 0)
        {
            NotesCard.Visibility = Visibility.Collapsed;
            return;
        }
        NotesContent.Children.Add(SectionHeading("Notes"));
        foreach (var note in m.Notes)
        {
            NotesContent.Children.Add(new TextBlock
            {
                Text = "- " + note,
                Style = AppStyle("AppBodySmallTextStyle"),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
        }
        NotesCard.Visibility = Visibility.Visible;
    }

    // ---- Responsive layout ----

    private void Relayout(double width)
    {
        if (width <= 0 || double.IsNaN(width)) return;

        // Header score card: right column when wide, row 1 when narrow
        var narrowHeader = width < 640;
        if (narrowHeader != _narrowHeader)
        {
            _narrowHeader = narrowHeader;
            if (narrowHeader)
            {
                ScoreColumn.Width = new GridLength(0);
                Grid.SetColumn(ScoreCard, 0);
                Grid.SetRow(ScoreCard, 1);
                ScoreCard.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                ScoreColumn.Width = GridLength.Auto;
                Grid.SetColumn(ScoreCard, 1);
                Grid.SetRow(ScoreCard, 0);
                ScoreCard.HorizontalAlignment = HorizontalAlignment.Right;
            }
        }

        // Metrics grid: 4 cols >= 900, 2 cols >= 540, 1 col < 540
        var mCols = width >= 900 ? 4 : width >= 540 ? 2 : 1;
        if (mCols != _metricsCols && MetricsGrid.Children.Count > 0)
        {
            _metricsCols = mCols;
            ArrangeUniformGrid(MetricsGrid, mCols);
        }

        // Two-column grids (Analysis, Specs+Sources): 2 cols >= 820, else 1 col
        var twoCols = width >= 820 ? 2 : 1;
        if (twoCols != _twoColMode)
        {
            _twoColMode = twoCols;
            ArrangeUniformGrid(AnalysisGrid, twoCols);
            ArrangeUniformGrid(SpecsAndSourcesGrid, twoCols);
        }
    }

    private static void ArrangeUniformGrid(Grid grid, int columns)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (var c = 0; c < columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        var rows = (int)Math.Ceiling(grid.Children.Count / (double)columns);
        for (var r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (var i = 0; i < grid.Children.Count; i++)
        {
            if (grid.Children[i] is FrameworkElement fe)
            {
                Grid.SetRow(fe, i / columns);
                Grid.SetColumn(fe, i % columns);
            }
        }
    }

    // ---- Small UI builders ----

    private static BarMeter ScoreMeter(string label, string valueText, double? value) => new()
    {
        Label = label,
        Value = value ?? 0,
        Maximum = 100,
        ValueText = valueText == LlmNumber.Missing ? LlmNumber.Missing : $"{valueText} / 100",
    };

    private static Grid BuildKvGrid(IReadOnlyList<(string Label, string Value)> rows)
    {
        var g = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(152) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < rows.Count; i++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock
            {
                Text = rows[i].Label,
                Style = AppStyle("AppBodySmallSecondaryTextStyle"),
                TextWrapping = TextWrapping.Wrap,
            };
            var val = new TextBlock
            {
                Text = rows[i].Value,
                Style = AppStyle("AppBodySmallTextStyle"),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            };
            Grid.SetRow(lbl, i);
            Grid.SetColumn(lbl, 0);
            Grid.SetRow(val, i);
            Grid.SetColumn(val, 1);
            g.Children.Add(lbl);
            g.Children.Add(val);
        }
        return g;
    }

    private static Border WrapCard(UIElement child, string automationId)
    {
        var border = new Border { Style = AppStyle("CardBorderStyle"), Child = child };
        AutomationProperties.SetAutomationId(border, automationId);
        return border;
    }

    private static TextBlock SectionHeading(string text)
    {
        var tb = new TextBlock { Text = text, Style = AppStyle("AppSubtitleTextStyle") };
        AutomationProperties.SetHeadingLevel(tb, AutomationHeadingLevel.Level2);
        return tb;
    }

    private static TextBlock SubHeading(string text) => new()
    {
        Text = text,
        Style = AppStyle("AppSectionLabelTextStyle"),
        Margin = new Thickness(0, 6, 0, 0),
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        Style = AppStyle("AppCaptionTextStyle"),
        TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock SecondaryText(string text) => new()
    {
        Text = text,
        Style = AppStyle("AppBodySmallSecondaryTextStyle"),
        TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock ValueLine(string primary, string unit, string secondary)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap };
        tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = primary,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
        });
        if (!string.IsNullOrEmpty(unit))
        {
            tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = unit,
                FontSize = 14,
            });
        }
        if (!string.IsNullOrEmpty(secondary))
        {
            tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = " " + secondary,
                FontSize = 13,
            });
        }
        return tb;
    }

    private static string WithUnit(string text, string unit) =>
        text == LlmNumber.Missing ? LlmNumber.Missing : text + unit;

    private static Style AppStyle(string key) => (Style)Application.Current.Resources[key];
}
