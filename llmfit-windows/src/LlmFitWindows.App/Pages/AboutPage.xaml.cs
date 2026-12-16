using System.Reflection;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.About;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// About page: app version, engine version and release details (from <c>engine\engine.json</c> and <c>llmfit --version</c>),
/// llmfit's MIT licence, author credit with repository link, third-party notices and the unofficial-project notice.
/// </summary>
public sealed partial class AboutPage : AppPageBase
{
    private CancellationTokenSource? _loadCts;
    private AboutViewState _state;
    private bool _loaded;

    public AboutPage()
    {
        InitializeComponent();
        _state = AboutViewStateBuilder.Loading(ReadAppVersion());
        AutomationProperties.SetName(Logo, $"{ProductInfo.ProductName} logo");
        foreach (var line in ProductInfo.CreditLines)
            CreditsPanel.Children.Add(new TextBlock { Text = line, Style = (Style)Application.Current.Resources["AppBodySmallSecondaryTextStyle"], IsTextSelectionEnabled = true });
        WebsiteLinkText.Text = ShortAddress(ProductInfo.WebsiteUrl);
        AutomationProperties.SetName(WebsiteLink, $"Open this app's website, {WebsiteLinkText.Text}, in your browser");
        SourceLinkText.Text = ShortAddress(ProductInfo.SourceUrl);
        AutomationProperties.SetName(SourceLink, $"Open this app's source code, {SourceLinkText.Text}, in your browser");
        SupportLinkText.Text = ProductInfo.SupportEmail;
        AutomationProperties.SetName(SupportLink, $"Write an email to {ProductInfo.SupportEmail}");
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += (_, _) => ShowLogo();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        ShowLogo();
        _ = LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        CancelLoad();
    }

    public override bool HandleShortcut(AppShortcut shortcut)
    {
        if (shortcut == AppShortcut.Refresh && !IsToolRun)
        {
            _ = LoadAsync();
            return true;
        }
        return false;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _ = LoadAsync();
    }

    private void RepoLinkButton_Click(object sender, RoutedEventArgs e) => _ = OpenAsync(_state.RepoUrl);

    private void WebsiteLink_Click(Hyperlink sender, HyperlinkClickEventArgs args) => _ = OpenAsync(ProductInfo.WebsiteUrl);

    private void SourceLink_Click(Hyperlink sender, HyperlinkClickEventArgs args) => _ = OpenAsync(ProductInfo.SourceUrl);

    /// <summary>Opens a web page in the user's browser. Never in a tool run.</summary>
    private async Task OpenAsync(string url)
    {
        if (IsToolRun) return;
        try
        {
            await Launcher.LaunchUriAsync(new Uri(url, UriKind.Absolute));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Could not open the link {Url}.", url);
        }
    }

    private static string ShortAddress(string url) => url["https://".Length..];

