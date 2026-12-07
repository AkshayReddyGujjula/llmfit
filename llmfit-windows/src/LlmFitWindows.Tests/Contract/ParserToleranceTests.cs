using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

public sealed class ParserToleranceTests
{
    private static T Parse<T>(OutputParser<T> p, string json) => LlmFitParsers.ParseBytes(p, Encoding.UTF8.GetBytes(json));

    [Fact]
    public void UnknownKeys_AreIgnored_EverywhereInTheDocument()
    {
        var d = Parse(LlmFitParsers.Fit, """
            {"future_key": {"x": [1,2]}, "system": {"cpu_name": "c", "new_thing": true},
             "models": [{"name": "m", "fit_level": "Good", "brand_new": [{"a": 1}], "score": 1.0}]}
            """);
        Assert.Equal("m", d.Models![0].Name);
        Assert.Equal(FitLevel.Good, d.Models[0].Fit);
    }

    [Fact]
    public void MissingAndNullKeys_StayNull_AndShowAsDash()
    {
        var m = Parse(LlmFitParsers.Fit, """{"models": [{"name": "m", "score": null}]}""").Models![0];
        Assert.Null(m.Score);
        Assert.Null(m.EstimatedTps);
        Assert.Null(m.FitLevel);
        Assert.Null(m.Fit);
        Assert.Null(m.Notes);
        Assert.Equal("-", LlmNumber.Show(m.Score));
        Assert.Equal("-", LlmFitTerms.ShowFitLevel(m.FitLevel));
    }

    [Theory]
    [InlineData("100.0")]
    [InlineData("17.98202751159668")]
    [InlineData("0")]
    [InlineData("-3.5e-7")]
    [InlineData("13736")]
    public void Numbers_AreKeptAsPrinted(string text)
    {
        var m = Parse(LlmFitParsers.Fit, $$"""{"models": [{"score": {{text}} }]}""").Models![0];
        Assert.Equal(text, m.Score!.Value.Text);
        Assert.Equal(text, m.Score.Value.ToString());
    }

    [Fact]
    public async Task NumberSplitAcrossReadBuffers_IsStillExact()
    {
        // A one-byte-at-a-time stream forces number tokens across buffer edges (HasValueSequence).
        var json = """{"models": [{"score": 17.98202751159668, "estimated_tps": 123456.789}]}""";
        using var s = new TrickleStream(Encoding.UTF8.GetBytes(json));
        var d = await LlmFitParsers.Fit(s, CancellationToken.None);
        Assert.Equal("17.98202751159668", d.Models![0].Score!.Value.Text);
        Assert.Equal("123456.789", d.Models[0].EstimatedTps!.Value.Text);
    }

    [Fact]
    public void WrongShapes_AreFormatErrors_NotCrashes()
    {
        Assert.Throws<LlmFitFormatException>(() => Parse(LlmFitParsers.Fit, """{"system": {}}"""));
        Assert.Throws<LlmFitFormatException>(() => Parse(LlmFitParsers.System, """{"models": []}"""));
        Assert.Throws<JsonException>(() => Parse(LlmFitParsers.Catalog, """{"error": {"kind": "x", "message": "y"}}"""));
        Assert.Throws<JsonException>(() => Parse(LlmFitParsers.Fit, """{"models": [{"score": "high"}]}"""));
        Assert.Throws<JsonException>(() => Parse(LlmFitParsers.Fit, """{"models": [ """));
        Assert.Throws<LlmFitFormatException>(() => Parse(LlmFitParsers.Doctor, "   "));
    }

    [Theory]
    [InlineData("Perfect", FitLevel.Perfect)]
    [InlineData("perfect", FitLevel.Perfect)]
    [InlineData("Too Tight", FitLevel.TooTight)]
    [InlineData("too_tight", FitLevel.TooTight)]
    [InlineData("TooTight", FitLevel.TooTight)]
    [InlineData("Marginal", FitLevel.Marginal)]
    [InlineData("good", FitLevel.Good)]
    public void FitLevels_InEverySpelling(string s, FitLevel expected) => Assert.Equal(expected, LlmFitTerms.ParseFitLevel(s));

    [Theory]
    [InlineData("GPU", RunMode.Gpu)]
    [InlineData("gpu", RunMode.Gpu)]
    [InlineData("Gpu", RunMode.Gpu)]
    [InlineData("TP", RunMode.TensorParallel)]
    [InlineData("tensor_parallel", RunMode.TensorParallel)]
    [InlineData("TensorParallel", RunMode.TensorParallel)]
    [InlineData("MoE", RunMode.MoeOffload)]
    [InlineData("moe_offload", RunMode.MoeOffload)]
    [InlineData("MoeOffload", RunMode.MoeOffload)]
    [InlineData("CPU+GPU", RunMode.CpuOffload)]
    [InlineData("cpu_offload", RunMode.CpuOffload)]
    [InlineData("CpuOffload", RunMode.CpuOffload)]
    [InlineData("CPU", RunMode.CpuOnly)]
    [InlineData("cpu_only", RunMode.CpuOnly)]
    [InlineData("CpuOnly", RunMode.CpuOnly)]
    public void RunModes_InEverySpelling(string s, RunMode expected) => Assert.Equal(expected, LlmFitTerms.ParseRunMode(s));

