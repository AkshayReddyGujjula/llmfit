using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.Wire;
using Xunit;

namespace LlmFitWindows.Tests.Pages;

/// <summary>llmfit counts 12 for a processor with 6 cores and 12 threads. Every line about the PC's processor says
/// "12 logical cores", as the Processor tile on This PC does.</summary>
public sealed class LogicalCoresTests
{
    private const string Cpu = "Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz";

    [Theory]
    [InlineData("12", "12 logical cores")]
    [InlineData("1", "1 logical core")]
    [InlineData("128", "128 logical cores")]
    [InlineData(null, "- cores")]
    public void The_count_says_logical_cores(string? count, string expected)
    {
        LlmNumber? number = count is null ? null : new LlmNumber(count);
        Assert.Equal(expected, LogicalCores.Text(number));
        Assert.Equal(expected, LogicalCores.Text(LlmNumber.Show(number)));
    }

    [Theory]
    [InlineData("12", Cpu + " (12 logical cores)", Cpu + " (12 logical cores)")]
    [InlineData("1", Cpu + " (1 logical core)", Cpu + " (1 logical core)")]
    [InlineData(null, Cpu + " (- cores)", Cpu)]
    public void Compare_Plan_and_the_model_page_say_the_same(string? count, string inRows, string onModelPage)
    {
        LlmNumber? number = count is null ? null : new LlmNumber(count);
        var document = new FitDocument { System = new SystemSpecs { CpuName = Cpu, CpuCores = number }, Models = [new FitModel { Name = "example/model" }] };

        var compare = CompareViewStateBuilder.SystemRows(new DiffSystem { CpuName = Cpu, TotalCpuCores = number });
        Assert.Equal(inRows, compare.Single(r => r.Label == "CPU").Value);

        var plan = WhatIfViewBuilder.FromDocument(document, WhatIfInput.None).View!;
        Assert.Equal(inRows, plan.System.Single(l => l.Label == "CPU").Value);

        var modelPage = ModelDetailViewStateBuilder.FromDocument("example/model", document);
        Assert.Equal(onModelPage, modelPage.SystemSummary);
    }

    [Fact]
    public void A_count_typed_on_Plan_stays_cores()
    {
        Assert.True(CliInteger.TryRead("4", 1, CliInteger.Int32Max, out var typed));
        var document = new FitDocument { System = new SystemSpecs { CpuName = Cpu, CpuCores = new LlmNumber("4") }, Models = [] };
        var plan = WhatIfViewBuilder.FromDocument(document, new WhatIfInput { CpuCores = typed }).View!;
        Assert.Equal(Cpu + " (4 cores)", plan.System.Single(l => l.Label == "CPU").Value);
    }
}
