using LlmFitWindows.App.Themes;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace LlmFitWindows.App.Pages;

/// <summary>
/// Settings page: the app's light/dark/system theme plus only the llmfit options that exist in
/// <c>docs\feature-inventory.md</c> (<c>--llama-cpp-path</c> and llmfit's environment variables).
/// All settings are saved in <see cref="App.Settings"/> (<c>settings.json</c>) and flow automatically into
/// <see cref="LlmFitWindows.Core.Engine.EngineHost.Shared"/> for every llmfit call.
/// </summary>
public sealed partial class SettingsPage : AppPageBase
{
    private static readonly ThemeChoice[] ThemeOrder =
    [
        ThemeChoice.Light,
        ThemeChoice.Dark,
        ThemeChoice.System,
    ];

    private bool _filling;

    public SettingsPage()
    {
        InitializeComponent();
        PopulateHelpText();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void PopulateHelpText()
    {
        LlamaCppHelpText.Text = EngineOptionMetadata.LlamaCppPathHelp;
        LlamaServerHostHelpText.Text = EngineOptionMetadata.LlamaServerHostHelp;
        LlamaServerPortHelpText.Text = EngineOptionMetadata.LlamaServerPortHelp;
        CustomModelsHelpText.Text = EngineOptionMetadata.CustomModelsHelp;
        OllamaHostHelpText.Text = EngineOptionMetadata.OllamaHostHelp;
        LmStudioHostHelpText.Text = EngineOptionMetadata.LmStudioHostHelp;
        LmStudioApiKeyHelpText.Text = EngineOptionMetadata.LmStudioApiKeyHelp;
        DockerHostHelpText.Text = EngineOptionMetadata.DockerModelRunnerHostHelp;
        VllmHostHelpText.Text = EngineOptionMetadata.VllmHostHelp;
        VllmPortHelpText.Text = EngineOptionMetadata.VllmPortHelp;
        MlxLmHostHelpText.Text = EngineOptionMetadata.MlxLmHostHelp;
        RamaLamaHostHelpText.Text = EngineOptionMetadata.RamaLamaHostHelp;
        FerrumHostHelpText.Text = EngineOptionMetadata.FerrumHostHelp;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (IsToolRun)
            {
                ApplyViewState(SettingsViewStateBuilder.FromStateData(StateData));
                return;
            }

            App.Settings.Changed += OnAppSettingsChanged;
            RefreshFromStore();
        }
        finally
        {
            IsReady = true;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun)
        {
            App.Settings.Changed -= OnAppSettingsChanged;
        }
    }

    private void OnAppSettingsChanged(object? sender, AppSettings s) =>
        DispatcherQueue.TryEnqueue(() => RefreshFromStore());

    private void RefreshFromStore(IReadOnlyDictionary<string, string>? fieldErrors = null, string? notice = null)
    {
        var state = SettingsViewStateBuilder.FromStores(
            App.Data,
            App.Settings,
            EngineSettingsRuntime.ReadInheritedEnvironment(),
            fieldErrors,
            notice);
        ApplyViewState(state);
    }

