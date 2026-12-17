using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.ThisPc;

/// <summary>Top-level state of the This PC page (driven by <c>llmfit system</c>).</summary>
public enum ThisPcStateKind
{
    Loading,
    Ready,
    EngineMissing,
    EngineCrashed,
    BadOutput,
    Timeout,
    Cancelled,
    Error,
}

/// <summary>State of a secondary section on This PC (hardware profiles, selected profile, doctor report).</summary>
public enum ThisPcSectionState
{
    NotLoaded,
    Loading,
    Ready,
    Cancelled,
    Error,
}

public sealed record KeyValueRow(string Label, string Value);

/// <summary>Immutable view state for the This PC page. Every value comes directly from llmfit.</summary>
public sealed record ThisPcViewState
{
    public required ThisPcStateKind Kind { get; init; }
    public string ErrorTitle { get; init; } = "";
    public string ErrorBody { get; init; } = "";
    public string? ErrorDetail { get; init; }
    public ThisPcSystemView? System { get; init; }
    public HardwareProfilesView Profiles { get; init; } = HardwareProfilesView.Empty;
    public DoctorView Doctor { get; init; } = DoctorView.NotLoaded;

    public bool HasSystem => Kind == ThisPcStateKind.Ready && System is not null;
}

public sealed record ThisPcSystemView
{
    public required string CpuName { get; init; }
    public required string CpuCoresText { get; init; }
    public required string TotalRamGbText { get; init; }
    public double? TotalRamGbValue { get; init; }
    public required string AvailableRamGbText { get; init; }
    public double? AvailableRamGbValue { get; init; }
    public required string Backend { get; init; }
    public required bool? HasGpu { get; init; }
    public required bool? UnifiedMemory { get; init; }
    public required string UnifiedMemoryText { get; init; }
    public required string GpuName { get; init; }
    public required string GpuCountText { get; init; }
    public required string GpuVramGbText { get; init; }
    public required string GpuAvailableGbText { get; init; }

    /// <summary>llmfit's own GPU line for the primary group (llmfit-system text and TUI system bar wording), so a
    /// per-card figure never reads as a pool: "name x2 (24.00 GB VRAM each = 48 GB total, CUDA)".</summary>
    public required string GpuSummary { get; init; }

    /// <summary>llmfit's TUI system bar GPU text: <see cref="GpuSummary"/> plus llmfit's " +N more" when the machine
    /// has further GPU groups (llmfit-tui/src/tui_ui.rs, draw_system_bar: "{primary_str} +{extra} more").</summary>
    public required string GpuBarSummary { get; init; }

    public required IReadOnlyList<GpuGroupView> Gpus { get; init; }
    public required IReadOnlyList<ProviderStatusView> Providers { get; init; }
}

public sealed record GpuGroupView
{
    public required string Name { get; init; }
    public required string Backend { get; init; }
    public required string CountText { get; init; }
    public required string VramGbText { get; init; }
    /// <summary>Graphics built into the processor have no memory of their own: the number is a share of the PC's memory.</summary>
    public string VramLabel => UnifiedMemory == true ? "Shared memory" : "VRAM (per card)";
    public required string FreeVramGbText { get; init; }
    /// <summary>How many cards this group has, when llmfit gave a whole number.</summary>
    public long? CountValue { get; init; }
    /// <summary>llmfit sums free VRAM over every card in the group, so above one card the label says so.</summary>
    public string FreeVramLabel => CountValue > 1 ? "Free VRAM (all cards)" : "Free VRAM";
    public required bool? UnifiedMemory { get; init; }
    public required string UnifiedMemoryText { get; init; }
    public required string MemoryBandwidthGbpsText { get; init; }
    public required IReadOnlyList<string> PcieLinks { get; init; }
}

public sealed record ProviderStatusView
{
    public required string Name { get; init; }
    public required bool? Available { get; init; }
    public required string AvailableText { get; init; }
    public required string BinaryStyle { get; init; }
    public required string DetectionHint { get; init; }
    public required string LlamaCliPath { get; init; }
    public required string LlamaServerPath { get; init; }
    public required bool? ServerRunning { get; init; }
    public required string ServerRunningText { get; init; }
}

public sealed record HardwareProfilesView
{
    public static readonly HardwareProfilesView Empty = new()
    {
        State = ThisPcSectionState.NotLoaded,
        Profiles = [],
        LoadErrors = [],
    };

