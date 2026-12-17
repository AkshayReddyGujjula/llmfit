using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Compare;

/// <summary>"Scored against" on Compare names every graphics card when there is more than one.</summary>
public sealed class CompareMultipleGraphicsCardsTests
{
    private static DiffGpu Card(string name, string vramGb, string count) =>
        new() { Name = name, VramGb = new LlmNumber(vramGb), Count = new LlmNumber(count) };

    private static IReadOnlyList<(string Label, string Value)> Rows(DiffGpu[] gpus) =>
        CompareViewStateBuilder.SystemRows(new DiffSystem
        {
            HasGpu = true,
            Backend = "Cuda",
            GpuName = gpus[0].Name,
            GpuVramGb = gpus[0].VramGb,
            GpuCount = new LlmNumber("2"),
            UnifiedMemory = false,
            Gpus = gpus,
        });

    [Fact]
    public void Two_different_cards_are_both_named_with_their_memory()
    {
        var rows = Rows([Card("RTX 3060", "12.0", "1"), Card("RX 6600", "8.0", "1")]);

        Assert.Equal("RTX 3060, 12.00 GB", rows.Single(l => l.Label == "GPU").Value);
        Assert.Equal("RX 6600, 8.00 GB", rows.Single(l => l.Label == "GPU 2").Value);
        Assert.DoesNotContain(rows, l => l.Label.StartsWith("GPU memory", StringComparison.Ordinal));
    }

    [Fact]
    public void Two_cards_of_one_kind_say_how_many_and_the_memory_each()
    {
        var rows = Rows([Card("RTX 4090", "24.0", "2")]);

        Assert.Equal("RTX 4090, 2 cards with 24.00 GB each", rows.Single(l => l.Label == "GPU").Value);
        Assert.DoesNotContain(rows, l => l.Label.StartsWith("GPU memory", StringComparison.Ordinal));
    }

    [Fact]
    public void A_group_of_two_beside_another_card_names_both_kinds()
    {
        var rows = Rows([Card("RTX 4090", "24.0", "2"), Card("RTX 3060", "12.0", "1")]);

        Assert.Equal("RTX 4090, 2 cards with 24.00 GB each", rows.Single(l => l.Label == "GPU").Value);
        Assert.Equal("RTX 3060, 12.00 GB", rows.Single(l => l.Label == "GPU 2").Value);
    }

    [Fact]
    public void One_card_is_unchanged()
    {
        var rows = CompareViewStateBuilder.SystemRows(new DiffSystem
        {
            HasGpu = true,
            Backend = "Sycl",
            GpuName = "Intel(R) Arc(TM) 140V GPU (16GB)",
            GpuVramGb = new LlmNumber("17.98202751159668"),
            GpuCount = new LlmNumber("1"),
            UnifiedMemory = true,
            CpuName = "Intel(R) Core(TM) Ultra 7 258V",
            TotalCpuCores = new LlmNumber("8"),
            TotalRamGb = new LlmNumber("31.54741668701172"),
            AvailableRamGb = new LlmNumber("12.807819366455078"),
            Gpus = [Card("Intel(R) Arc(TM) 140V GPU (16GB)", "17.98202751159668", "1")],
        });

        Assert.Equal(new (string, string)[]
        {
            ("CPU", "Intel(R) Core(TM) Ultra 7 258V (8 logical cores)"),
            ("Total RAM", "31.55 GB"),
            ("Available RAM", "12.81 GB"),
            ("Backend", "SYCL"),
            ("GPU", "Intel(R) Arc(TM) 140V GPU (16GB)"),
            ("GPU memory", "17.98 GB"),
            ("Unified memory", "Yes"),
        },
            rows);
    }
}