    private async void SupportLink_Click(Hyperlink sender, HyperlinkClickEventArgs args)
    {
        if (IsToolRun) return;
        var opened = false;
        try
        {
            opened = await Launcher.LaunchUriAsync(new Uri("mailto:" + ProductInfo.SupportEmail));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Could not open a mail program.");
        }
        if (!_loaded) return; // the page or the window was closed while Windows asked for a mail program
        SupportStatusText.Text = opened ? "" : "No mail program opened. Select the address above and copy it.";
        SupportStatusText.Visibility = opened ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CancelLoad()
    {
        if (_loadCts is null) return;
        try { _loadCts.Cancel(); } catch (ObjectDisposedException) { }
        _loadCts.Dispose();
        _loadCts = null;
    }

    private async Task LoadAsync()
    {
        CancelLoad();
        var appVersion = ReadAppVersion();

        if (IsToolRun)
        {
            ApplyState(AboutViewStateBuilder.FromStateData(StateData, appVersion));
            IsReady = true;
            return;
        }

        ApplyState(AboutViewStateBuilder.Loading(appVersion));
        var cts = new CancellationTokenSource();
        _loadCts = cts;

        try
        {
            var next = await AboutLoader.LoadAsync(appVersion, host: EngineHost.Shared, ct: cts.Token);
            if (!_loaded || cts.IsCancellationRequested) return;
            ApplyState(next);
            IsReady = true;
        }
        catch (OperationCanceledException)
        {
            // Replaced by another refresh or unloaded.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorReporter.Report(ex, "About: load");
            if (_loaded)
            {
                ApplyState(AboutViewStateBuilder.LoadFailed(appVersion, $"Could not load About details ({ex.Message})."));
            }
            IsReady = true;
        }
    }

    private void ApplyState(AboutViewState state)
    {
        _state = state;
        RefreshButton.IsEnabled = !IsToolRun && !state.IsLoading;

        ProductVersionText.Text = $"{state.ProductName}, version {state.AppVersion}";
        UnofficialNoticeText.Text = state.UnofficialNotice;
        AuthorCreditText.Text = state.AuthorCredit;
        RepoLinkButton.Content = state.RepoUrl;
        AutomationProperties.SetName(RepoLinkButton, $"{state.AuthorCredit} ({state.RepoUrl})");
        ToolTipService.SetToolTip(RepoLinkButton, $"Open {state.RepoUrl} in your browser");

        if (state.IsLoading)
        {
            LoadingView.Visibility = Visibility.Visible;
            DetailsCard.Visibility = Visibility.Collapsed;
            return;
        }

        LoadingView.Visibility = Visibility.Collapsed;
        DetailsCard.Visibility = Visibility.Visible;

        // Engine version, and the release details behind a closed panel
        EngineVersionText.Text = state.Engine.VersionSummary;
        EngineVersionText.Visibility = state.Engine.VersionsDisagree ? Visibility.Collapsed : Visibility.Visible;
        EngineDetailsText.Text = state.Engine.Details ?? "";
        EngineDetailsPanel.Visibility = state.Engine.Details is null ? Visibility.Collapsed : Visibility.Visible;

        if (state.Engine.VersionsDisagree)
        {
            ShowEngineBanner(
                isError: false,
                glyph: "\uE7BA",
                title: "Engine versions disagree",
                message: state.Engine.VersionSummary);
        }
        else if (state.Engine.ProbeState != EngineState.Ready)
        {
            var isError = state.Engine.ProbeState != EngineState.Missing;
            ShowEngineBanner(
                isError: isError,
                glyph: isError ? "\uEA39" : "\uE7BA",
                title: state.Engine.ProbeState switch
                {
                    EngineState.Missing => "Engine not found",
                    EngineState.TooOld => "Engine version is too old",
                    _ => "Engine check failed",
                },
                message: state.Engine.ProbeMessage ?? "The llmfit engine could not be checked.");
        }
        else
        {
            EngineStatusBanner.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrWhiteSpace(state.Engine.ManifestProblem))
        {
            ManifestProblemText.Text = state.Engine.ManifestProblem;
            ManifestProblemText.Visibility = Visibility.Visible;
        }
        else
        {
            ManifestProblemText.Visibility = Visibility.Collapsed;
        }

        DocumentList.Children.Clear();
        AddDocument(state.License);
        AddDocument(state.ThirdPartyNotices);
        foreach (var document in state.PackageDocuments) AddDocument(document);
    }

    private void AddDocument(AboutDocumentInfo document)
    {
        if (!document.IsAvailable)
        {
            DocumentList.Children.Add(DocumentStatus(document.MissingMessage ?? $"{document.Title} is unavailable."));
            return;
        }

        var expander = new Expander
        {
            Header = document.Title,
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        expander.Expanding += async (sender, _) =>
        {
            if (sender.Content is not null) return;
            sender.Content = DocumentStatus("Loading...");
            try
            {
                var opened = await AboutLoader.ReadDocumentAsync(document, _loadCts?.Token ?? default);
                sender.Content = opened.MissingMessage is { } message
                    ? DocumentStatus(message)
                    : new ScrollViewer
                    {
                        MaxHeight = 240,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = new TextBlock
                        {
                            Style = (Style)Resources["AboutDocumentTextStyle"],
                            Text = opened.Text,
                        },
                    };
            }
            catch (OperationCanceledException)
            {
                // Refresh or navigation replaces the expander.
            }
        };
        DocumentList.Children.Add(expander);
    }

    private TextBlock DocumentStatus(string text) => new()
    {
        Style = (Style)Resources["AboutDocumentStatusStyle"],
        Text = text,
    };

    private void ShowEngineBanner(bool isError, string glyph, string title, string message)
    {
        EngineStatusBanner.Style = (Style)Resources[isError ? "AboutErrorBannerStyle" : "AboutWarnBannerStyle"];
        EngineStatusIcon.Style = (Style)Resources[isError ? "AboutErrorIconStyle" : "AboutWarnIconStyle"];
        EngineStatusTitle.Style = (Style)Resources[isError ? "AboutErrorTitleStyle" : "AboutWarnTitleStyle"];
        EngineStatusIcon.Glyph = glyph;
        EngineStatusTitle.Text = title;
        EngineStatusMessage.Text = message;
        EngineStatusBanner.Visibility = Visibility.Visible;
    }

    private void ShowLogo()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Assets",
            ActualTheme == ElementTheme.Dark ? "logo-dark.png" : "logo-light.png");
        if (!File.Exists(file))
        {
            Logo.Visibility = Visibility.Collapsed;
            return;
        }
        Logo.Source = new BitmapImage(new Uri(file));
        Logo.Visibility = Visibility.Visible;
    }

    /// <summary>The app's version ("1.0.2"), also for the report on This PC.</summary>
    internal static string ReadAppVersion()
    {
        var asm = typeof(AboutPage).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
        return asm.GetName().Version?.ToString(3) ?? "1.0.2";
    }
}