    public required ThisPcSectionState State { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ProfilesPath { get; init; }
    public bool? ProfilesPathExists { get; init; }
    public string? EnvProfilesPath { get; init; }
    public required IReadOnlyList<HardwareProfileRowView> Profiles { get; init; }
    public required IReadOnlyList<HardwareProfileErrorView> LoadErrors { get; init; }
    public string? SelectedProfileName { get; init; }
    public ThisPcSectionState SelectedProfileState { get; init; } = ThisPcSectionState.NotLoaded;
    public HardwareProfileDetailView? SelectedProfile { get; init; }
    public string? SelectedProfileError { get; init; }
    public HardwareValidationView? Validation { get; init; }
}

public sealed record HardwareProfileRowView
{
    public required string Name { get; init; }
    public required string Origin { get; init; }
    public required string TotalRamGbText { get; init; }
    public required string UnifiedMemoryText { get; init; }
    public required string GpuBandwidthGbpsText { get; init; }
    public required string DdrBandwidthGbpsText { get; init; }
    public required string GpuComputeTflopsFp16Text { get; init; }
    public required string CalibrationEntriesText { get; init; }
}

public sealed record HardwareProfileErrorView(string Path, string Error);

public sealed record HardwareProfileDetailView
{
    public required string Name { get; init; }
    public required string Origin { get; init; }
    public required string SchemaVersionText { get; init; }
    public string? Description { get; init; }
    public string? MatchGpuContains { get; init; }
    public required bool? CalibrationApplied { get; init; }
    public required IReadOnlyList<KeyValueRow> HardwareEntries { get; init; }
    public required IReadOnlyList<KeyValueRow> EstimationEntries { get; init; }
    public required IReadOnlyList<CalibrationEntryView> CalibrationEntries { get; init; }
    public required HardwareEffectiveView Effective { get; init; }

    /// <summary>llmfit's note under "On this machine" when the profile is not unified memory:
    /// "Note: profiles carry no VRAM figure, so VRAM stays as detected here." (llmfit-tui/src/main.rs,
    /// run_hardware: <c>if !hw.unified_memory</c>). Null when llmfit prints no note.</summary>
    public string? EffectiveNote { get; init; }
}

public sealed record CalibrationEntryView
{
    public required string Model { get; init; }
    public required string Quant { get; init; }
    public required string RunMode { get; init; }
    public required string MeasuredTpsText { get; init; }
    public required string Source { get; init; }
}

public sealed record HardwareEffectiveView
{
    public required string TotalRamGbText { get; init; }
    public required string UnifiedMemoryText { get; init; }
    public required string GpuVramGbText { get; init; }
    public required string GpuBandwidthGbpsText { get; init; }
    public required string EfficiencyText { get; init; }
}

public sealed record HardwareValidationView
{
    public required bool Ok { get; init; }
    public required string Summary { get; init; }
    public required IReadOnlyList<HardwareValidateItemView> Results { get; init; }
    public ThisPcSectionState State { get; init; } = ThisPcSectionState.Ready;
}

public sealed record HardwareValidateItemView
{
    public required string Path { get; init; }
    public required bool Ok { get; init; }
    public string? Name { get; init; }
    public string? Error { get; init; }
}

public sealed record DoctorView
{
    public static readonly DoctorView NotLoaded = new() { State = ThisPcSectionState.NotLoaded };
    public static readonly DoctorView Cancelled = new()
    {
        State = ThisPcSectionState.Cancelled,
        ErrorMessage = "Stopped before llmfit finished the doctor report.",
    };

    /// <summary>The line above the report. llmfit's report asks for a post on llmfit's own GitHub, but a problem with this
    /// app belongs to the people who make the app.</summary>
    public const string EmailHint = "Something looks wrong? Choose Copy report and email the report to " + ProductInfo.SupportEmail
        + ". llmfit's report asks for a post on GitHub. That is meant for users of the llmfit program itself, so please do not post it there.";

