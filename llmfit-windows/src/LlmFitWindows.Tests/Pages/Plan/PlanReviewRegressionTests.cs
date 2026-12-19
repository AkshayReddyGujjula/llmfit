using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Plan;

[Collection(ProcessCollection.Name)]
public class PlanReviewRegressionTests
{
    [Fact]
    public void Hardware_changes_invalidate_every_section()
    {
        var runs = new PlanRuns();
        var beforeApply = Enum.GetValues<PlanTab>().Select(tab => runs.Begin(tab)).ToArray();
        runs.ChangeHardware();
        Assert.All(beforeApply, request => Assert.False(runs.IsLatest(request)));

        var afterApply = runs.Begin(PlanTab.Plan);
        Assert.True(runs.IsLatest(afterApply));
        runs.ChangeHardware();
        Assert.False(runs.IsLatest(afterApply));
        Assert.False(runs.Matches(PlanTab.Plan));
    }

    [Fact]
    public void Superseded_sessions_stay_superseded_after_cancelling_the_new_request()
    {
        var runs = new PlanRuns();
        var first = new ConcurrencyRequest { Model = "model/a", Users = 2 };
        var a = runs.Begin(PlanTab.Sessions, first);
        Assert.True(runs.Matches(PlanTab.Sessions, first with { }));
        Assert.False(runs.Matches(PlanTab.Sessions, first with { Model = "model/b" }));
        Assert.False(runs.Matches(PlanTab.Sessions, first with { Users = 3 }));

        var b = runs.Begin(PlanTab.Sessions, first);
        using var token = new CancellationTokenSource();
        token.Cancel();
        Assert.False(runs.MayPublish(a, CancellationToken.None));
        Assert.True(runs.IsLatest(b));
        Assert.False(runs.MayPublish(b, token.Token));
        runs.Invalidate(PlanTab.Sessions);
        Assert.False(runs.IsLatest(b));
    }

    [Fact]
    public void Hardware_plan_result_belongs_to_the_inputs_it_ran_with()
    {
        var runs = new PlanRuns();
        (string? Model, string Context, string? Quant, string? KvQuant, double? TargetTps) inputs = ("model/a", "4096", null, null, null);
        var request = runs.Begin(PlanTab.Plan, inputs);
        Assert.True(runs.Matches(PlanTab.Plan, inputs with { }));
        Assert.False(runs.Matches(PlanTab.Plan, inputs with { Model = "model/b" }));
        Assert.False(runs.Matches(PlanTab.Plan, inputs with { Context = "8192" }));
        Assert.False(runs.Matches(PlanTab.Plan, inputs with { TargetTps = 20 }));
        Assert.False(Equals(request.Options, inputs with { Quant = "Q4_K_M" }));

        runs.Invalidate(PlanTab.Plan);
        Assert.False(runs.MayPublish(request, CancellationToken.None));
    }

    [Theory]
    [InlineData("1.5", false)]
    [InlineData("-0", false)]
    [InlineData("2147483648", false)]
    [InlineData("2147483647", true)]
    [InlineData("0004", true)]
    public void Sessions_preserves_valid_unsigned_integers(string text, bool valid)
    {
        Assert.Equal(valid, CliInteger.TryRead(text, 1, CliInteger.Int32Max, out var users));
        if (!valid)
        {
            Assert.Null(users);
            return;
        }
        var request = new ConcurrencyRequest { Model = "m", Users = users };
        Assert.Contains("--users=" + text, request.ToInvocation(GlobalOptions.None)!.Flags);
    }

    [Fact]
    public void Zero_padded_global_integers_reach_llmfit_unchanged()
    {
        Assert.True(CliInteger.TryRead(" 0008 ", 1, CliInteger.Int32Max, out var cores)); // spaces from a paste do not count
        Assert.True(CliInteger.TryRead("0002048", 1, CliInteger.Int32Max, out var cap));
        var hardware = new WhatIfInput { CpuCores = cores, MaxContext = cap };
        var invocation = hardware.Apply(LlmFitCommands.Fit(g: hardware.ToGlobals()));
        Assert.Contains("--cpu-cores=0008", invocation.ToArgumentList());
        Assert.Contains("--max-context=0002048", invocation.ToArgumentList());
    }

    [Fact]
    public async Task Hardware_plan_omits_the_context_cap_from_its_flags_and_environment()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            steps = new[] { new { out_file = Path.Combine(TestPaths.RealFixtures, "plan.json") } },
            log = fake.LogFile,
            log_env = new[] { WhatIfInput.OllamaContextLengthVariable },
        });
        using var host = fake.Host(() => new EngineDefaults
        {
            Environment = new Dictionary<string, string?> { [WhatIfInput.OllamaContextLengthVariable] = "1024" },
        });
        var hardware = new WhatIfInput { Memory = "16G", MaxContext = 2048, OllamaContextLength = "3072" };
        var plan = await PlanLoader.LoadPlanAsync(host.Client, new PlanRequest { Model = "m", Context = 4096 }, hardware);
        Assert.Equal(SectionKind.Ready, plan.Kind);
        Assert.Equal("--memory=16G", hardware.ForTab(PlanTab.Plan).Describe());
        Assert.Contains("--max-context=2048", hardware.ForTab(PlanTab.Sessions).Describe());
        var log = File.ReadAllText(fake.LogFile);
        Assert.Contains("--context=4096", log);
        Assert.DoesNotContain("--max-context", log);
        Assert.DoesNotContain("OLLAMA_CONTEXT_LENGTH=1024", log);
        Assert.DoesNotContain("OLLAMA_CONTEXT_LENGTH=3072", log);
    }

    [Fact]
    public async Task Successful_sessions_keep_llmfits_stderr()
    {
        using var fake = new FakeEngine();
        const string warning = "warning: could not parse OLLAMA_CONTEXT_LENGTH";
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { out_file = Path.Combine(TestPaths.RealFixtures, "concurrency-users.json") },
                new { err = warning },
            },
        });
        using var host = fake.Host();
        var result = await PlanLoader.LoadSessionsAsync(host.Client, new ConcurrencyRequest { Model = "m" }, WhatIfInput.None);
        Assert.Equal(SectionKind.Ready, result.Kind);
        Assert.Equal(warning, result.Stderr.TrimEnd());
    }

    [Fact]
    public void Missing_verdicts_are_not_negative()
    {
        var path = PlanViewBuilder.Path(new RunPathPlan());
        Assert.Equal("-", path.Feasible);
        Assert.Null(path.IsFeasible);
        var kv = PlanViewBuilder.Kv(new KvAlternative { KvQuant = "q8_0" });
        Assert.Equal("q8_0 (-)", kv.Label);
        Assert.Null(kv.Supported);
    }

    /// <summary>llmfit refuses 0 and below by the name of its option; the page names the box. An empty box stays allowed.</summary>
    [Theory]
    [InlineData(0.0, false)]
    [InlineData(-5.0, false)]
    [InlineData(0.1, true)]
    [InlineData(null, true)]
    public void TargetSpeed_OfZeroOrBelow_IsRefusedUnderTheNameOfTheBox(double? typed, bool accepted)
    {
        if (accepted) Assert.Equal(typed, PlanRequest.CheckTargetSpeed(typed));
        else Assert.Equal("Target speed (tok/s): enter a number above 0.",
            Assert.Throws<FormatException>(() => PlanRequest.CheckTargetSpeed(typed)).Message);
    }
}
