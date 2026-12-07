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
    public required IReadOnlyList<GpuGroupView> Gpus { get; init; }
    public required IReadOnlyList<ProviderStatusView> Providers { get; init; }
}

public sealed record GpuGroupView
{
    public required string Name { get; init; }
    public required string Backend { get; init; }
    public required string CountText { get; init; }
    public required string VramGbText { get; init; }
    public required string FreeVramGbText { get; init; }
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
            GpuName = s.HasGpu == false ? "Not detected" : TextOrMissing(s.GpuName),
            GpuCountText = LlmNumber.Show(s.GpuCount),
            GpuVramGbText = LlmNumber.Show(s.GpuVramGb),
            GpuAvailableGbText = LlmNumber.Show(s.GpuAvailableGb),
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
                        : Missing;
                var max = l.MaxGeneration is { } mg && l.MaxWidth is { } mw
                    ? $" (max Gen {mg.Text} x{mw.Text})"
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
            list.Add(new ProviderStatusView
            {
                Name = name,
                Available = p.Available,
                AvailableText = p.Available switch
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
                ServerRunningText = p.ServerRunning switch
                {
                    true => "Running",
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
                State = ThisPcSectionState.Error,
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
            TotalRamGbText = LlmNumber.Show(p.TotalRamGb),
            UnifiedMemoryText = BoolYesNo(p.UnifiedMemory),
            GpuBandwidthGbpsText = LlmNumber.Show(p.GpuMemoryBandwidthGbps),
            DdrBandwidthGbpsText = LlmNumber.Show(p.DdrBandwidthGbps),
            GpuComputeTflopsFp16Text = LlmNumber.Show(p.GpuComputeTflopsFp16),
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
            AddHardwareEntry(hwEntries, p.Hardware, "total_ram_gb", "Total RAM", " GB");
            AddHardwareEntry(hwEntries, p.Hardware, "unified_memory", "Unified memory", "");
            AddHardwareEntry(hwEntries, p.Hardware, "gpu_memory_bandwidth_gbps", "GPU bandwidth", " GB/s");
            AddHardwareEntry(hwEntries, p.Hardware, "ddr_bandwidth_gbps", "DDR bandwidth", " GB/s");
            AddHardwareEntry(hwEntries, p.Hardware, "gpu_compute_tflops_fp16", "GPU fp16 throughput", " TFLOP/s");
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
                foreach (var prop in estEl.EnumerateObject())
                {
                    if (prop.Name == "run_mode_factors" && prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var rm in prop.Value.EnumerateObject())
                        {
                            estEntries.Add(new KeyValueRow($"Run mode factor ({rm.Name})", FormatJsonValue(rm.Value)));
                        }
                    }
                    else
                    {
                        var label = prop.Name == "efficiency" ? "Efficiency" : prop.Name;
                        estEntries.Add(new KeyValueRow(label, FormatJsonValue(prop.Value)));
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
                        RunMode = ReadJsonString(item, "run_mode") is { } rm ? LlmFitTerms.ShowRunMode(rm) : Missing,
                        MeasuredTpsText = ReadJsonNumber(item, "measured_tps") ?? Missing,
                        Source = ReadJsonString(item, "source") ?? Missing,
                    });
                }
            }
        }

        var eff = doc.Effective;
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
            Effective = new HardwareEffectiveView
            {
                TotalRamGbText = LlmNumber.Show(eff?.TotalRamGb),
                UnifiedMemoryText = BoolYesNo(eff?.UnifiedMemory),
                GpuVramGbText = LlmNumber.Show(eff?.GpuVramGb),
                GpuBandwidthGbpsText = LlmNumber.Show(eff?.GpuBandwidthGbps),
                EfficiencyText = LlmNumber.Show(eff?.Efficiency),
            },
        };
    }

    public static HardwareValidationView BuildValidation(
        HardwareValidateDocument? parsed,
        LlmFitResult<HardwareValidateDocument> result)
    {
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
            var ok = doc.Ok == true && items.All(i => i.Ok);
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
        };
    }

    public static DoctorView BuildDoctor(LlmFitResult<DoctorReport> result) => result.Status switch
    {
        LlmFitStatus.Ok when result.Value is not null => new DoctorView
        {
            State = ThisPcSectionState.Ready,
            Markdown = result.Value.Markdown,
        },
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
                    ErrorBody = msg ?? "llmfit's output could not be read: bad JSON.",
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
        catch (JsonException ex)
        {
            return new ThisPcViewState
            {
                Kind = ThisPcStateKind.BadOutput,
                ErrorTitle = "Could not read llmfit output",
                ErrorBody = LlmFitMessages.BadOutput("bad JSON: " + ex.Message.Split('\n')[0]),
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
        string unitSuffix)
    {
        if (!dict.TryGetValue(key, out var val)) return;
        if (val.ValueKind == JsonValueKind.Null)
        {
            target.Add(new KeyValueRow(label, Missing));
            return;
        }
        var formatted = FormatJsonValue(val);
        target.Add(new KeyValueRow(label, formatted == Missing ? Missing : formatted + unitSuffix));
    }

    private static string FormatJsonValue(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => Missing,
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Number => el.GetRawText(),
        JsonValueKind.String => TextOrMissing(el.GetString()),
        _ => el.GetRawText(),
    };

    private static string? ReadJsonString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? TextOrNull(v.GetString()) : null;

    private static string? ReadJsonNumber(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null;

    private static string BoolYesNo(bool? b) => b switch
    {
        true => "Yes",
        false => "No",
        _ => Missing,
    };

    private static string TextOrMissing(string? s) => string.IsNullOrWhiteSpace(s) ? Missing : s.Trim();
    private static string? TextOrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