    /// <summary>What Copy report copies: the app's version, Windows and processor lines, where to send it, then
    /// llmfit's report unchanged.</summary>
    public static string EmailText(string markdown, string appVersion, DoctorReportInfo? system = null)
    {
        var info = system ?? DoctorReportInfo.Capture();
        return $"{ProductInfo.ProductName} {appVersion}\n{info.WindowsLine}\n{info.ProcessorLine}\n"
            + $"Email this report to {ProductInfo.SupportEmail}\n"
            + "Please do not post it on the llmfit project.\nRead it before you send it.\n\n" + markdown;
    }

    public required ThisPcSectionState State { get; init; }
    public string? Markdown { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>Wire document for <c>llmfit hardware validate &lt;path&gt; --json</c> (not yet in Core\Wire).</summary>
public sealed record HardwareValidateDocument
{
    [JsonPropertyName("ok")] public bool? Ok { get; init; }
    [JsonPropertyName("results")] public IReadOnlyList<HardwareValidateEntry>? Results { get; init; }
}

public sealed record HardwareValidateEntry
{
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("ok")] public bool? Ok { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
}

/// <summary>Pure builders for the This PC view state.</summary>
public static class ThisPcViewStateBuilder
{
    private const string Missing = LlmNumber.Missing;

    /// <summary>The run-mode factor keys llmfit prints, in its own order (main.rs, run_hardware).</summary>
    private static readonly string[] RunModeFactorKeys =
        ["gpu", "tensor_parallel", "moe_offload", "cpu_offload", "cpu_only"];

    public static ThisPcViewState Loading() => new()
    {
        Kind = ThisPcStateKind.Loading,
    };

    public static ThisPcViewState FromSystemResult(
        LlmFitResult<SystemDocument> result,
        HardwareProfilesView? profiles = null,
        DoctorView? doctor = null)
    {
        var prof = profiles ?? HardwareProfilesView.Empty;
        var docView = doctor ?? DoctorView.NotLoaded;

        switch (result.Status)
        {
            case LlmFitStatus.Ok:
                if (result.Value?.System is null)
                {
                    return new ThisPcViewState
                    {
                        Kind = ThisPcStateKind.BadOutput,
                        ErrorTitle = "Could not read llmfit output",
                        ErrorBody = LlmFitMessages.BadOutput("there is no \"system\" object"),
                    };
                }
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.Ready,
                    System = BuildSystem(result.Value),
                    Profiles = prof,
                    Doctor = docView,
                };

            case LlmFitStatus.EngineMissing:
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.EngineMissing,
                    ErrorTitle = "llmfit engine not found",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.BadOutput:
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.BadOutput,
                    ErrorTitle = "Could not read llmfit output",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.Timeout:
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.Timeout,
                    ErrorTitle = "llmfit timed out",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.Cancelled:
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.Cancelled,
                    ErrorTitle = "Cancelled",
                    ErrorBody = "Stopped before llmfit finished reading this PC's hardware.",
                };

            case LlmFitStatus.StartFailed:
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.EngineCrashed,
                    ErrorTitle = "llmfit could not start",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.Failed:
            default:
                if (result.ExitCode == 101)
                {
                    return new ThisPcViewState
                    {
                        Kind = ThisPcStateKind.EngineCrashed,
                        ErrorTitle = "llmfit stopped unexpectedly",
                        ErrorBody = result.Message,
                        ErrorDetail = string.IsNullOrWhiteSpace(result.Stderr) ? null : result.Stderr.Trim(),
                    };
                }
                return new ThisPcViewState
                {
                    Kind = ThisPcStateKind.Error,
                    ErrorTitle = "Could not detect hardware",
                    ErrorBody = result.Message,
                    ErrorDetail = string.IsNullOrWhiteSpace(result.Stderr) ? null : result.Stderr.Trim(),
                };
        }
    }

