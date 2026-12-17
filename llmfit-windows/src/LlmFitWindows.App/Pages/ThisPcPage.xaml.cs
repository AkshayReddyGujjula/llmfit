using System.Runtime.InteropServices;
using LlmFitWindows.App.Themes;
using LlmFitWindows.App.Controls;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace LlmFitWindows.App.Pages;

/// <summary>This PC page backed by <c>llmfit system</c>, <c>hardware</c> (list, show, path, validate) and <c>doctor</c>.</summary>
public sealed partial class ThisPcPage : AppPageBase
{
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _profileCts;
    private CancellationTokenSource? _doctorCts;
    private CancellationTokenSource? _validateCts;
    private int _loadGen;
    private int _profileGen;
    private int _doctorGen;
    private int _validateGen;
    private ThisPcViewState _state = ThisPcViewStateBuilder.Loading();
    private bool _loaded;
    private int _tilesCols = -1;
    private int _detailsCols = -1;

    public ThisPcPage()
    {
        InitializeComponent();
        DoctorHintText.Text = DoctorView.EmailHint;
        PageColumn.SizeChanged += (_, e) => Relayout(e.NewSize.Width);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        _ = StartLoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        CancelAll();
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
                if (!HasSectionLoading() && _loadCts is null) return false;
                CancelAll();
                MarkLoadingSectionsCancelled();
                return true;
            default:
                return false;
        }
    }

    private bool HasSectionLoading() =>
        _state.Kind == ThisPcStateKind.Loading
        || _state.Profiles.State == ThisPcSectionState.Loading
        || _state.Profiles.SelectedProfileState == ThisPcSectionState.Loading
        || _state.Doctor.State == ThisPcSectionState.Loading
        || _state.Profiles.Validation is { State: ThisPcSectionState.Loading };

    private void CancelAll()
    {
        _loadGen++;
        _profileGen++;
        _doctorGen++;
        _validateGen++;
        Cancel(ref _loadCts);
        Cancel(ref _profileCts);
        Cancel(ref _doctorCts);
        Cancel(ref _validateCts);
    }

    private static void Cancel(ref CancellationTokenSource? cts)
    {
        if (cts is null) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
        cts.Dispose();
        cts = null;
    }

    /// <summary>Esc during a section load: every section still on its spinner becomes a visible Cancelled state with
    /// its controls usable again. Never leaves a loading block or a disabled button behind.</summary>
    private void MarkLoadingSectionsCancelled()
    {
        if (!_loaded) return;

        if (_state.Kind == ThisPcStateKind.Loading)
        {
            ApplyState(new ThisPcViewState
            {
                Kind = ThisPcStateKind.Cancelled,
                ErrorTitle = "Cancelled",
                ErrorBody = "Stopped before llmfit finished reading this PC's hardware.",
            });
            IsReady = true;
            return;
        }

        if (!_state.HasSystem) return;

        var profiles = _state.Profiles;
        if (profiles.State == ThisPcSectionState.Loading)
        {
            profiles = profiles with
            {
                State = ThisPcSectionState.Cancelled,
                ErrorMessage = "Stopped before llmfit finished listing the hardware profiles.",
            };
        }
        if (profiles.SelectedProfileState == ThisPcSectionState.Loading)
        {
            profiles = profiles with
            {
                SelectedProfileState = ThisPcSectionState.Cancelled,
                SelectedProfileError = "Stopped before llmfit finished reading this profile.",
            };
        }
        if (profiles.Validation is { State: ThisPcSectionState.Loading } validating)
        {
            profiles = profiles with
            {
                Validation = validating with
                {
                    State = ThisPcSectionState.Cancelled,
                    Summary = "Stopped before llmfit finished validating this file.",
                    Results = [],
                },
            };
        }

        var doctor = _state.Doctor.State == ThisPcSectionState.Loading ? DoctorView.Cancelled : _state.Doctor;
        ApplyState(_state with { Profiles = profiles, Doctor = doctor });
    }

    private LlmFitClient Client() => EngineHost.Shared.Client;

    private async Task StartLoadAsync()
    {
        CancelAll();
        CopyStatusText.Visibility = CopyPathStatusText.Visibility = Visibility.Collapsed;
        CopyStatusText.Text = CopyPathStatusText.Text = "";

        if (IsToolRun)
        {
            ApplyState(ThisPcViewStateBuilder.FromStateData(StateData));
            IsReady = true;
            return;
        }

        ApplyState(ThisPcViewStateBuilder.Loading());
        var gen = ++_loadGen;
        var doctorGen = _doctorGen;
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var client = Client();
        var stamp = ModelsPage.CurrentEngineStamp();

        try
        {
            var sysState = await ThisPcLoader.LoadSystemAsync(client, ct: cts.Token,
                read: specs => SystemReading.Shared.Store(stamp, specs));
            if (!_loaded || gen != _loadGen || cts.IsCancellationRequested) return;

            if (!sysState.HasSystem)
            {
                ApplyState(sysState);
                IsReady = true;
                return;
            }

            ApplyState(sysState with
            {
                Profiles = HardwareProfilesView.Empty with { State = ThisPcSectionState.Loading },
                Doctor = new DoctorView { State = ThisPcSectionState.Loading },
            });
            IsReady = true;

            var profilesTask = ThisPcLoader.LoadProfilesAsync(client, ct: cts.Token);
            var doctorTask = ThisPcLoader.LoadDoctorAsync(client, ct: cts.Token);

            var profiles = await profilesTask;
            if (!_loaded || gen != _loadGen || cts.IsCancellationRequested) return;
            // Keep any profile selection or validation started while the profile list was loading.
            var currentProfiles = _state.Profiles;
            var mergedProfiles = profiles with
            {
                SelectedProfileName = currentProfiles.SelectedProfileName ?? profiles.SelectedProfileName,
                SelectedProfileState = currentProfiles.SelectedProfileName is not null
                    ? currentProfiles.SelectedProfileState
                    : profiles.SelectedProfileState,
                SelectedProfile = currentProfiles.SelectedProfileName is not null
                    ? currentProfiles.SelectedProfile
                    : profiles.SelectedProfile,
                SelectedProfileError = currentProfiles.SelectedProfileName is not null
                    ? currentProfiles.SelectedProfileError
                    : profiles.SelectedProfileError,
                Validation = currentProfiles.Validation ?? profiles.Validation,
            };
            ApplyState(_state with { Profiles = mergedProfiles });

            var doctor = await doctorTask;
            if (!_loaded || gen != _loadGen || doctorGen != _doctorGen || cts.IsCancellationRequested) return;
            ApplyState(_state with { Doctor = doctor });
        }
        catch (OperationCanceledException)
        {
            // Esc and a newer load both advance _loadGen; Esc owns the cancellation UI.
            if (!_loaded || gen != _loadGen) return;
            if (!_state.HasSystem)
            {
                ApplyState(new ThisPcViewState
                {
                    Kind = ThisPcStateKind.Cancelled,
                    ErrorTitle = "Cancelled",
                    ErrorBody = "Stopped before llmfit finished reading this PC's hardware.",
                });
                IsReady = true;
            }
            else
            {
                MarkLoadingSectionsCancelled();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_loaded || gen != _loadGen) return;
            ErrorReporter.Report(ex, "This PC: load");
            IsReady = true;
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) _loadCts = null;
        }
    }

    // ---- Actions ----

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _ = StartLoadAsync();
    }

    private void ErrorView_ActionClicked(object? sender, EventArgs e)
    {
        if (!IsToolRun) _ = StartLoadAsync();
    }

    private void CopyPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state.Profiles.ProfilesPath is { Length: > 0 } p)
        {
            CopyToClipboard(p, "Copied profiles folder path to clipboard.", CopyPathStatusText);
        }
    }

    private void CopyDoctorButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state.Doctor.Markdown is { Length: > 0 } md)
        {
            CopyToClipboard(DoctorView.EmailText(md, AboutPage.ReadAppVersion()), "Copied doctor report to clipboard.", CopyStatusText);
        }
    }

    private void RunDoctorButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsToolRun) _ = RefreshDoctorAsync();
    }

    private async Task RefreshDoctorAsync()
    {
        Cancel(ref _doctorCts);
        var gen = ++_doctorGen;
        var cts = new CancellationTokenSource();
        _doctorCts = cts;
        ApplyState(_state with { Doctor = new DoctorView { State = ThisPcSectionState.Loading } });
        try
        {
            var doctor = await ThisPcLoader.LoadDoctorAsync(Client(), ct: cts.Token);
            if (!_loaded || gen != _doctorGen || cts.IsCancellationRequested) return;
            ApplyState(_state with { Doctor = doctor });
        }
        catch (OperationCanceledException)
        {
            if (_loaded && gen == _doctorGen) ApplyState(_state with { Doctor = DoctorView.Cancelled });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_loaded || gen != _doctorGen) return;
            ErrorReporter.Report(ex, "This PC: doctor");
            ApplyState(_state with
            {
                Doctor = new DoctorView
                {
                    State = ThisPcSectionState.Error,
                    ErrorMessage = "Could not run llmfit doctor.",
                },
            });
        }
        finally
        {
            if (ReferenceEquals(_doctorCts, cts))
            {
                cts.Dispose();
                _doctorCts = null;
            }
        }
    }

    private async Task SelectProfileAsync(string profileName)
    {
        if (IsToolRun) return;
        Cancel(ref _profileCts);
        var gen = ++_profileGen;
        var cts = new CancellationTokenSource();
        _profileCts = cts;

        ApplyState(_state with
        {
            Profiles = _state.Profiles with
            {
                SelectedProfileName = profileName,
                SelectedProfileState = ThisPcSectionState.Loading,
                SelectedProfile = null,
                SelectedProfileError = null,
            },
        });

        try
        {
            var (status, detail, error) = await ThisPcLoader.LoadProfileDetailAsync(Client(), profileName, ct: cts.Token);
            if (!_loaded || gen != _profileGen || cts.IsCancellationRequested) return;
            ApplyState(_state with
            {
                Profiles = _state.Profiles with
                {
                    SelectedProfileName = profileName,
                    SelectedProfileState = status,
                    SelectedProfile = detail,
                    SelectedProfileError = error,
                },
            });
        }
        catch (OperationCanceledException)
        {
            if (_loaded && gen == _profileGen) ShowSelectedProfileCancelled(profileName);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_loaded || gen != _profileGen) return;
            ErrorReporter.Report(ex, "This PC: hardware show");
            ApplyState(_state with
            {
                Profiles = _state.Profiles with
                {
                    SelectedProfileName = profileName,
                    SelectedProfileState = ThisPcSectionState.Error,
                    SelectedProfile = null,
                    SelectedProfileError = "Could not load the hardware profile.",
                },
            });
        }
        finally
        {
            if (ReferenceEquals(_profileCts, cts))
            {
                cts.Dispose();
                _profileCts = null;
            }
        }
    }

    private void ShowSelectedProfileCancelled(string profileName) =>
        ApplyState(_state with
        {
            Profiles = _state.Profiles with
            {
                SelectedProfileName = profileName,
                SelectedProfileState = ThisPcSectionState.Cancelled,
                SelectedProfile = null,
                SelectedProfileError = "Stopped before llmfit finished reading this profile.",
            },
        });

    private async void ValidateButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsToolRun) return;
        Cancel(ref _validateCts);
        var gen = ++_validateGen;
        var cts = new CancellationTokenSource();
        _validateCts = cts;
        var path = ValidatePathBox.Text;

        ApplyState(_state with
        {
            Profiles = _state.Profiles with
            {
                Validation = new HardwareValidationView
                {
                    Ok = false,
                    Summary = "Running llmfit hardware validate...",
                    Results = [],
                    State = ThisPcSectionState.Loading,
                },
            },
        });

        try
        {
            var validation = await ThisPcLoader.ValidateProfileAsync(Client(), path, ct: cts.Token);
            if (!_loaded || gen != _validateGen || cts.IsCancellationRequested) return;
            ApplyState(_state with
            {
                Profiles = _state.Profiles with { Validation = validation },
            });
        }
        catch (OperationCanceledException)
        {
            if (_loaded && gen == _validateGen)
            {
                ApplyState(_state with
                {
                    Profiles = _state.Profiles with
                    {
                        Validation = new HardwareValidationView
                        {
                            Ok = false,
                            Summary = "Stopped before llmfit finished validating this file.",
                            Results = [],
                            State = ThisPcSectionState.Cancelled,
                        },
                    },
                });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_loaded || gen != _validateGen) return;
            ErrorReporter.Report(ex, "This PC: hardware validate");
            ApplyState(_state with
            {
                Profiles = _state.Profiles with
                {
                    Validation = new HardwareValidationView
                    {
                        Ok = false,
                        Summary = "Could not run llmfit hardware validate.",
                        Results = [],
                        State = ThisPcSectionState.Error,
                    },
                },
            });
        }
        finally
        {
            if (ReferenceEquals(_validateCts, cts))
            {
                cts.Dispose();
                _validateCts = null;
            }
        }
    }

    private static void CopyToClipboard(string text, string confirmation, TextBlock status)
    {
        try
        {
            var pkg = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            pkg.SetText(text);
            Clipboard.SetContent(pkg);
            Clipboard.Flush();
            status.Text = confirmation;
        }
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException)
        {
            status.Text = "Could not copy to clipboard.";
        }
        status.Visibility = Visibility.Visible;
    }

    // ---- Rendering ----

    private void ApplyState(ThisPcViewState state)
    {
        _state = state;
        RefreshButton.IsEnabled = !IsToolRun && state.Kind != ThisPcStateKind.Loading;

        LoadingView.Visibility = Visibility.Collapsed;
        ErrorView.Visibility = Visibility.Collapsed;
        ErrorDetailBox.Visibility = Visibility.Collapsed;
        MainContent.Visibility = Visibility.Collapsed;

        if (state.Kind == ThisPcStateKind.Loading)
        {
            LoadingView.Visibility = Visibility.Visible;
            return;
        }

        if (!state.HasSystem || state.System is null)
        {
            ErrorView.Glyph = state.Kind switch
            {
                ThisPcStateKind.EngineMissing => "\uE7BA",
                ThisPcStateKind.EngineCrashed or ThisPcStateKind.BadOutput => "\uEA39",
                _ => "\uE946",
            };
            ErrorView.Title = state.ErrorTitle;
            ErrorView.Body = state.ErrorBody;
            ErrorView.ActionText = "Try again";
            ErrorView.ActionAutomationId = "ThisPc_Retry";
            ErrorView.Visibility = Visibility.Visible;

            if (!string.IsNullOrWhiteSpace(state.ErrorDetail))
            {
                ErrorDetailText.Text = state.ErrorDetail;
                ErrorDetailBox.Visibility = Visibility.Visible;
            }
            return;
        }

        RenderSystem(state.System);
        RenderProfiles(state.Profiles);
        RenderDoctor(state.Doctor);

        MainContent.Visibility = Visibility.Visible;
        _tilesCols = -1;
        _detailsCols = -1;
        Relayout(PageColumn.ActualWidth);
    }

    private void RenderSystem(ThisPcSystemView sys)
    {
        // System bar summary (llmfit's own system bar fields and wording)
        var cpuSummary = sys.CpuCoresText == LlmNumber.Missing
            ? $"CPU: {sys.CpuName}"
            : $"CPU: {sys.CpuName} ({LogicalCores.Text(sys.CpuCoresText)})";
        var ramSummary = $"RAM: {sys.AvailableRamGbText}\u2060\u00A0GB avail / {sys.TotalRamGbText}\u2060\u00A0GB total";
        var gpuSummary = sys.HasGpu == false
            ? $"GPU: none that llmfit can use ({sys.Backend})"
            : $"GPU: {sys.GpuBarSummary}";
        SystemBarText.Text = $"{cpuSummary}   |\u2060\u00A0\u00A0\u00A0{ramSummary}   |\u2060\u00A0\u00A0\u00A0{gpuSummary}";

        // 4 Hardware tiles
        TilesGrid.Children.Clear();
        TilesGrid.Children.Add(BuildPartTile(
            "\uE950", "NeutralIconStyle", "Processor",
            sys.CpuName,
            sys.CpuCoresText == LlmNumber.Missing ? "Cores: -" : LogicalCores.Text(sys.CpuCoresText),
            "ThisPc_Tile_Cpu"));

        var ramBody = new StackPanel { Spacing = 6 };
        ramBody.Children.Add(new TextBlock
        {
            Text = sys.TotalRamGbText == LlmNumber.Missing ? LlmNumber.Missing : $"{sys.TotalRamGbText}\u2060\u00A0GB total",
            Style = AppStyle("AppBodyTextStyle"),
            FontWeight = FontWeights.SemiBold,
        });
        ramBody.Children.Add(Caption(sys.AvailableRamGbText == LlmNumber.Missing
            ? "Available: -"
            : $"{sys.AvailableRamGbText}\u2060\u00A0GB available"));
        ramBody.Children.Add(BuildRamBar(sys.AvailableRamGbValue, sys.TotalRamGbValue, sys.AvailableRamGbText, sys.TotalRamGbText));
        TilesGrid.Children.Add(BuildPartTileCustom("\uE964", "MemoryIconStyle", "Memory", ramBody, "ThisPc_Tile_Ram"));

        var gpuDetail = sys.HasGpu == false
            ? ""
            : sys.GpuVramGbText == LlmNumber.Missing
                ? $"Count: {sys.GpuCountText}  |\u2060\u00A0\u00A0VRAM: -"
                : $"{sys.GpuVramGbText}\u2060\u00A0GB {(sys.UnifiedMemory == true ? "shared pool" : "VRAM per card")}  |\u2060\u00A0\u00A0Count: {(sys.Gpus.Count > 1 ? sys.Gpus[0].CountText : sys.GpuCountText)}"; // the main kind of card
        TilesGrid.Children.Add(BuildPartTile(
            "\uE7F4", "NeutralIconStyle", "Graphics",
            sys.HasGpu == false ? "No graphics chip that llmfit can use" : sys.GpuName,
            gpuDetail,
            "ThisPc_Tile_Gpu"));

        TilesGrid.Children.Add(BuildPartTile(
            "\uE9D9", "NeutralIconStyle", "Backend",
            sys.Backend,
            $"Unified memory: {sys.UnifiedMemoryText}  |\u2060\u00A0\u00A0GPU\u2060\u00A0available:\u2060\u00A0{WithUnit(sys.GpuAvailableGbText, "\u2060\u00A0GB")}",
            "ThisPc_Tile_Backend"));

        // GPUs + Providers cards
        DetailsGrid.Children.Clear();

        var gpusPanel = new StackPanel { Spacing = 10 };
        gpusPanel.Children.Add(SectionHeading("Detected GPUs"));
        if (sys.Gpus.Count == 0)
        {
            gpusPanel.Children.Add(SecondaryText("No GPU groups reported by llmfit."));
        }
        else
        {
            foreach (var gpu in sys.Gpus)
            {
                var gpuBox = new StackPanel { Spacing = 6 };
                gpuBox.Children.Add(new TextBlock
                {
                    Text = gpu.Name,
                    Style = AppStyle("AppBodySmallTextStyle"),
                    FontWeight = FontWeights.SemiBold,
                    IsTextSelectionEnabled = true,
                });
                var rows = new List<(string, string)>
                {
                    ("Backend", gpu.Backend),
                    ("Count", gpu.CountText),
                    (gpu.VramLabel, WithUnit(gpu.VramGbText, " GB")),
                    (gpu.FreeVramLabel, WithUnit(gpu.FreeVramGbText, " GB")),
                    ("Unified memory", gpu.UnifiedMemoryText),
                    ("Memory bandwidth", WithUnit(gpu.MemoryBandwidthGbpsText, " GB/s")),
                };
                if (gpu.PcieLinks.Count > 0)
                {
                    rows.Add(("PCIe links", string.Join("; ", gpu.PcieLinks)));
                }
                gpuBox.Children.Add(BuildKvGrid(rows));
                gpusPanel.Children.Add(gpuBox);
            }
        }
        DetailsGrid.Children.Add(WrapCard(gpusPanel, "ThisPc_GpusCard"));

        var provPanel = new StackPanel { Spacing = 10 };
        provPanel.Children.Add(SectionHeading("Providers"));
        if (sys.Providers.Count == 0)
        {
            provPanel.Children.Add(SecondaryText("No provider entries reported by llmfit system."));
        }
        else
        {
            foreach (var prov in sys.Providers)
            {
                var provStack = new StackPanel { Spacing = 8 };
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                titleRow.Children.Add(new TextBlock
                {
                    Text = prov.Name,
                    Style = AppStyle("AppBodyTextStyle"),
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                titleRow.Children.Add(BuildStatusPill(prov.AvailableText == "Available", prov.AvailableText));
                provStack.Children.Add(titleRow);

                provStack.Children.Add(BuildKvGrid(
                [
                    ("Binary style", prov.BinaryStyle),
                    ("Detection hint", prov.DetectionHint),
                    ("Server running", prov.ServerRunningText),
                    ("llama-cli path", prov.LlamaCliPath),
                    ("llama-server path", prov.LlamaServerPath),
                ]));
                provPanel.Children.Add(provStack);
            }
        }
        DetailsGrid.Children.Add(WrapCard(provPanel, "ThisPc_ProvidersCard"));
    }

    private void RenderProfiles(HardwareProfilesView profiles)
    {
        ProfilesLoading.Visibility = profiles.State == ThisPcSectionState.Loading ? Visibility.Visible : Visibility.Collapsed;
        // One place owns the button: a finished, failed or cancelled validation always gives it back.
        ValidateButton.IsEnabled = !IsToolRun && profiles.Validation?.State != ThisPcSectionState.Loading;

        if (!string.IsNullOrWhiteSpace(profiles.ProfilesPath))
        {
            var existsSuffix = profiles.ProfilesPathExists switch
            {
                true => " (exists)",
                false => " (directory does not exist yet)",
                _ => "",
            };
            ProfilesPathText.Text = $"User profiles folder: {profiles.ProfilesPath}{existsSuffix}";
            CopyPathButton.Visibility = Visibility.Visible;
        }
        else
        {
            ProfilesPathText.Text = "User profiles folder: -";
            CopyPathButton.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrWhiteSpace(profiles.EnvProfilesPath))
        {
            EnvProfilesPathText.Text = $"LLMFIT_HARDWARE_PROFILES: {profiles.EnvProfilesPath}";
            EnvProfilesPathText.Visibility = Visibility.Visible;
        }
        else
        {
            EnvProfilesPathText.Visibility = Visibility.Collapsed;
        }

        var errorLines = new List<string>();
        if (profiles.State is ThisPcSectionState.Error or ThisPcSectionState.NotLoaded
            && !string.IsNullOrWhiteSpace(profiles.ErrorMessage))
        {
            errorLines.Add(profiles.ErrorMessage);
        }
        foreach (var err in profiles.LoadErrors) errorLines.Add($"Ignored {err.Path}: {err.Error}");
        if (errorLines.Count > 0)
        {
            ProfilesErrorText.Text = string.Join("\n", errorLines);
            ProfilesErrorBanner.Visibility = Visibility.Visible;
        }
        else
        {
            ProfilesErrorText.Text = "";
            ProfilesErrorBanner.Visibility = Visibility.Collapsed;
        }

        ProfilesListPanel.Children.Clear();
        if (profiles.State == ThisPcSectionState.Ready && profiles.Profiles.Count == 0)
        {
            ProfilesListPanel.Children.Add(SecondaryText("No hardware profiles reported by llmfit."));
        }
        else if (profiles.State == ThisPcSectionState.Cancelled)
        {
            ProfilesListPanel.Children.Add(SecondaryText(
                profiles.ErrorMessage ?? "Stopped before llmfit finished listing the hardware profiles."));
        }
        else
        {
            foreach (var p in profiles.Profiles)
            {
                var selected = string.Equals(p.Name, profiles.SelectedProfileName, StringComparison.OrdinalIgnoreCase);
                var btn = new Button
                {
                    Style = (Style)Resources[selected ? "ProfileRowSelectedButtonStyle" : "ProfileRowButtonStyle"],
                };
                AutomationProperties.SetAutomationId(btn, "ThisPc_Profile_" + SafeId(p.Name));
                AutomationProperties.SetName(btn, $"Inspect hardware profile {p.Name}");

                var content = new StackPanel { Spacing = 4 };
                // Name and origin each get their own wrapping line inside the row: a user profile's origin is a full
                // file path, which ran past the page column in a fixed-width chip.
                content.Children.Add(new TextBlock
                {
                    Text = p.Name,
                    Style = AppStyle("AppBodySmallTextStyle"),
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                });
                var origin = Caption(p.Origin);
                ToolTipService.SetToolTip(origin, p.Origin);
                content.Children.Add(origin);

                var specsText = $"RAM: {WithUnit(p.TotalRamGbText, " GB")}  |\u2060\u00A0\u00A0Unified: {p.UnifiedMemoryText}  |\u2060\u00A0\u00A0" +
                                $"GPU BW: {WithUnit(p.GpuBandwidthGbpsText, " GB/s")}  |\u2060\u00A0\u00A0" +
                                $"DDR BW: {WithUnit(p.DdrBandwidthGbpsText, " GB/s")}  |\u2060\u00A0\u00A0" +
                                $"FP16: {WithUnit(p.GpuComputeTflopsFp16Text, " TFLOP/s")}  |\u2060\u00A0\u00A0" +
                                $"Calibration entries: {p.CalibrationEntriesText}";
                content.Children.Add(Caption(specsText));
                btn.Content = content;

                var nameCopy = p.Name;
                btn.Click += (_, _) => _ = SelectProfileAsync(nameCopy);
                ProfilesListPanel.Children.Add(btn);
            }
        }

        // Selected profile detail (hardware show)
        ProfileDetailContent.Children.Clear();
        if (profiles.SelectedProfileState == ThisPcSectionState.Loading)
        {
            ProfileDetailContent.Children.Add(new LoadingBlock { Text = $"Loading profile {profiles.SelectedProfileName}..." });
            ProfileDetailCard.Visibility = Visibility.Visible;
        }
        else if (profiles.SelectedProfileState == ThisPcSectionState.Error)
        {
            ProfileDetailContent.Children.Add(SecondaryText(profiles.SelectedProfileError ?? "Could not load hardware profile."));
            ProfileDetailCard.Visibility = Visibility.Visible;
        }
        else if (profiles.SelectedProfileState == ThisPcSectionState.Cancelled)
        {
            ProfileDetailContent.Children.Add(SecondaryText(
                profiles.SelectedProfileError ?? "Stopped before llmfit finished reading this profile."));
            ProfileDetailCard.Visibility = Visibility.Visible;
        }
        else if (profiles.SelectedProfile is { } detail)
        {
            ProfileDetailContent.Children.Add(new TextBlock
            {
                Text = $"Profile: {detail.Name}",
                Style = AppStyle("AppBodyTextStyle"),
                FontWeight = FontWeights.SemiBold,
            });
            var metaRows = new List<(string, string)>
            {
                ("Source", detail.Origin),
                ("Schema version", detail.SchemaVersionText),
            };
            if (!string.IsNullOrWhiteSpace(detail.MatchGpuContains))
            {
                metaRows.Add(("Describes GPU", detail.MatchGpuContains + " (provenance only)"));
            }
            if (!string.IsNullOrWhiteSpace(detail.Description))
            {
                metaRows.Add(("Description", detail.Description));
            }
            ProfileDetailContent.Children.Add(BuildKvGrid(metaRows));

            if (detail.HardwareEntries.Count > 0)
            {
                ProfileDetailContent.Children.Add(SubHeading("Profile hardware"));
                ProfileDetailContent.Children.Add(BuildKvGrid(detail.HardwareEntries.Select(e => (e.Label, e.Value)).ToList()));
            }
            if (detail.EstimationEntries.Count > 0)
            {
                ProfileDetailContent.Children.Add(SubHeading("Estimation"));
                ProfileDetailContent.Children.Add(BuildKvGrid(detail.EstimationEntries.Select(e => (e.Label, e.Value)).ToList()));
            }
            if (detail.CalibrationEntries.Count > 0)
            {
                // llmfit's own heading: "Calibration (N entries, recorded but not applied in schema version 1)".
                var n = detail.CalibrationEntries.Count;
                var entries = n == 1 ? "entry" : "entries";
                var calNote = detail.CalibrationApplied == true
                    ? $"Calibration ({n} {entries})"
                    : $"Calibration ({n} {entries}, recorded but not applied in schema version {detail.SchemaVersionText})";
                ProfileDetailContent.Children.Add(SubHeading(calNote));
                foreach (var c in detail.CalibrationEntries)
                {
                    var source = c.Source == LlmNumber.Missing ? "" : $" ({c.Source})";
                    ProfileDetailContent.Children.Add(Caption(
                        $"- {c.Model} {c.Quant} {c.RunMode} - {c.MeasuredTpsText}\u2060\u00A0tok/s{source}"));
                }
            }

            ProfileDetailContent.Children.Add(SubHeading("On this machine (effective)"));
            ProfileDetailContent.Children.Add(BuildKvGrid(
            [
                ("Total RAM", WithUnit(detail.Effective.TotalRamGbText, " GB")),
                ("Unified memory", detail.Effective.UnifiedMemoryText),
                ("VRAM pool", WithUnit(detail.Effective.GpuVramGbText, " GB")),
                ("GPU bandwidth used", WithUnit(detail.Effective.GpuBandwidthGbpsText, " GB/s")),
                ("Efficiency", detail.Effective.EfficiencyText),
            ]));
            if (!string.IsNullOrWhiteSpace(detail.EffectiveNote))
            {
                ProfileDetailContent.Children.Add(Caption(detail.EffectiveNote));
            }
            ProfileDetailCard.Visibility = Visibility.Visible;
        }
        else
        {
            ProfileDetailCard.Visibility = Visibility.Collapsed;
        }

        // Validation results
        ValidationItemsPanel.Children.Clear();
        if (profiles.Validation is { } val)
        {
            var (styleKey, glyph, brushKey, title) = val.State switch
            {
                ThisPcSectionState.Loading => ("InfoBannerStyle", "\uE946", "AccentBrush", "Validating with llmfit"),
                ThisPcSectionState.Cancelled => ("WarnBannerStyle", "\uE7BA", "CautionTextBrush", "Validation cancelled"),
                _ when val.Ok => ("SuccessBannerStyle", "\uE73E", "PositiveTextBrush", "Validation passed"),
                _ => ("ErrorBannerStyle", "\uEA39", "CriticalTextBrush", "Validation failed"),
            };
            ValidationBanner.Style = (Style)Resources[styleKey];
            ValidationIcon.Glyph = glyph;
            ValidationIcon.Ink(brushKey);
            ValidationTitle.Text = title;
            ValidationText.Text = val.Summary;
            ValidationBanner.Visibility = Visibility.Visible;
            foreach (var item in val.Results)
            {
                var line = item.Ok
                    ? $"OK: {item.Path} ({item.Name ?? "-"})"
                    : $"FAIL: {item.Path}: {item.Error ?? "invalid"}";
                ValidationItemsPanel.Children.Add(Caption(line));
            }
            ValidationItemsPanel.Visibility = val.Results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            ValidationBanner.Visibility = Visibility.Collapsed;
            ValidationItemsPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderDoctor(DoctorView doctor)
    {
        DoctorLoading.Visibility = doctor.State == ThisPcSectionState.Loading ? Visibility.Visible : Visibility.Collapsed;
        RunDoctorButton.IsEnabled = !IsToolRun && doctor.State != ThisPcSectionState.Loading;
        RunDoctorLabel.Text = doctor.State == ThisPcSectionState.Ready ? "Refresh doctor" : "Run doctor";

        if (doctor.State == ThisPcSectionState.Error)
        {
            DoctorErrorBanner.Style = (Style)Resources["ErrorBannerStyle"];
            DoctorErrorIcon.Glyph = "\uEA39";
            DoctorErrorIcon.Ink("CriticalTextBrush");
            DoctorErrorTitle.Text = "Doctor failed";
            DoctorErrorText.Text = doctor.ErrorMessage ?? "Could not run llmfit doctor.";
            DoctorErrorBanner.Visibility = Visibility.Visible;
            DoctorReportBox.Visibility = Visibility.Collapsed;
            CopyDoctorButton.IsEnabled = false;
            return;
        }

        if (doctor.State == ThisPcSectionState.Cancelled)
        {
            DoctorErrorBanner.Style = (Style)Resources["WarnBannerStyle"];
            DoctorErrorIcon.Glyph = "\uE7BA";
            DoctorErrorIcon.Ink("CautionTextBrush");
            DoctorErrorTitle.Text = "Doctor cancelled";
            DoctorErrorText.Text = doctor.ErrorMessage ?? "Stopped before llmfit finished the doctor report.";
            DoctorErrorBanner.Visibility = Visibility.Visible;
            DoctorReportBox.Visibility = Visibility.Collapsed;
            CopyDoctorButton.IsEnabled = false;
            return;
        }

        DoctorErrorBanner.Visibility = Visibility.Collapsed;

        if (doctor.State == ThisPcSectionState.Ready && !string.IsNullOrWhiteSpace(doctor.Markdown))
        {
            DoctorMarkdownText.Text = doctor.Markdown;
            DoctorReportBox.Visibility = Visibility.Visible;
            CopyDoctorButton.IsEnabled = true;
        }
        else
        {
            DoctorReportBox.Visibility = Visibility.Collapsed;
            CopyDoctorButton.IsEnabled = false;
        }
    }

    // ---- Responsive layout ----

    private void Relayout(double width)
    {
        if (width <= 0 || double.IsNaN(width)) return;

        var tCols = width >= 900 ? 4 : width >= 540 ? 2 : 1;
        if (tCols != _tilesCols && TilesGrid.Children.Count > 0)
        {
            _tilesCols = tCols;
            ArrangeUniformGrid(TilesGrid, tCols);
        }

        var dCols = width >= 820 ? 2 : 1;
        if (dCols != _detailsCols && DetailsGrid.Children.Count > 0)
        {
            _detailsCols = dCols;
            ArrangeUniformGrid(DetailsGrid, dCols);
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

    // ---- UI helpers ----

    private Border BuildPartTile(string glyph, string iconStyleKey, string label, string value, string detail, string automationId)
    {
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(new TextBlock
        {
            Text = value,
            Style = AppStyle("AppBodyTextStyle"),
            FontWeight = FontWeights.SemiBold,
            IsTextSelectionEnabled = true,
        });
        if (detail.Length > 0) body.Children.Add(Caption(detail));
        return BuildPartTileCustom(glyph, iconStyleKey, label, body, automationId);
    }

    private Border BuildPartTileCustom(string glyph, string iconStyleKey, string label, UIElement body, string automationId)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var well = new Border
        {
            Style = (Style)Resources["IconWellStyle"],
            Child = new FontIcon
            {
                Glyph = glyph,
                FontSize = 18,
                Style = (Style)Resources[iconStyleKey],
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(well, 0);

        var right = new StackPanel { Spacing = 4 };
        right.Children.Add(Caption(label));
        right.Children.Add(body);
        Grid.SetColumn(right, 1);

        grid.Children.Add(well);
        grid.Children.Add(right);
        return WrapCard(grid, automationId);
    }

    private UIElement BuildRamBar(double? avail, double? total, string availText, string totalText)
    {
        var bar = new Grid { Height = 8 };
        bar.Children.Add(new Border { Style = (Style)Resources["RamTrackStyle"] });
        if (avail is double a && total is double t && t > 0 && a > 0)
        {
            var frac = Math.Clamp(a / t, 0.0, 1.0);
            var fillGrid = new Grid();
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(frac, GridUnitType.Star) });
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1.0 - frac), GridUnitType.Star) });
            var fill = new Border { Style = (Style)Resources["RamFillStyle"] };
            Grid.SetColumn(fill, 0);
            fillGrid.Children.Add(fill);
            bar.Children.Add(fillGrid);
        }
        AutomationProperties.SetName(bar, $"Available RAM {availText} GB of {totalText} GB total");
        return bar;
    }

    private Border BuildStatusPill(bool ok, string text) => new()
    {
        Style = (Style)Resources[ok ? "StatusOkPillStyle" : "StatusMutedPillStyle"],
        Child = new TextBlock
        {
            Text = text,
            Style = (Style)Resources[ok ? "StatusOkTextStyle" : "StatusMutedTextStyle"],
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private static Grid BuildKvGrid(IReadOnlyList<(string Label, string Value)> rows)
    {
        var g = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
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

    // Shown only: word joiner plus no-break space keeps a number with its unit when the line wraps (a no-break
    // space alone still breaks in a TextBlock). Copied and compared texts (Core view texts, the doctor report)
    // keep their plain spaces.
    private static string WithUnit(string text, string unit) =>
        text == LlmNumber.Missing ? LlmNumber.Missing : text + unit.Replace(" ", "\u2060\u00A0");

    private static string SafeId(string s) =>
        new([.. s.Select(c => char.IsLetterOrDigit(c) ? c : '_')]);

    private static Style AppStyle(string key) => (Style)Application.Current.Resources[key];
}