    private void ApplyViewState(SettingsViewState state)
    {
        _filling = true;
        try
        {
            AppearanceChoice.SelectedIndex = Array.IndexOf(ThemeOrder, state.Theme);

            var o = state.Options;
            LlamaCppPathBox.Text = o.LlamaCppPath ?? "";
            LlamaServerHostBox.Text = o.LlamaServerHost ?? "";
            LlamaServerPortBox.Text = o.LlamaServerPort ?? "";
            CustomModelsPathBox.Text = o.CustomModelsPath ?? "";
            OllamaHostBox.Text = o.OllamaHost ?? "";
            LmStudioHostBox.Text = o.LmStudioHost ?? "";
            LmStudioApiKeyBox.Password = o.LmStudioApiKey ?? "";
            DockerHostBox.Text = o.DockerModelRunnerHost ?? "";
            VllmHostBox.Text = o.VllmHost ?? "";
            VllmPortBox.Text = o.VllmPort ?? "";
            MlxLmHostBox.Text = o.MlxLmHost ?? "";
            RamaLamaHostBox.Text = o.RamaLamaHost ?? "";
            FerrumHostBox.Text = o.FerrumHost ?? "";

            var inheritedLlama = state.InheritedFor(EngineOptionMetadata.EnvLlamaCppPath);
            if (string.IsNullOrWhiteSpace(o.LlamaCppPath) && !string.IsNullOrWhiteSpace(inheritedLlama))
            {
                LlamaCppInheritedText.Text = $"Inherited from LLAMA_CPP_PATH: {inheritedLlama}";
                LlamaCppInheritedText.Visibility = Visibility.Visible;
            }
            else
            {
                LlamaCppInheritedText.Visibility = Visibility.Collapsed;
            }

            SetFieldError(LlamaCppErrorText, state.ErrorFor(nameof(EngineOptions.LlamaCppPath)));
            SetFieldError(LlamaServerHostErrorText, state.ErrorFor(nameof(EngineOptions.LlamaServerHost)));
            SetFieldError(LlamaServerPortErrorText, state.ErrorFor(nameof(EngineOptions.LlamaServerPort)));
            SetFieldError(CustomModelsErrorText, state.ErrorFor(nameof(EngineOptions.CustomModelsPath)));
            SetFieldError(OllamaHostErrorText, state.ErrorFor(nameof(EngineOptions.OllamaHost)));
            SetFieldError(LmStudioHostErrorText, state.ErrorFor(nameof(EngineOptions.LmStudioHost)));
            SetFieldError(DockerHostErrorText, state.ErrorFor(nameof(EngineOptions.DockerModelRunnerHost)));
            SetFieldError(VllmHostErrorText, state.ErrorFor(nameof(EngineOptions.VllmHost)));
            SetFieldError(VllmPortErrorText, state.ErrorFor(nameof(EngineOptions.VllmPort)));
            SetFieldError(MlxLmHostErrorText, state.ErrorFor(nameof(EngineOptions.MlxLmHost)));
            SetFieldError(RamaLamaHostErrorText, state.ErrorFor(nameof(EngineOptions.RamaLamaHost)));
            SetFieldError(FerrumHostErrorText, state.ErrorFor(nameof(EngineOptions.FerrumHost)));

            SetBanner(NoticeBanner, NoticeBannerMessage, state.NoticeMessage);
            SetBanner(StorageFallbackBanner, StorageFallbackMessage, state.StorageFallbackNote);
            SetBanner(StorageProblemBanner, StorageProblemMessage, state.StorageProblem);

            StorageFooterText.Text = state.StorageKind == DataFolderKind.Portable
                ? $"Settings folder (portable): {state.StoragePath}"
                : $"Settings folder: {state.StoragePath}";
        }
        finally
        {
            _filling = false;
        }
    }

    // ---- Appearance ----

