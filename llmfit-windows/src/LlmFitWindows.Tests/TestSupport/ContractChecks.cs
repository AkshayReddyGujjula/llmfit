using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>What every page may rely on in each document. Used for the committed fixtures and for live runs of
/// both engines, so the same checks are the compatibility gate.</summary>
public static class ContractChecks
{
    public static void System(SystemDocument d, bool expectProviders = true)
    {
        Assert.NotNull(d.System);
        Specs(d.System!);
        if (expectProviders)
        {
            Assert.NotNull(d.Providers);
            var llama = Assert.Contains("llama.cpp", (IReadOnlyDictionary<string, ProviderStatus>)d.Providers!);
            Assert.NotNull(llama.Available);
        }
    }

    public static void Specs(SystemSpecs s)
    {
        Assert.False(string.IsNullOrWhiteSpace(s.CpuName));
        Assert.NotNull(s.CpuCores);
        Assert.NotNull(s.CpuCores!.Value.AsLong);
        Assert.NotNull(s.TotalRamGb);
        Assert.NotNull(s.AvailableRamGb);
        Assert.NotNull(s.HasGpu);
        Assert.NotNull(s.UnifiedMemory);
        Assert.False(string.IsNullOrWhiteSpace(s.Backend));
        Assert.NotNull(s.Gpus);
        foreach (var g in s.Gpus!)
        {
            Assert.False(string.IsNullOrWhiteSpace(g.Name));
            Assert.NotNull(g.Count);
            Assert.NotNull(g.PcieLinks);
        }
    }

    public static void Fit(FitDocument d, int? maxModels = null)
    {
        Assert.NotNull(d.System);
        Specs(d.System!);
        Assert.NotNull(d.Models);
        if (maxModels is int max) Assert.True(d.Models!.Count <= max, $"{d.Models!.Count} models, limit {max}");
        foreach (var m in d.Models!) Model(m);
    }

    public static void Model(FitModel m)
    {
        Assert.False(string.IsNullOrWhiteSpace(m.Name));
        Assert.True(m.Fit is not null, $"{m.Name}: unknown fit_level \"{m.FitLevel}\"");
        Assert.True(m.Mode is not null, $"{m.Name}: unknown run_mode \"{m.RunMode}\"");
        Assert.True(m.RuntimeKind is not null, $"{m.Name}: unknown runtime \"{m.Runtime}\"");
        Assert.NotNull(m.Score);
        Assert.NotNull(m.EstimatedTps);
        Assert.NotNull(m.MemoryRequiredGb);
        Assert.NotNull(m.MemoryAvailableGb);
        Assert.NotNull(m.UtilizationPct);
        Assert.NotNull(m.DiskSizeGb);
        Assert.NotNull(m.ScoreComponents);
        Assert.NotNull(m.ScoreComponents!.Quality);
        Assert.NotNull(m.ScoreComponents.Speed);
        Assert.NotNull(m.ScoreComponents.Fit);
        Assert.NotNull(m.ScoreComponents.Context);
        Assert.NotNull(m.EstimateBasis?.Method);
        Assert.NotNull(m.Notes);
        Assert.NotNull(m.Capabilities);
        Assert.NotNull(m.CapabilityIds);
        Assert.NotNull(m.Runnable);
        Assert.NotNull(m.Installed);
        Assert.False(string.IsNullOrWhiteSpace(m.EstimateConfidence));
        foreach (var c in m.Capabilities!) Assert.NotNull(LlmFitTerms.CapabilityCode(c));
    }

    public static void Catalog(IReadOnlyList<CatalogModel> rows)
    {
        foreach (var r in rows)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Name));
            Assert.False(string.IsNullOrWhiteSpace(r.Provider));
            Assert.False(string.IsNullOrWhiteSpace(r.ParameterCount));
            Assert.NotNull(r.ContextLength);
            Assert.NotNull(r.MinRamGb);
            Assert.NotNull(r.IsMoe);
            Assert.NotNull(r.GgufSources);
            Assert.NotNull(r.Capabilities);
        }
    }

    public static void HardwareList(HardwareListDocument d)
    {
        Assert.NotNull(d.Profiles);
        Assert.NotNull(d.Errors);
        Assert.NotEmpty(d.Profiles!);
        foreach (var p in d.Profiles!)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.False(string.IsNullOrWhiteSpace(p.Origin));
            Assert.NotNull(p.TotalRamGb);
        }
    }

    public static void HardwareShow(HardwareShowDocument d)
    {
        Assert.NotNull(d.Profile);
        Assert.False(string.IsNullOrWhiteSpace(d.Profile!.Name));
        Assert.NotNull(d.Profile.Hardware);
        Assert.NotNull(d.Effective);
        Assert.NotNull(d.Effective!.TotalRamGb);
        Assert.NotNull(d.CalibrationApplied);
    }

    public static void HardwarePath(HardwarePathDocument d)
    {
        Assert.False(string.IsNullOrWhiteSpace(d.Path));
        Assert.NotNull(d.Exists);
    }

    public static void Doctor(DoctorReport r) => Assert.StartsWith("# llmfit doctor report", r.Markdown);
}
