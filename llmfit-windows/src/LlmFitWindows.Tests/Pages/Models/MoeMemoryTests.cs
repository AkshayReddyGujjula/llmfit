using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>A MoE model that keeps its resting experts in RAM: rows and picks name that RAM beside the graphics memory.</summary>
public sealed class MoeMemoryTests
{
    private static ModelRowView Row(string? offloaded) => ModelRowView.FromFit(new FitModel
    {
        Name = "Qwen/Qwen3-Coder-30B",
        MemoryRequiredGb = new LlmNumber("1.64"),
        MemoryAvailableGb = new LlmNumber("8.0"),
        MoeOffloadedGb = offloaded is null ? null : new LlmNumber(offloaded),
        TotalMemoryGb = new LlmNumber("13.8"),
    });

    [Fact]
    public void Rows_and_picks_name_the_ram_beside_the_graphics_memory()
    {
        var row = Row("12.16");
        Assert.Equal("1.64 / 8.0 GB + 12.16 GB RAM", row.MemoryCell.Replace('\u00A0', ' '));
        var pick = PickCardView.From(row);
        Assert.Equal("Needs 1.64 of 8.0 GB graphics memory and 12.16 GB RAM", pick.MemoryText.Replace('\u00A0', ' '));
        Assert.Contains(pick.MemoryText, pick.AccessibleName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0.0")]
    public void Without_ram_beside_it_everything_reads_as_before(string? offloaded)
    {
        var row = Row(offloaded);
        Assert.Equal("1.64 / 8.0 GB", row.MemoryCell);
        Assert.Equal("Needs 1.64 of 8.0 GB memory", PickCardView.From(row).MemoryText);
        Assert.Equal("-", ModelRowView.FromFit(new FitModel { MoeOffloadedGb = new LlmNumber("12.16") }).MemoryCell);
        Assert.Equal("1.64 GB", ModelRowView.FromFit(new FitModel { MemoryRequiredGb = new LlmNumber("1.64") }).MemoryCell);
    }
}