    private void AppearanceChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || IsToolRun || AppearanceChoice.SelectedIndex < 0) return;
        var choice = ThemeOrder[AppearanceChoice.SelectedIndex];
        Appearance.Set(choice);
        RefreshFromStore(notice: App.Settings.Problem is null ? "Theme updated." : null);
    }

    // ---- llama.cpp folder ----

    private async void BrowseLlamaCppButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitPicker(picker);
        try
        {
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;
            LlamaCppPathBox.Text = folder.Path;
            SaveLlamaCppFolder();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Folder picker failed for llama.cpp path.");
            SetFieldError(LlamaCppErrorText, "The folder picker could not open. Type the folder path instead.");
        }
    }

    private void SaveLlamaCppButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) SaveLlamaCppFolder();
    }

    private void ClearLlamaCppButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        LlamaCppPathBox.Text = "";
        SaveLlamaCppFolder();
    }

    private void SaveLlamaCppFolder()
    {
        var check = LlamaCppSetting.Validate(LlamaCppPathBox.Text);
        if (!check.IsValid)
        {
            SetFieldError(LlamaCppErrorText, check.Error);
            SetBanner(NoticeBanner, NoticeBannerMessage, null);
            return;
        }

        App.Settings.Update(s => s with { LlamaCppPath = check.NormalizedValue });
        var msg = check.NormalizedValue is null
            ? "Cleared llama.cpp folder. llmfit will use LLAMA_CPP_PATH or PATH."
            : "Saved llama.cpp folder. Applied to every llmfit call via --llama-cpp-path and LLAMA_CPP_PATH.";
        RefreshFromStore(notice: App.Settings.Problem is null ? msg : null);
    }

    // ---- llama-server host and port ----

    private void SaveLlamaServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        var host = SettingsValidator.ValidateEndpoint(LlamaServerHostBox.Text, EngineOptionMetadata.EnvLlamaServerHost, requireScheme: true);
        var port = SettingsValidator.ValidatePort(LlamaServerPortBox.Text, EngineOptionMetadata.EnvLlamaServerPort);

        if (!host.IsValid || !port.IsValid)
        {
            SetFieldError(LlamaServerHostErrorText, host.Error);
            SetFieldError(LlamaServerPortErrorText, port.Error);
            SetBanner(NoticeBanner, NoticeBannerMessage, null);
            return;
        }

        App.Settings.Update(s => s with
        {
            LlamaServerHost = host.NormalizedValue,
            LlamaServerPort = port.NormalizedValue,
        });
        RefreshFromStore(notice: App.Settings.Problem is null ? "Saved llama-server settings." : null);
    }

    private void ClearLlamaServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        App.Settings.Update(s => s with { LlamaServerHost = null, LlamaServerPort = null });
        RefreshFromStore(notice: App.Settings.Problem is null ? "Cleared llama-server overrides." : null);
    }

    // ---- Custom models file ----

    private async void BrowseCustomModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        InitPicker(picker);
        try
        {
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            CustomModelsPathBox.Text = file.Path;
            SaveCustomModelsFile();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "File picker failed for custom models path.");
            SetFieldError(CustomModelsErrorText, "The file picker could not open. Type the file path instead.");
        }
    }

    private void SaveCustomModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) SaveCustomModelsFile();
    }

    private void ClearCustomModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        CustomModelsPathBox.Text = "";
        SaveCustomModelsFile();
    }

    private void SaveCustomModelsFile()
    {
        var check = SettingsValidator.ValidateCustomModelsFile(CustomModelsPathBox.Text);
        if (!check.IsValid)
        {
            SetFieldError(CustomModelsErrorText, check.Error);
            SetBanner(NoticeBanner, NoticeBannerMessage, null);
            return;
        }

        App.Settings.Update(s => s with { CustomModelsPath = check.NormalizedValue });
        var msg = check.NormalizedValue is null
            ? "Cleared custom models file override."
            : "Saved custom models file (LLMFIT_CUSTOM_MODELS).";
        RefreshFromStore(notice: App.Settings.Problem is null ? msg : null);
    }

    // ---- Provider endpoints ----

    private void SaveProvidersButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        var ollama = SettingsValidator.ValidateEndpoint(OllamaHostBox.Text, EngineOptionMetadata.EnvOllamaHost, requireScheme: false);
        var lmHost = SettingsValidator.ValidateEndpoint(LmStudioHostBox.Text, EngineOptionMetadata.EnvLmStudioHost, requireScheme: false);
        var docker = SettingsValidator.ValidateEndpoint(DockerHostBox.Text, EngineOptionMetadata.EnvDockerModelRunnerHost, requireScheme: false);
        var vllmHost = SettingsValidator.ValidateEndpoint(VllmHostBox.Text, EngineOptionMetadata.EnvVllmHost, requireScheme: false);
        var vllmPort = SettingsValidator.ValidatePort(VllmPortBox.Text, EngineOptionMetadata.EnvVllmPort);
        var mlx = SettingsValidator.ValidateEndpoint(MlxLmHostBox.Text, EngineOptionMetadata.EnvMlxLmHost, requireScheme: true);
        var ramalama = SettingsValidator.ValidateEndpoint(RamaLamaHostBox.Text, EngineOptionMetadata.EnvRamaLamaHost, requireScheme: false);
        var ferrum = SettingsValidator.ValidateEndpoint(FerrumHostBox.Text, EngineOptionMetadata.EnvFerrumHost, requireScheme: true);

        SetFieldError(OllamaHostErrorText, ollama.Error);
        SetFieldError(LmStudioHostErrorText, lmHost.Error);
        SetFieldError(DockerHostErrorText, docker.Error);
        SetFieldError(VllmHostErrorText, vllmHost.Error);
        SetFieldError(VllmPortErrorText, vllmPort.Error);
        SetFieldError(MlxLmHostErrorText, mlx.Error);
        SetFieldError(RamaLamaHostErrorText, ramalama.Error);
        SetFieldError(FerrumHostErrorText, ferrum.Error);

        if (!ollama.IsValid || !lmHost.IsValid || !docker.IsValid || !vllmHost.IsValid
            || !vllmPort.IsValid || !mlx.IsValid || !ramalama.IsValid || !ferrum.IsValid)
        {
            SetBanner(NoticeBanner, NoticeBannerMessage, null);
            return;
        }

        var apiKey = string.IsNullOrWhiteSpace(LmStudioApiKeyBox.Password) ? null : LmStudioApiKeyBox.Password.Trim();
        App.Settings.Update(s => s with
        {
            OllamaHost = ollama.NormalizedValue,
            LmStudioHost = lmHost.NormalizedValue,
            LmStudioApiKey = apiKey,
            DockerModelRunnerHost = docker.NormalizedValue,
            VllmHost = vllmHost.NormalizedValue,
            VllmPort = vllmPort.NormalizedValue,
            MlxLmHost = mlx.NormalizedValue,
            RamaLamaHost = ramalama.NormalizedValue,
            FerrumHost = ferrum.NormalizedValue,
        });
        RefreshFromStore(notice: App.Settings.Problem is null
            ? "Saved provider settings. Applied to every llmfit call from now on."
            : null);
    }

    private void ClearProvidersButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        App.Settings.Update(s => s with
        {
            OllamaHost = null,
            LmStudioHost = null,
            LmStudioApiKey = null,
            DockerModelRunnerHost = null,
            VllmHost = null,
            VllmPort = null,
            MlxLmHost = null,
            RamaLamaHost = null,
            FerrumHost = null,
        });
        RefreshFromStore(notice: App.Settings.Problem is null ? "Cleared provider endpoint overrides." : null);
    }

    private void ResetAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        App.Settings.Update(s => EngineOptions.Default.ApplyTo(s));
        RefreshFromStore(notice: App.Settings.Problem is null ? "Cleared all llmfit option overrides." : null);
    }

    private void DismissNoticeButton_Click(object sender, RoutedEventArgs e)
    {
        NoticeBanner.Visibility = Visibility.Collapsed;
    }

    // ---- helpers ----

    private static void SetFieldError(TextBlock target, string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            target.Text = "";
            target.Visibility = Visibility.Collapsed;
        }
        else
        {
            target.Text = error;
            target.Visibility = Visibility.Visible;
        }
    }

    private static void SetBanner(Border banner, TextBlock messageBlock, string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            messageBlock.Text = "";
            banner.Visibility = Visibility.Collapsed;
        }
        else
        {
            messageBlock.Text = message;
            banner.Visibility = Visibility.Visible;
        }
    }

    private static void InitPicker(object picker)
    {
        if (App.MainWindow is { } w)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(w));
        }
    }
}