    public static ThisPcSystemView BuildSystem(SystemDocument doc)
    {
        var s = doc.System ?? new SystemSpecs();
        var gpus = (s.Gpus ?? []).Select(BuildGpuGroup).ToList();
        var providers = BuildProviders(doc.Providers);
        var primary = s.Gpus is { Count: > 0 } list ? list[0] : null;
        var gpuSummary = LlmSystemText.GpuSummary(
            primary?.Name ?? s.GpuName,
            primary?.VramGb ?? s.GpuVramGb,
            primary?.Count ?? s.GpuCount,
            primary?.Backend ?? s.Backend,
            primary?.UnifiedMemory ?? s.UnifiedMemory,
            s.GpuAvailableGb,
            primary?.FreeVramGb);
        var extraGroups = gpus.Count > 1 ? gpus.Count - 1 : 0;

        return new ThisPcSystemView
        {
            CpuName = TextOrMissing(s.CpuName),
            CpuCoresText = LlmNumber.Show(s.CpuCores),
            TotalRamGbText = LlmNumber.Show(s.TotalRamGb),
            TotalRamGbValue = s.TotalRamGb?.Value,
            AvailableRamGbText = LlmNumber.Show(s.AvailableRamGb),
            AvailableRamGbValue = s.AvailableRamGb?.Value,
            Backend = TextOrMissing(s.Backend),
            HasGpu = s.HasGpu,
            UnifiedMemory = s.UnifiedMemory,
            UnifiedMemoryText = BoolYesNo(s.UnifiedMemory),
            GpuName = s.HasGpu == false ? ThisPcLine.NoGraphics : TextOrMissing(s.GpuName),
            GpuCountText = LlmNumber.Show(s.GpuCount),
            GpuVramGbText = LlmNumber.Show(s.GpuVramGb),
            GpuAvailableGbText = LlmNumber.Show(s.GpuAvailableGb),
            GpuSummary = gpuSummary,
            GpuBarSummary = extraGroups > 0 ? gpuSummary + $" +{extraGroups} more" : gpuSummary,
            Gpus = gpus,
            Providers = providers,
        };
    }

    private static GpuGroupView BuildGpuGroup(GpuGroup g)
    {
        var links = new List<string>();
        if (g.PcieLinks is { Count: > 0 })
        {
            foreach (var l in g.PcieLinks)
            {
                var idx = l.Index is { } i ? $"#{i.Text}: " : "";
                var cur = l.Generation is { } gen && l.Width is { } w
                    ? $"Gen {gen.Text} x{w.Text}"
                    : l.Generation is { } genOnly
                        ? $"Gen {genOnly.Text}"
                        : l.Width is { } wOnly
                            ? $"x{wOnly.Text}"
                            : Missing;
                var max = l.MaxGeneration is { } mg && l.MaxWidth is { } mw
                    ? $" (max Gen {mg.Text} x{mw.Text})"
                    : l.MaxGeneration is { } mgOnly
                        ? $" (max Gen {mgOnly.Text})"
                        : l.MaxWidth is { } mwOnly
                            ? $" (max x{mwOnly.Text})"
                            : "";
                links.Add($"{idx}{cur}{max}");
            }
        }

        return new GpuGroupView
        {
            Name = TextOrMissing(g.Name),
            Backend = TextOrMissing(g.Backend),
            CountText = LlmNumber.Show(g.Count),
            VramGbText = LlmNumber.Show(g.VramGb),
            FreeVramGbText = LlmNumber.Show(g.FreeVramGb),
            CountValue = g.Count?.AsLong,
            UnifiedMemory = g.UnifiedMemory,
            UnifiedMemoryText = BoolYesNo(g.UnifiedMemory),
            MemoryBandwidthGbpsText = LlmNumber.Show(g.MemoryBandwidthGbps),
            PcieLinks = links,
        };
    }

    private static IReadOnlyList<ProviderStatusView> BuildProviders(IReadOnlyDictionary<string, ProviderStatus>? providers)
    {
        if (providers is not { Count: > 0 }) return [];
        var list = new List<ProviderStatusView>(providers.Count);
        foreach (var (name, p) in providers.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (p is null) continue;
            // No llama.cpp program found, but something answers on its port: llmfit calls that available and
            // running, which would claim a llama.cpp server. Say only what is known, in exactly this case.
            var answersOnly = p.ServerRunning == true
                && string.IsNullOrWhiteSpace(p.LlamaCliPath) && string.IsNullOrWhiteSpace(p.LlamaServerPath);
            list.Add(new ProviderStatusView
            {
                Name = name,
                Available = p.Available,
                AvailableText = answersOnly ? "Program not found" : p.Available switch
                {
                    true => "Available",
                    false => "Not detected",
                    _ => Missing,
                },
                BinaryStyle = TextOrMissing(p.BinaryStyle),
                DetectionHint = TextOrMissing(p.DetectionHint),
                LlamaCliPath = TextOrMissing(p.LlamaCliPath),
                LlamaServerPath = TextOrMissing(p.LlamaServerPath),
                ServerRunning = p.ServerRunning,
                ServerRunningText = answersOnly ? "Something answers on its port" : p.ServerRunning switch
                {
                    true => "Running",
                    false when !string.IsNullOrWhiteSpace(p.LlamaCliPath) || !string.IsNullOrWhiteSpace(p.LlamaServerPath)
                        => "Not checked by llmfit",
                    false => "Not running",
                    _ => Missing,
                },
            });
        }
        return list;
    }

