using System.Text;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Plan;

/// <summary>"Machine llmfit assumed" on Plan names every graphics card when there is more than one.</summary>
public sealed class PlanMultipleGraphicsCardsTests
{
    private static WhatIfView View(string system) =>
        WhatIfViewBuilder.FromDocument(
            LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Encoding.UTF8.GetBytes("{\"system\":" + system + ",\"models\":[]}")),
            WhatIfInput.None).View!;

    [Fact]
    public void Two_different_cards_are_both_named_with_memory_and_count()
    {
        var view = View("""
            {"has_gpu":true,"gpu_name":"RTX 3060","gpu_vram_gb":12.0,"gpu_count":2,"backend":"CUDA",
             "gpus":[{"name":"RTX 3060","vram_gb":12.0,"count":1},{"name":"RX 6600","vram_gb":8.0,"count":1}]}
            """);

        Assert.Equal("RTX 3060, 12.0 GB", view.System.Single(l => l.Label == "GPU").Value);
        Assert.Equal("RX 6600, 8.0 GB", view.System.Single(l => l.Label == "GPU 2").Value);
        Assert.DoesNotContain(view.System, l => l.Label.StartsWith("GPU memory", StringComparison.Ordinal));
    }

    [Fact]
    public void One_group_of_two_cards_shows_its_count()
    {
        var view = View("""
            {"has_gpu":true,"gpu_name":"RTX 4090","gpu_vram_gb":24.0,"gpu_count":2,"backend":"CUDA",
             "gpus":[{"name":"RTX 4090","vram_gb":24.0,"count":2}]}
            """);

        Assert.Equal("RTX 4090, 2 cards with 24.0 GB each", view.System.Single(l => l.Label == "GPU").Value);
    }

    [Fact]
    public void A_card_without_memory_is_named_without_one()
    {
        var view = View("""
            {"has_gpu":true,"gpu_name":"RTX 3060","gpu_vram_gb":12.0,"gpu_count":3,"backend":"CUDA",
             "gpus":[{"name":"RTX 3060","vram_gb":12.0,"count":1},{"name":"RX 6600","count":2}]}
            """);

        Assert.Equal("RTX 3060, 12.0 GB", view.System.Single(l => l.Label == "GPU").Value);
        Assert.Equal("RX 6600, 2 cards", view.System.Single(l => l.Label == "GPU 2").Value);
    }

    [Fact]
    public void One_card_is_unchanged()
    {
        var view = View("""
            {"has_gpu":true,"gpu_name":"RTX 4060","gpu_vram_gb":8.0,"gpu_count":1,"backend":"CUDA",
             "gpus":[{"name":"RTX 4060","vram_gb":8.0,"count":1}]}
            """);

        Assert.Equal("RTX 4060", view.System.Single(l => l.Label == "GPU").Value);
        Assert.Equal("8.0 GB", view.System.Single(l => l.Label == "GPU memory").Value);
        Assert.DoesNotContain(view.System, l => l.Label == "GPU 2");
    }
}
