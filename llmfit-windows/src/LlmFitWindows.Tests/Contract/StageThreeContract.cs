using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>Contract checks for diff, plan, concurrency, storage and hf-search.</summary>
internal static class StageThreeContract
{
    public static void Check(RealFixture f)
    {
        var bytes = f.StdoutBytes;
        switch (f.Kind)
        {
            case "Diff": Diff(FixtureContractTests.Mirror(LlmFitParsers.Diff, bytes)); break;
            case "Plan": Plan(FixtureContractTests.Mirror(LlmFitParsers.Plan, bytes)); break;
            case "Concurrency": Concurrency(FixtureContractTests.Mirror(LlmFitParsers.Concurrency, bytes)); break;
            case "Storage": Storage(FixtureContractTests.Mirror(LlmFitParsers.Storage, bytes)); break;
            case "HfSearch": HfSearch(LlmFitParsers.ParseBytes(LlmFitParsers.HfSearch, bytes)); break;
            default: throw new InvalidOperationException("no contract for " + f.Kind);
        }
    }

    public static void Diff(DiffDocument d)
    {
        Assert.NotNull(d.System);
        Assert.False(string.IsNullOrWhiteSpace(d.System!.CpuName));
        Assert.NotNull(d.System.TotalCpuCores);
        Assert.NotNull(d.System.TotalRamGb);
        Assert.True(d.Models!.Count >= 2, "diff compares at least two models");
        foreach (var m in d.Models)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Model?.Name));
            Assert.True(m.Fit is not null, $"unknown fit_level {m.FitLevel}");
            Assert.True(m.Mode is not null, $"unknown run_mode {m.RunMode}");
            Assert.True(m.RuntimeKind is not null, $"unknown runtime {m.Runtime}");
            Assert.NotNull(m.Score);
            Assert.NotNull(m.EstimatedTps);
            Assert.NotNull(m.MemoryRequiredGb);
            Assert.NotNull(m.ScoreComponents?.Quality);
        }
    }

    public static void Plan(PlanDocument d)
    {
        Assert.False(string.IsNullOrWhiteSpace(d.ModelName));
        Assert.NotNull(d.Context);
        Assert.False(string.IsNullOrWhiteSpace(d.EstimateNotice));
        Assert.NotNull(d.Minimum);
        Assert.NotNull(d.Recommended);
        Assert.NotNull(d.RunPaths);
        Assert.NotEmpty(d.RunPaths!);
        foreach (var p in d.RunPaths!)
        {
            Assert.True(p.Mode is not null, $"unknown run path {p.Path}");
            Assert.NotNull(p.Feasible);
            if (p.Feasible == true) Assert.True(p.Fit is not null, $"unknown fit_level {p.FitLevel}");
        }
        Assert.NotNull(d.Current);
        Assert.True(d.Current!.Fit is not null, $"unknown fit_level {d.Current.FitLevel}");
        Assert.True(d.Current.Mode is not null, $"unknown run_mode {d.Current.RunMode}");
        Assert.NotNull(d.UpgradeDeltas);
        Assert.NotNull(d.KvAlternatives);
        Assert.All(d.KvAlternatives!, k => Assert.False(string.IsNullOrWhiteSpace(k.KvQuant)));
    }

    public static void Concurrency(ConcurrencyDocument d)
    {
        Assert.False(string.IsNullOrWhiteSpace(d.Model));
        Assert.True(d.Fit is not null, $"unknown fit_level {d.FitLevel}");
        Assert.True(d.Mode is not null, $"unknown run_mode {d.RunMode}");
        Assert.NotNull(d.Estimate?.PoolGb);
        Assert.NotNull(d.Estimate!.Ladder);
        Assert.NotEmpty(d.Estimate.Ladder!);
        Assert.All(d.Estimate.Ladder!, s =>
        {
            Assert.NotNull(s.RequestedContext);
            Assert.NotNull(s.MaxSessions);
            Assert.NotNull(s.Clamped);
        });
    }

    public static void Storage(StorageDocument d)
    {
        Assert.NotNull(d.System);
        ContractChecks.Specs(d.System!);
        var s = d.Storage!;
        Assert.False(string.IsNullOrWhiteSpace(s.Selection));
        Assert.NotNull(s.KeepRequested);
        Assert.NotNull(s.Models);
        Assert.NotNull(s.NeedGb);
        Assert.NotNull(s.ScratchPolicy?.Mode);
        Assert.NotNull(s.Warnings);
        Assert.False(string.IsNullOrWhiteSpace(s.EstimateNotice));
        foreach (var m in s.Models!)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Name));
            Assert.True(m.Fit is not null, $"unknown fit_level {m.FitLevel}");
            Assert.True(m.RuntimeKind is not null, $"unknown runtime {m.Runtime}");
            Assert.NotNull(m.DiskSizeGb);
        }
    }

    public static void HfSearch(HfSearchResult r)
    {
        Assert.False(string.IsNullOrWhiteSpace(r.Query));
        if (r.NoResults)
        {
            Assert.Empty(r.Rows);
            Assert.Equal(HfSearchResult.NoResultsLine, r.NoResultsMessage);
        }
        else
        {
            Assert.NotEmpty(r.Rows);
            Assert.All(r.Rows, row =>
            {
                Assert.Contains('/', row.Repository);
                Assert.DoesNotContain(' ', row.Repository);
                Assert.False(string.IsNullOrWhiteSpace(row.Type));
            });
        }
    }
}