    public static HardwareProfilesView BuildProfiles(
        LlmFitResult<HardwareListDocument> listResult,
        LlmFitResult<HardwarePathDocument>? pathResult = null,
        string? envProfilesPath = null)
    {
        var path = pathResult is { IsOk: true } ? TextOrNull(pathResult.Value?.Path) : null;
        var exists = pathResult is { IsOk: true } ? pathResult.Value?.Exists : null;
        var env = TextOrNull(envProfilesPath);

        if (!listResult.IsOk || listResult.Value is null)
        {
            return new HardwareProfilesView
            {
                State = listResult.Status == LlmFitStatus.Cancelled ? ThisPcSectionState.Cancelled : ThisPcSectionState.Error,
                ErrorMessage = listResult.Message,
                ProfilesPath = path,
                ProfilesPathExists = exists,
                EnvProfilesPath = env,
                Profiles = [],
                LoadErrors = [],
            };
        }

        return BuildProfilesFromDocuments(listResult.Value, path, exists, env);
    }

    public static HardwareProfilesView BuildProfilesFromDocuments(
        HardwareListDocument listDoc,
        string? profilesPath,
        bool? profilesPathExists,
        string? envProfilesPath = null,
        HardwareShowDocument? selectedShow = null,
        HardwareValidationView? validation = null)
    {
        var rows = (listDoc.Profiles ?? []).Select(p => new HardwareProfileRowView
        {
            Name = TextOrMissing(p.Name),
            Origin = TextOrMissing(p.Origin),
            // llmfit hardware list prints RAM as whole GB and GPU bandwidth with no decimals
            // (main.rs format_gb, "{b:.0} GB/s"); show the same rounding, not the JSON token.
            TotalRamGbText = LlmNumberText.Fixed(p.TotalRamGb, 0),
            UnifiedMemoryText = BoolYesNo(p.UnifiedMemory),
            GpuBandwidthGbpsText = LlmNumberText.Fixed(p.GpuMemoryBandwidthGbps, 0),
            DdrBandwidthGbpsText = LlmNumberText.Fixed(p.DdrBandwidthGbps, 0),
            GpuComputeTflopsFp16Text = LlmNumberText.Fixed(p.GpuComputeTflopsFp16, 1),
            CalibrationEntriesText = LlmNumber.Show(p.CalibrationEntries),
        }).ToList();

        var errors = (listDoc.Errors ?? [])
            .Select(e => new HardwareProfileErrorView(TextOrMissing(e.Path), TextOrMissing(e.Error)))
            .ToList();

        var detail = selectedShow is null ? null : BuildProfileDetailFromDocument(selectedShow);

        return new HardwareProfilesView
        {
            State = ThisPcSectionState.Ready,
            ProfilesPath = TextOrNull(profilesPath),
            ProfilesPathExists = profilesPathExists,
            EnvProfilesPath = TextOrNull(envProfilesPath),
            Profiles = rows,
            LoadErrors = errors,
            SelectedProfileName = detail?.Name,
            SelectedProfileState = detail is null ? ThisPcSectionState.NotLoaded : ThisPcSectionState.Ready,
            SelectedProfile = detail,
            Validation = validation,
        };
    }