    [Theory]
    [InlineData("llama.cpp", Runtime.LlamaCpp)]
    [InlineData("llamacpp", Runtime.LlamaCpp)]
    [InlineData("LlamaCpp", Runtime.LlamaCpp)]
    [InlineData("MLX", Runtime.Mlx)]
    [InlineData("vLLM", Runtime.Vllm)]
    [InlineData("bitnet.cpp", Runtime.BitnetCpp)]
    [InlineData("BitnetCpp", Runtime.BitnetCpp)]
    [InlineData("unsupported", Runtime.Unsupported)]
    public void Runtimes_InEverySpelling(string s, Runtime expected) => Assert.Equal(expected, LlmFitTerms.ParseRuntime(s));

    [Fact]
    public void DisplayStrings_AreLlmFitsOwn()
    {
        Assert.Equal("Too Tight", LlmFitTerms.ShowFitLevel("too_tight"));
        Assert.Equal("CPU+GPU", LlmFitTerms.ShowRunMode("CpuOffload"));
        Assert.Equal("llama.cpp", LlmFitTerms.ShowRuntime("LlamaCpp"));
        Assert.Equal("Something New", LlmFitTerms.ShowRunMode("Something New"));
        Assert.Equal("tool_use", LlmFitTerms.CapabilityCode("Tool Use"));
        Assert.Equal("tts", LlmFitTerms.CapabilityCode("Text-to-Speech"));
    }

    /// <summary>Full-size parse: the real 33 MB fit output when this machine has it. Streaming keeps the memory
    /// use to the parsed rows, and it is fast enough for a page load.</summary>
    [NeedsFileFact("The full fit capture", @"llmfit-windows-run\core\raw-built\fit-full.json")]
    public async Task FullFit_FromTheRealCapture_IsFastAndMemorySafe()
    {
        var path = Path.Combine(TestPaths.FullCaptures, "fit-full.json");
        var (count, elapsed, grownMb) = await Measure(() => LlmFitParsers.ParseFileAsync(LlmFitParsers.Fit, path), d => d.Models!.Count);
        Assert.True(count > 10_000, $"{count} models");
        Assert.True(elapsed < TimeSpan.FromSeconds(15), $"took {elapsed}");
        Assert.True(grownMb < 600, $"managed heap grew {grownMb} MB");
    }

    [NeedsFileFact("The full list capture", @"llmfit-windows-run\core\raw-built\list-full.json")]
    public async Task FullList_FromTheRealCapture_IsFastAndMemorySafe()
    {
        var path = Path.Combine(TestPaths.FullCaptures, "list-full.json");
        var (count, elapsed, grownMb) = await Measure(() => LlmFitParsers.ParseFileAsync(LlmFitParsers.Catalog, path), d => d.Count);
        Assert.True(count > 10_000, $"{count} entries");
        Assert.True(elapsed < TimeSpan.FromSeconds(15), $"took {elapsed}");
        Assert.True(grownMb < 400, $"managed heap grew {grownMb} MB");
    }

    /// <summary>Always on: one real fit row repeated 15 000 times (about 30 MB), streamed through a pipe-like stream.</summary>
    [Fact]
    public async Task SyntheticFullFit_IsFastAndMemorySafe()
    {
        using var raw = JsonDocument.Parse(Fixtures.Bytes("fit-n5"));
        var row = raw.RootElement.GetProperty("models")[0].GetRawText();
        var system = raw.RootElement.GetProperty("system").GetRawText();
        var ms = new MemoryStream();
        using (var w = new StreamWriter(ms, new UTF8Encoding(false), 1 << 16, leaveOpen: true))
        {
            w.Write("{\"models\": [");
            for (var i = 0; i < 15_000; i++)
            {
                if (i > 0) w.Write(',');
                w.Write(row);
            }
            w.Write("], \"system\": ");
            w.Write(system);
            w.Write('}');
        }
        Assert.True(ms.Length > 25_000_000);
        var bytes = ms.ToArray();
        ms.Dispose();
        var (count, elapsed, grownMb) = await Measure(async () =>
        {
            await using var s = new TrickleStream(bytes, chunk: 4096);
            return await LlmFitParsers.Fit(s, CancellationToken.None);
        }, d => d.Models!.Count);
        Assert.Equal(15_000, count);
        Assert.True(elapsed < TimeSpan.FromSeconds(15), $"took {elapsed}");
        Assert.True(grownMb < 600, $"managed heap grew {grownMb} MB");
    }

    private static async Task<(int Count, TimeSpan Elapsed, long GrownMb)> Measure<T>(Func<Task<T>> parse, Func<T, int> count)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = GC.GetTotalMemory(true);
        var sw = Stopwatch.StartNew();
        var doc = await parse();
        sw.Stop();
        var after = GC.GetTotalMemory(true);
        var n = count(doc);
        GC.KeepAlive(doc);
        return (n, sw.Elapsed, (after - before) / (1024 * 1024));
    }

    /// <summary>Hands out at most <c>chunk</c> bytes per read, like a pipe.</summary>
    private sealed class TrickleStream(byte[] data, int chunk = 1) : MemoryStream(data, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            base.ReadAsync(buffer, offset, Math.Min(count, chunk), cancellationToken);
    }
}
