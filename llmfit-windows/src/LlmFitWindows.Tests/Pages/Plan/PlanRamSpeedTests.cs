using System.Globalization;
using LlmFitWindows.Core.ViewState.Plan;

namespace LlmFitWindows.Tests.Pages.Plan;

public sealed class PlanRamSpeedTests
{
    [Fact]
    public void RamSpeedUsesOneValueInTheEngineAndSummary()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var input = new WhatIfInput { DdrBandwidth = "90,5" };
            Assert.Equal("90.5", input.ToEnvironment()[WhatIfInput.DdrBandwidthVariable]);
            Assert.Contains("a RAM speed of 90.5 GB/s", input.DescribePlainly());
            Assert.Throws<FormatException>(() => (input with { DdrBandwidth = "90 GB/s" }).ToEnvironment());
            Assert.Throws<FormatException>(() => (input with { DdrBandwidth = "fast" }).ToEnvironment());
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