    public static HardwareProfileDetailView BuildProfileDetailFromDocument(HardwareShowDocument doc)
    {
        var p = doc.Profile ?? new HardwareProfile();
        string? matchGpu = null;
        if (p.Match is not null && p.Match.TryGetValue("gpu_name_contains", out var mEl) && mEl.ValueKind == JsonValueKind.String)
        {
            matchGpu = TextOrNull(mEl.GetString());
        }

        var hwEntries = new List<KeyValueRow>();
        if (p.Hardware is not null)
        {
            // llmfit hardware show prints these with main.rs's own formats: RAM {:.2}, GPU and DDR bandwidth {:.0},
            // fp16 throughput {:.1}, and its own "not set" sentence for a value the profile leaves out.
            AddHardwareEntry(hwEntries, p.Hardware, "total_ram_gb", "Total RAM", " GB", 2);
            AddHardwareEntry(hwEntries, p.Hardware, "unified_memory", "Unified memory", "");
            AddHardwareEntry(hwEntries, p.Hardware, "gpu_memory_bandwidth_gbps", "GPU bandwidth", " GB/s", 0,
                "not set (detected GPU is used)");
            AddHardwareEntry(hwEntries, p.Hardware, "ddr_bandwidth_gbps", "DDR bandwidth", " GB/s", 0,
                "not set (measured or 50 GB/s fallback)");
            AddHardwareEntry(hwEntries, p.Hardware, "gpu_compute_tflops_fp16", "GPU fp16 throughput", " TFLOP/s", 1,
                "not set (prefill and TTFT report null)");
            foreach (var (key, val) in p.Hardware)
            {
                if (key is "total_ram_gb" or "unified_memory" or "gpu_memory_bandwidth_gbps" or "ddr_bandwidth_gbps" or "gpu_compute_tflops_fp16")
                    continue;
                hwEntries.Add(new KeyValueRow(key, FormatJsonValue(val)));
            }
        }

        var estEntries = new List<KeyValueRow>();
        var calEntries = new List<CalibrationEntryView>();
        if (p.Other is not null)
        {
            if (p.Other.TryGetValue("estimation", out var estEl) && estEl.ValueKind == JsonValueKind.Object)
            {
                if (estEl.TryGetProperty("efficiency", out var efficiency))
                {
                    estEntries.Add(new KeyValueRow("Bandwidth efficiency", FormatJsonValue(efficiency, 2)));
                }
                if (estEl.TryGetProperty("run_mode_factors", out var factors) && factors.ValueKind == JsonValueKind.Object)
                {
                    // llmfit's own order and wording for the five factors it prints: "Run mode gpu x1.00"
                    // (main.rs, run_hardware: Run mode {label:<16} x{value:.2}).
                    foreach (var key in RunModeFactorKeys)
                    {
                        if (factors.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number)
                        {
                            estEntries.Add(new KeyValueRow($"Run mode {key}", "x" + FormatJsonValue(value, 2)));
                        }
                    }
                }
            }

            if (p.Other.TryGetValue("calibration", out var calEl) && calEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in calEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    calEntries.Add(new CalibrationEntryView
                    {
                        Model = ReadJsonString(item, "model") ?? Missing,
                        Quant = ReadJsonString(item, "quant") ?? Missing,
                        // llmfit's text prints the profile's own run_mode string, not the display label.
                        RunMode = ReadJsonString(item, "run_mode") ?? Missing,
                        MeasuredTpsText = item.TryGetProperty("measured_tps", out var tps) ? FormatJsonValue(tps, 1) : Missing,
                        Source = ReadJsonString(item, "source") ?? Missing,
                    });
                }
            }
        }

        var eff = doc.Effective;
        var notUnified = p.Hardware is not null
                         && p.Hardware.TryGetValue("unified_memory", out var unifiedEl)
                         && unifiedEl.ValueKind == JsonValueKind.False;
        return new HardwareProfileDetailView
        {
            Name = TextOrMissing(p.Name),
            Origin = TextOrMissing(doc.Origin),
            SchemaVersionText = LlmNumber.Show(p.SchemaVersion),
            Description = TextOrNull(p.Description),
            MatchGpuContains = matchGpu,
            CalibrationApplied = doc.CalibrationApplied,
            HardwareEntries = hwEntries,
            EstimationEntries = estEntries,
            CalibrationEntries = calEntries,
            EffectiveNote = notUnified ? "Note: profiles carry no VRAM figure, so VRAM stays as detected here." : null,
            Effective = new HardwareEffectiveView
            {
                TotalRamGbText = LlmNumberText.Fixed(eff?.TotalRamGb, 2),
                UnifiedMemoryText = BoolYesNo(eff?.UnifiedMemory),
                GpuVramGbText = LlmNumberText.Fixed(eff?.GpuVramGb, 2),
                GpuBandwidthGbpsText = LlmNumberText.Fixed(eff?.GpuBandwidthGbps, 0),
                EfficiencyText = LlmNumberText.Fixed(eff?.Efficiency, 2),
            },
        };
    }

