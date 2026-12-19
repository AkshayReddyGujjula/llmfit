using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Looks;

/// <summary>A PCIe line shows generation and width independently, now and at max, when the driver gives only
/// one of them; with both known the text is exactly as before.</summary>
public sealed class PcieLinkTests
{
    private static string Line(PcieLink link) =>
        ThisPcViewStateBuilder.BuildSystem(new SystemDocument
        {
            System = new SystemSpecs { HasGpu = true, Gpus = [new GpuGroup { Name = "GPU", PcieLinks = [link] }] },
        }).Gpus.Single().PcieLinks.Single();

    private static LlmNumber N(string text) => new(text);

    [Fact]
    public void Both_known_stays_as_before() =>
        Assert.Equal("#0: Gen 4 x16 (max Gen 5 x16)",
            Line(new PcieLink { Index = N("0"), Generation = N("4"), Width = N("16"), MaxGeneration = N("5"), MaxWidth = N("16") }));

    [Fact]
    public void Width_only_now_and_max() =>
        Assert.Equal("x8 (max x16)", Line(new PcieLink { Width = N("8"), MaxWidth = N("16") }));

    [Fact]
    public void Generation_only_now_and_max() =>
        Assert.Equal("Gen 4 (max Gen 5)", Line(new PcieLink { Generation = N("4"), MaxGeneration = N("5") }));

    [Fact]
    public void Neither_known_stays_a_dash() =>
        Assert.Equal("-", Line(new PcieLink()));
}
