using LlmFitWindows.App.Themes;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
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

    private EngineOptions? _lastAppliedSaved;
    private bool _filling;

    private static readonly SlowFolder s_folders = new();
    private readonly PathCheck _llamaCppCheck = new(s_folders, path => LlamaCppSetting.Validate(path), PathCheck.FolderNoAnswer);
    private readonly PathCheck _customModelsCheck = new(s_folders, path => SettingsValidator.ValidateCustomModelsFile(path), PathCheck.FileNoAnswer);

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
                ApplyViewState(SettingsViewStateBuilder.FromStateData(StateData), preserveDirtyInputs: false);
                return;
            }

            App.Settings.Changed += OnAppSettingsChanged;
            RefreshFromStore(preserveDirtyInputs: false);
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
        ForgetPathChecks();
    }

    private void ForgetPathChecks()
    {
        _llamaCppCheck.Forget();
        _customModelsCheck.Forget();
    }

    private void OnAppSettingsChanged(object? sender, AppSettings s) =>
        DispatcherQueue.TryEnqueue(() => RefreshFromStore(preserveDirtyInputs: true));

    private void RefreshFromStore(
        bool preserveDirtyInputs,
        IReadOnlyDictionary<string, string>? fieldErrors = null,
        string? notice = null)
    {
        var state = SettingsViewStateBuilder.FromStores(
            App.Data,
            App.Settings,
            EngineSettingsRuntime.ReadInheritedEnvironment(),
            fieldErrors,
            notice);
        ApplyViewState(state, preserveDirtyInputs);
        _ = ShowLlamaCppFolderAsync();
    }

    private int _folderLook;

    /// <summary>Says under the box when the saved folder is not there now. It can be on a drive that answers slowly.</summary>
    private async Task ShowLlamaCppFolderAsync()
    {
        try
        {
            var mine = ++_folderLook;
            var note = await EngineHost.Shared.LlamaCppFolderProblemAsync();
            if (mine == _folderLook && IsLoaded) SetNote(LlamaCppFolderNoteText, note);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "Settings: llama.cpp folder"); }
    }

    private EngineOptions ReadCurrentBoxValues() => new()
    {
        LlamaCppPath = LlamaCppPathBox.Text,
        LlamaServerHost = LlamaServerHostBox.Text,
        LlamaServerPort = LlamaServerPortBox.Text,
        CustomModelsPath = CustomModelsPathBox.Text,
        OllamaHost = OllamaHostBox.Text,
        LmStudioHost = LmStudioHostBox.Text,
        LmStudioApiKey = LmStudioApiKeyBox.Password,
        DockerModelRunnerHost = DockerHostBox.Text,
        VllmHost = VllmHostBox.Text,
        VllmPort = VllmPortBox.Text,
        MlxLmHost = MlxLmHostBox.Text,
        RamaLamaHost = RamaLamaHostBox.Text,
        FerrumHost = FerrumHostBox.Text,
    };

    private void ApplyViewState(SettingsViewState state, bool preserveDirtyInputs)
    {
        _filling = true;
        try
        {
            AppearanceChoice.SelectedIndex = Array.IndexOf(ThemeOrder, state.Theme);
            ColourBlindSwitch.IsOn = state.ColourBlindFriendly;

            var saved = state.Options;
            var display = preserveDirtyInputs && _lastAppliedSaved is { } prev
                ? SettingsDirtyMerge.MergeAll(ReadCurrentBoxValues(), prev, saved)
                : saved;
            _lastAppliedSaved = saved;

            LlamaCppPathBox.Text = display.LlamaCppPath ?? "";
            LlamaServerHostBox.Text = display.LlamaServerHost ?? "";
            LlamaServerPortBox.Text = display.LlamaServerPort ?? "";
            CustomModelsPathBox.Text = display.CustomModelsPath ?? "";
            OllamaHostBox.Text = display.OllamaHost ?? "";
            LmStudioHostBox.Text = display.LmStudioHost ?? "";
            LmStudioApiKeyBox.Password = display.LmStudioApiKey ?? "";
            DockerHostBox.Text = display.DockerModelRunnerHost ?? "";
            VllmHostBox.Text = display.VllmHost ?? "";
            VllmPortBox.Text = display.VllmPort ?? "";
            MlxLmHostBox.Text = display.MlxLmHost ?? "";
            RamaLamaHostBox.Text = display.RamaLamaHost ?? "";
            FerrumHostBox.Text = display.FerrumHost ?? "";

            // Show inherited Windows environment value for every managed variable when unset in the app.
            SetNote(LlamaCppInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvLlamaCppPath, saved.LlamaCppPath));
            SetNote(LlamaServerHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvLlamaServerHost, saved.LlamaServerHost));
            SetNote(LlamaServerPortInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvLlamaServerPort, saved.LlamaServerPort));
            SetNote(CustomModelsInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvCustomModels, saved.CustomModelsPath));
            SetNote(OllamaHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvOllamaHost, saved.OllamaHost));
            SetNote(LmStudioHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvLmStudioHost, saved.LmStudioHost));
            SetNote(LmStudioApiKeyInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvLmStudioApiKey, saved.LmStudioApiKey, isSecret: true));
            SetNote(DockerHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvDockerModelRunnerHost, saved.DockerModelRunnerHost));
            SetNote(VllmHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvVllmHost, saved.VllmHost));
            SetNote(VllmPortInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvVllmPort, saved.VllmPort));
            SetNote(MlxLmHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvMlxLmHost, saved.MlxLmHost));
            SetNote(RamaLamaHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvRamaLamaHost, saved.RamaLamaHost));
            SetNote(FerrumHostInheritedText, state.InheritedNoteFor(EngineOptionMetadata.EnvFerrumHost, saved.FerrumHost));

            SetNote(LmStudioApiKeyNoteText, state.LmStudioApiKeyNote);
            if (IsToolRun) SetNote(LlamaCppFolderNoteText, state.LlamaCppFolderNote);

            if (!preserveDirtyInputs || state.FieldErrors.Count > 0)
            {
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
            }

            // An earlier "Saved" goes when a later save failed.
            if (state.NoticeMessage is not null || !preserveDirtyInputs || state.StorageProblem is not null)
            {
                SetNotice(state.NoticeMessage);
            }
            SetBanner(StorageFallbackBanner, StorageFallbackMessage, state.StorageFallbackNote);
            StorageFallbackTitle.Text = state.StorageFallbackTitle ?? "";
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
        // The radio buttons also report the choice the page itself filled in, some time after it did so: nothing to save.
        if (choice == Appearance.Current) return;
        Appearance.Set(choice);
        RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? "Theme updated." : null);
    }

    private void ColourBlindSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_filling || IsToolRun || ColourBlindSwitch.IsOn == Appearance.ColourBlindFriendly) return;
        Appearance.SetColourBlindFriendly(ColourBlindSwitch.IsOn);
        RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? "Colours updated." : null);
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
            if (folder is null || !IsLoaded) return;
            LlamaCppPathBox.Text = folder.Path;
            _ = SaveLlamaCppFolderAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Folder picker failed for llama.cpp path.");
            SetFieldError(LlamaCppErrorText, "The folder picker could not open. Type the folder path instead.");
        }
    }

    private void SaveLlamaCppButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _ = SaveLlamaCppFolderAsync();
    }

    private void ClearLlamaCppButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        LlamaCppPathBox.Text = "";
        _ = SaveLlamaCppFolderAsync();
    }

    private async Task SaveLlamaCppFolderAsync()
    {
        try
        {
            if (await _llamaCppCheck.RunAsync(() => LlamaCppPathBox.Text) is not { } check) return;
            if (!check.IsValid)
            {
                SetFieldError(LlamaCppErrorText, check.Error);
                SetNotice(null);
                return;
            }

            SetFieldError(LlamaCppErrorText, null);
            App.Settings.Update(s => s with { LlamaCppPath = check.NormalizedValue }, clears: check.NormalizedValue is null);
            LlamaCppPathBox.Text = check.NormalizedValue ?? "";
            var msg = check.NormalizedValue is null
                ? "Cleared llama.cpp folder. llmfit will use LLAMA_CPP_PATH or PATH."
                : "Saved llama.cpp folder. llmfit uses it from now on.";
            RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? msg : null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "Settings: llama.cpp folder"); }
    }

    // ---- llama-server host and port ----

    private void SaveLlamaServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        var host = SettingsValidator.ValidateEndpoint(LlamaServerHostBox.Text, EngineOptionMetadata.EnvLlamaServerHost, requireScheme: true);
        var port = SettingsValidator.ValidatePort(LlamaServerPortBox.Text);

        SetFieldError(LlamaServerHostErrorText, host.Error);
        SetFieldError(LlamaServerPortErrorText, port.Error);
        if (!host.IsValid || !port.IsValid)
        {
            SetNotice(null);
            return;
        }

        App.Settings.Update(s => s with
        {
            LlamaServerHost = host.NormalizedValue,
            LlamaServerPort = port.NormalizedValue,
        });
        LlamaServerHostBox.Text = host.NormalizedValue ?? "";
        LlamaServerPortBox.Text = port.NormalizedValue ?? "";
        RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? "Saved llama-server settings." : null);
    }

    private void ClearLlamaServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        SetFieldError(LlamaServerHostErrorText, null);
        SetFieldError(LlamaServerPortErrorText, null);
        App.Settings.Update(s => s with { LlamaServerHost = null, LlamaServerPort = null }, clears: true);
        LlamaServerHostBox.Text = "";
        LlamaServerPortBox.Text = "";
        RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? "Cleared llama-server overrides." : null);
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
            if (file is null || !IsLoaded) return;
            CustomModelsPathBox.Text = file.Path;
            _ = SaveCustomModelsFileAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "File picker failed for custom models path.");
            SetFieldError(CustomModelsErrorText, "The file picker could not open. Type the file path instead.");
        }
    }

    private void SaveCustomModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _ = SaveCustomModelsFileAsync();
    }

    private void ClearCustomModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        CustomModelsPathBox.Text = "";
        _ = SaveCustomModelsFileAsync();
    }

    private async Task SaveCustomModelsFileAsync()
    {
        try
        {
            if (await _customModelsCheck.RunAsync(() => CustomModelsPathBox.Text) is not { } check) return;
            if (!check.IsValid)
            {
                SetFieldError(CustomModelsErrorText, check.Error);
                SetNotice(null);
                return;
            }

            SetFieldError(CustomModelsErrorText, null);
            App.Settings.Update(s => s with { CustomModelsPath = check.NormalizedValue }, clears: check.NormalizedValue is null);
            CustomModelsPathBox.Text = check.NormalizedValue ?? "";
            var msg = check.NormalizedValue is null
                ? "Cleared custom models file override."
                : "Saved custom models file.";
            RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? msg : null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorReporter.Report(ex, "Settings: custom models file"); }
    }

    // ---- Provider endpoints ----

    private void SaveProvidersButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        var ollama = SettingsValidator.ValidateEndpoint(OllamaHostBox.Text, EngineOptionMetadata.EnvOllamaHost, requireScheme: false);
        var lmHost = SettingsValidator.ValidateEndpoint(LmStudioHostBox.Text, EngineOptionMetadata.EnvLmStudioHost, requireScheme: false);
        var docker = SettingsValidator.ValidateEndpoint(DockerHostBox.Text, EngineOptionMetadata.EnvDockerModelRunnerHost, requireScheme: false);
        var vllmHost = SettingsValidator.ValidateEndpoint(VllmHostBox.Text, EngineOptionMetadata.EnvVllmHost, requireScheme: false);
        var vllmPort = SettingsValidator.ValidatePort(VllmPortBox.Text);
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
            SetNotice(null);
            return;
        }

        var apiKey = string.IsNullOrWhiteSpace(LmStudioApiKeyBox.Password) ? null : LmStudioApiKeyBox.Password.Trim();
        // A blank box keeps a saved key this PC cannot read (from another PC); Clear removes it.
        App.Settings.Update(s => s.WithLmStudioKeyFromBox(apiKey) with
        {
            OllamaHost = ollama.NormalizedValue,
            LmStudioHost = lmHost.NormalizedValue,
            DockerModelRunnerHost = docker.NormalizedValue,
            VllmHost = vllmHost.NormalizedValue,
            VllmPort = vllmPort.NormalizedValue,
            MlxLmHost = mlx.NormalizedValue,
            RamaLamaHost = ramalama.NormalizedValue,
            FerrumHost = ferrum.NormalizedValue,
        });
        OllamaHostBox.Text = ollama.NormalizedValue ?? "";
        LmStudioHostBox.Text = lmHost.NormalizedValue ?? "";
        LmStudioApiKeyBox.Password = apiKey ?? "";
        DockerHostBox.Text = docker.NormalizedValue ?? "";
        VllmHostBox.Text = vllmHost.NormalizedValue ?? "";
        VllmPortBox.Text = vllmPort.NormalizedValue ?? "";
        MlxLmHostBox.Text = mlx.NormalizedValue ?? "";
        RamaLamaHostBox.Text = ramalama.NormalizedValue ?? "";
        FerrumHostBox.Text = ferrum.NormalizedValue ?? "";
        RefreshFromStore(
            preserveDirtyInputs: true,
            notice: App.Settings.Problem is null
                ? "Saved provider settings. Applied to every llmfit call from now on."
                : null);
    }

    private void ClearProvidersButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        SetFieldError(OllamaHostErrorText, null);
        SetFieldError(LmStudioHostErrorText, null);
        SetFieldError(DockerHostErrorText, null);
        SetFieldError(VllmHostErrorText, null);
        SetFieldError(VllmPortErrorText, null);
        SetFieldError(MlxLmHostErrorText, null);
        SetFieldError(RamaLamaHostErrorText, null);
        SetFieldError(FerrumHostErrorText, null);
        App.Settings.Update(s => s with
        {
            OllamaHost = null,
            LmStudioHost = null,
            LmStudioApiKey = null,
            LmStudioApiKeyProtected = null,
            LmStudioApiKeyUnreadable = false,
            DockerModelRunnerHost = null,
            VllmHost = null,
            VllmPort = null,
            MlxLmHost = null,
            RamaLamaHost = null,
            FerrumHost = null,
        }, clears: true);
        OllamaHostBox.Text = "";
        LmStudioHostBox.Text = "";
        LmStudioApiKeyBox.Password = "";
        DockerHostBox.Text = "";
        VllmHostBox.Text = "";
        VllmPortBox.Text = "";
        MlxLmHostBox.Text = "";
        RamaLamaHostBox.Text = "";
        FerrumHostBox.Text = "";
        RefreshFromStore(preserveDirtyInputs: true, notice: App.Settings.Problem is null ? "Cleared provider endpoint overrides." : null);
    }

    private void ResetAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        ForgetPathChecks();
        App.Settings.Update(s => EngineOptions.Default.ApplyTo(s), clears: true);
        RefreshFromStore(preserveDirtyInputs: false, notice: App.Settings.Problem is null ? "Cleared all llmfit option overrides." : null);
    }

    private void DismissNoticeButton_Click(object sender, RoutedEventArgs e)
    {
        SetNotice(null);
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

    private static void SetNote(TextBlock target, string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            target.Text = "";
            target.Visibility = Visibility.Collapsed;
        }
        else
        {
            target.Text = note;
            target.Visibility = Visibility.Visible;
        }
    }

    /// <summary>The "Saved" message stands above the page, where it is seen at any scroll position. The page is scrolled by
    /// the height it takes or gives back, so nothing the user is about to press moves.</summary>
    private void SetNotice(string? message)
    {
        var before = Scroller.ActualHeight;
        var offset = Scroller.VerticalOffset;
        NoticeBanner.Margin = new Thickness(PageMargin.Left, 16, PageMargin.Right, 0); // in line with the page's column
        NoticeBanner.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        NoticeBannerMessage.Text = message ?? "";
        if (IsToolRun || before <= 0) return;
        NoticeHost.UpdateLayout();
        var taken = before - Scroller.ActualHeight;
        if (taken != 0) Scroller.ChangeView(null, Math.Max(0, offset + taken), null, disableAnimation: true);
        if (NoticeBanner.Visibility == Visibility.Visible) // a live text is read only when the page says that it changed
            FrameworkElementAutomationPeer.CreatePeerForElement(NoticeBannerMessage).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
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
