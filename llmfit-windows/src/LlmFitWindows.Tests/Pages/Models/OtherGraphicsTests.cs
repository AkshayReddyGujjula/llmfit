using System.Text.Json;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>A dock or an external card while the app is open: what Models keeps is for the old graphics.</summary>
public sealed class OtherGraphicsTests
{
    private static SystemSpecs Specs(string json) => JsonSerializer.Deserialize<SystemSpecs>(json)!;

    private const string BuiltIn = """{"name":"Intel(R) Arc(TM) 140V GPU (16GB)","vram_gb":17.98,"backend":"SYCL","count":1,"unified_memory":true,"free_vram_gb":null}""";
    private const string External = """{"name":"NVIDIA GeForce RTX 4060","vram_gb":8.0,"backend":"CUDA","count":1,"unified_memory":false,"free_vram_gb":7.1,"pcie_links":[{"index":0,"generation":4,"width":8}]}""";

    private static string Pc(string gpus, string ram = "13.39", string? free = null) =>
        $$"""{"total_ram_gb":31.55,"available_ram_gb":{{ram}},"has_gpu":true,"gpu_available_gb":{{free ?? "null"}},"gpus":[{{gpus}}]}""";

    /// <summary>Models keeps a table and picks read with <paramref name="first"/>, then This PC reads <paramref name="then"/>.</summary>
    private static bool KeptAfter(string first, string then)
    {
        var reading = new SystemReading();
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("engine");
        reading.Store("engine", Specs(first));
        cache.TakeGraphics(reading.Graphics);
        var load = new ModelsLoad { Outcome = ModelsOutcome.Ready };
        cache.StoreTable(visit, ModelsQuery.Default, load);
        cache.StorePicks(visit, PicksQuery.Default, new PicksLoad { Load = load });
        cache.End(visit);

        reading.Store("engine", Specs(then));
        cache.Begin("engine");
        var other = cache.TakeGraphics(reading.Graphics);
        var kept = cache.TableMatching(ModelsQuery.Default) is not null;
        Assert.Equal(kept, cache.PicksMatching(PicksQuery.Default) is not null);
        Assert.Equal(kept, !other);
        Assert.False(cache.TakeGraphics(reading.Graphics)); // once for each change, not on every visit
        return kept;
    }

    [Fact]
    public void Other_graphics_forget_the_table_and_the_picks()
    {
        var both = External + "," + BuiltIn.Replace("true", "false", StringComparison.Ordinal);
        Assert.False(KeptAfter(Pc(both), Pc(BuiltIn)));
        Assert.False(KeptAfter(Pc(BuiltIn), Pc(both)));
        Assert.False(KeptAfter(Pc(External), Pc(External.Replace("\"count\":1", "\"count\":2", StringComparison.Ordinal))));
        Assert.False(KeptAfter(Pc(External), Pc(External.Replace("8.0", "16.0", StringComparison.Ordinal))));
        Assert.False(KeptAfter(Pc(External), Pc(External.Replace("CUDA", "Vulkan", StringComparison.Ordinal))));
        Assert.False(KeptAfter(Pc(BuiltIn), """{"total_ram_gb":31.55,"has_gpu":false,"gpus":[]}"""));
    }

    [Fact]
    public void Numbers_that_move_on_the_same_pc_keep_the_table()
    {
        Assert.True(KeptAfter(Pc(BuiltIn), Pc(BuiltIn, ram: "10.65")));
        var busy = External.Replace("7.1", "2.4", StringComparison.Ordinal).Replace("\"generation\":4", "\"generation\":1", StringComparison.Ordinal);
        Assert.True(KeptAfter(Pc(External, free: "7.1"), Pc(busy, ram: "4.2", free: "2.4")));
        Assert.True(KeptAfter(Pc(External + "," + BuiltIn), Pc(BuiltIn + "," + External)));
        Assert.True(KeptAfter("""{"has_gpu":false,"available_ram_gb":9.1}""", """{"has_gpu":false,"available_ram_gb":3.0}"""));
    }
}