    public static HardwareValidationView BuildValidation(
        HardwareValidateDocument? parsed,
        LlmFitResult<HardwareValidateDocument> result)
    {
        if (result.Status == LlmFitStatus.Cancelled)
        {
            return new HardwareValidationView
            {
                Ok = false,
                Summary = "Stopped before llmfit finished validating this file.",
                Results = [],
                State = ThisPcSectionState.Cancelled,
            };
        }

        var doc = result.IsOk ? result.Value : parsed;
        if (doc?.Results is { Count: > 0 } entries)
        {
            var items = entries.Select(e => new HardwareValidateItemView
            {
                Path = TextOrMissing(e.Path),
                Ok = e.Ok == true,
                Name = TextOrNull(e.Name),
                Error = TextOrNull(e.Error),
            }).ToList();
            var ok = doc.Ok == true;
            var summary = ok
                ? $"Valid ({items.Count} file{(items.Count == 1 ? "" : "s")} passed)"
                : !string.IsNullOrWhiteSpace(result.EngineError)
                    ? result.EngineError!
                    : $"{items.Count(i => !i.Ok)} of {items.Count} file(s) failed validation";
            return new HardwareValidationView
            {
                Ok = ok,
                Summary = summary,
                Results = items,
            };
        }

        return new HardwareValidationView
        {
            Ok = false,
            Summary = result.Message,
            Results = [],
            State = ThisPcSectionState.Error,
        };
    }

    public static DoctorView BuildDoctor(LlmFitResult<DoctorReport> result) => result.Status switch
    {
        LlmFitStatus.Ok when result.Value is not null => new DoctorView
        {
            State = ThisPcSectionState.Ready,
            Markdown = result.Value.Markdown,
        },
        LlmFitStatus.Cancelled => DoctorView.Cancelled,
        _ => new DoctorView
        {
            State = ThisPcSectionState.Error,
            ErrorMessage = result.Message,
        },
    };

