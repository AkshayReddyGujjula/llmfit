using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Looks;

/// <summary>For a group of two or more equal cards, llmfit's free VRAM figure is the sum over all the cards, so
/// its label says so; with one card the label is unchanged.</summary>
public sealed class FreeVramLabelTests
{
    private static GpuGroupView Group(string? count) => ThisPcViewStateBuilder.BuildSystem(new SystemDocument
    {
        System = new SystemSpecs
        {
            HasGpu = true,
            Gpus = [new GpuGroup { Name = "RTX 4090", VramGb = new LlmNumber("24.0"), Count = count is null ? null : new LlmNumber(count), FreeVramGb = new LlmNumber("43.2") }],
        },
    }).Gpus.Single();

    [Theory]
    [InlineData("2", "Free VRAM (all cards)")]
    [InlineData("3", "Free VRAM (all cards)")]
    [InlineData("1", "Free VRAM")]
    [InlineData(null, "Free VRAM")]
    public void The_label_says_so_only_above_one_card(string? count, string expected) =>
        Assert.Equal(expected, Group(count).FreeVramLabel);
}