    /// <summary>Builds a view state from a UI walk state file's <c>data</c> object (never runs llmfit).</summary>
    public static ThisPcViewState FromStateData(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } obj)
        {
            // Shell stub state file (no data): render a clean empty state without running llmfit.
            return new ThisPcViewState
            {
                Kind = ThisPcStateKind.Error,
                ErrorTitle = "System details unavailable",
                ErrorBody = "No fixture data was provided for this preview state.",
            };
        }

        if (obj.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String)
        {
            var msg = obj.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String
                ? msgEl.GetString()
                : null;
            var detail = obj.TryGetProperty("detail", out var detEl) && detEl.ValueKind == JsonValueKind.String
                ? detEl.GetString()
                : null;
            return stateEl.GetString()?.ToLowerInvariant() switch
            {
                "loading" => Loading(),
                "engine-missing" => new ThisPcViewState
                {
                    Kind = ThisPcStateKind.EngineMissing,
                    ErrorTitle = "llmfit engine not found",
                    ErrorBody = msg ?? "The llmfit engine was not found.",
                },
                "engine-crashed" => new ThisPcViewState
                {
                    Kind = ThisPcStateKind.EngineCrashed,
                    ErrorTitle = "llmfit stopped unexpectedly",
                    ErrorBody = msg ?? "llmfit stopped unexpectedly (exit code 101).",
                    ErrorDetail = detail,
                },
                "bad-json" => new ThisPcViewState
                {
                    Kind = ThisPcStateKind.BadOutput,
                    ErrorTitle = "Could not read llmfit output",
                    ErrorBody = msg ?? LlmFitMessages.BadJson,
                },
                _ => new ThisPcViewState
                {
                    Kind = ThisPcStateKind.Error,
                    ErrorTitle = "Could not detect hardware",
                    ErrorBody = msg ?? "llmfit reported an error.",
                    ErrorDetail = detail,
                },
            };
        }

        if (!obj.TryGetProperty("system", out var sysEl) || sysEl.ValueKind != JsonValueKind.Object)
        {
            return new ThisPcViewState
            {
                Kind = ThisPcStateKind.BadOutput,
                ErrorTitle = "Could not read llmfit output",
                ErrorBody = LlmFitMessages.BadOutput("there is no \"system\" object"),
            };
        }

        SystemDocument? sysDoc;
        try
        {
            sysDoc = JsonSerializer.Deserialize<SystemDocument>(sysEl.GetRawText(), LlmFitParsers.Options);
        }
        catch (JsonException)
        {
            return new ThisPcViewState
            {
                Kind = ThisPcStateKind.BadOutput,
                ErrorTitle = "Could not read llmfit output",
                ErrorBody = LlmFitMessages.BadJson,
            };
        }

        if (sysDoc?.System is null)
        {
            return new ThisPcViewState
            {
                Kind = ThisPcStateKind.BadOutput,
                ErrorTitle = "Could not read llmfit output",
                ErrorBody = LlmFitMessages.BadOutput("there is no \"system\" object"),
            };
        }

        var profiles = HardwareProfilesView.Empty;
        if (obj.TryGetProperty("hardwareList", out var listEl) && listEl.ValueKind == JsonValueKind.Object)
        {
            var listDoc = JsonSerializer.Deserialize<HardwareListDocument>(listEl.GetRawText(), LlmFitParsers.Options);
            HardwarePathDocument? pathDoc = null;
            if (obj.TryGetProperty("hardwarePath", out var pathEl) && pathEl.ValueKind == JsonValueKind.Object)
            {
                pathDoc = JsonSerializer.Deserialize<HardwarePathDocument>(pathEl.GetRawText(), LlmFitParsers.Options);
            }
            HardwareShowDocument? showDoc = null;
            if (obj.TryGetProperty("hardwareShow", out var showEl) && showEl.ValueKind == JsonValueKind.Object)
            {
                showDoc = JsonSerializer.Deserialize<HardwareShowDocument>(showEl.GetRawText(), LlmFitParsers.Options);
            }
            string? envPath = obj.TryGetProperty("envHardwareProfiles", out var envEl) && envEl.ValueKind == JsonValueKind.String
                ? envEl.GetString()
                : null;
            if (listDoc is not null)
            {
                profiles = BuildProfilesFromDocuments(listDoc, pathDoc?.Path, pathDoc?.Exists, envPath, showDoc);
            }
        }

        var doctor = DoctorView.NotLoaded;
        if (obj.TryGetProperty("doctor", out var docEl) && docEl.ValueKind == JsonValueKind.String)
        {
            doctor = new DoctorView
            {
                State = ThisPcSectionState.Ready,
                Markdown = docEl.GetString(),
            };
        }

        return new ThisPcViewState
        {
            Kind = ThisPcStateKind.Ready,
            System = BuildSystem(sysDoc),
            Profiles = profiles,
            Doctor = doctor,
        };
    }

    private static void AddHardwareEntry(
        List<KeyValueRow> target,
        IReadOnlyDictionary<string, JsonElement> dict,
        string key,
        string label,
        string unitSuffix,
        int decimals = -1,
        string? notSetText = null)
    {
        if (!dict.TryGetValue(key, out var val) || val.ValueKind == JsonValueKind.Null)
        {
            if (notSetText is not null)
            {
                target.Add(new KeyValueRow(label, notSetText));
            }
            else if (dict.ContainsKey(key))
            {
                target.Add(new KeyValueRow(label, Missing));
            }
            return;
        }
        if (decimals >= 0 && val.ValueKind != JsonValueKind.Number
            || label == "Unified memory" && val.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            target.Add(new KeyValueRow(label, Missing));
            return;
        }
        var formatted = FormatJsonValue(val, decimals);
        target.Add(new KeyValueRow(label, formatted == Missing ? Missing : formatted + unitSuffix));
    }

    private static string FormatJsonValue(JsonElement el, int decimals = -1) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => Missing,
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Number => decimals >= 0 ? LlmNumberText.Fixed(el.GetDouble(), decimals) : el.GetRawText(),
        JsonValueKind.String => TextOrMissing(el.GetString()),
        _ => el.GetRawText(),
    };

    private static string? ReadJsonString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? TextOrNull(v.GetString()) : null;

    private static string BoolYesNo(bool? b) => b switch
    {
        true => "Yes",
        false => "No",
        _ => Missing,
    };

    private static string TextOrMissing(string? s) => string.IsNullOrWhiteSpace(s) ? Missing : s.Trim();
    private static string? TextOrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
