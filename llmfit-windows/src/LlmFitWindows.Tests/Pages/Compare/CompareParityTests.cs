using System.Text.Json;
using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Compare;

/// <summary>"Same numbers as llmfit": the Compare page's cells are exactly the cells of llmfit's own <c>diff</c>
/// text for the same machine (pinned with llmfit's overrides), and its raw values are diff --json's.</summary>
[Collection(ProcessCollection.Name)]
public class CompareParityTests
{
    private const string A = "Qwen/Qwen2.5-7B-Instruct";
    private const string B = "meta-llama/Llama-3.2-1B-Instruct";

    [Fact]
    public async Task Named_pair_cells_equal_llmfits_diff_text()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        await AssertSameAsText(exe, new CompareRequest { ModelA = A, ModelB = B }, [A, B]);
    }

    [Fact]
    public async Task Auto_compare_cells_equal_llmfits_diff_text()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        await AssertSameAsText(exe, new CompareRequest { Auto = true, Limit = 3, Sort = "tps", Fit = "good" }, ["--limit=3", "--sort=tps", "--fit=good"]);
    }

    [Fact]
    public async Task Too_tight_pair_keeps_llmfits_order_and_text()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        // Named with the model that cannot run first: llmfit moves it to M2.
        var s = await AssertSameAsText(exe, new CompareRequest { ModelA = "meta-llama/Llama-3.1-405B-Instruct", ModelB = A }, ["meta-llama/Llama-3.1-405B-Instruct", A]);
        Assert.Equal(A, s.Columns[0].Name);
        Assert.True(s.OrderChanged);
    }

    [Fact]
    public async Task Raw_values_equal_diff_json()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        var json = await RealEngine.TextAsync(exe, [.. RealEngine.PinnedArgs, "diff", "--json", "--", A, B]);
        using var raw = JsonDocument.Parse(json);
        using var runner = new LlmFitRunner(exe);
        var s = await CompareLoader.LoadAsync(new LlmFitClient(runner), new CompareRequest { ModelA = A, ModelB = B }, RealEngine.Pinned);
        Assert.Equal(CompareStateKind.Ready, s.Kind);
        for (var i = 0; i < 2; i++)
        {
            var m = raw.RootElement.GetProperty("models")[i];
            Assert.Equal(m.GetProperty("model").GetProperty("name").GetString(), s.Columns[i].Name);
            string Detail(string label) => s.DetailRows.Single(r => r.Label == label).Cells[i].Text;
            Assert.Equal(m.GetProperty("effective_context_length").GetRawText() + " tokens", Detail("Effective context"));
            Assert.Equal(m.GetProperty("usable_context").GetRawText() + " tokens", Detail("Usable context"));
            Assert.Equal(m.GetProperty("best_quant").GetString(), s.Rows.Single(r => r.Label == "Best Quant").Cells[i].Text);
            Assert.Equal(m.GetProperty("estimate_confidence").GetString(), Detail("Estimate confidence"));
        }
    }

    [Fact]
    public async Task Unknown_model_shows_llmfits_not_found_message()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        using var runner = new LlmFitRunner(exe);
        var s = await CompareLoader.LoadAsync(new LlmFitClient(runner), new CompareRequest { ModelA = "zzzz-no-such-model-zzzz", ModelB = A });
        Assert.Equal(CompareStateKind.Problem, s.Kind);
        Assert.Equal(ProblemKind.NotFound, s.Problem!.Kind);
        Assert.Contains("zzzz-no-such-model-zzzz", s.Problem.EngineText);
    }

    /// <summary>Runs llmfit's text diff and the page's diff --json for the same request, and checks every cell.
    /// Retries once if the two runs disagree (llmfit re-detects the machine on each run).</summary>
    private static async Task<CompareViewState> AssertSameAsText(string exe, CompareRequest request, string[] diffArgs)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var text = await RealEngine.TextAsync(exe, [.. RealEngine.PinnedArgs, "diff", .. diffArgs]);
            using var runner = new LlmFitRunner(exe);
            var s = await CompareLoader.LoadAsync(new LlmFitClient(runner), request, RealEngine.Pinned);
            try
            {
                Check(text, s);
                return s;
            }
            catch (Exception ex) when (attempt == 0)
            {
                last = ex;
            }
        }
        throw last!;
    }

    private static void Check(string text, CompareViewState s)
    {
        Assert.Equal(CompareStateKind.Ready, s.Kind);
        var lines = RealEngine.Lines(text);
        Assert.Contains(s.Summary, lines);
        var header = lines.Single(l => l.StartsWith("Metric", StringComparison.Ordinal));
        var headers = Regex.Split(header, @"\s{2,}").Skip(1).ToList();
        Assert.Equal(s.Columns.Select(c => RealEngine.Truncate($"{c.Key}: {c.Name}", 32)), headers);
        foreach (var row in s.Rows)
        {
            var line = lines.Single(l => l.StartsWith(row.Label + "  ", StringComparison.Ordinal));
            var cells = Regex.Split(line, @"\s{2,}").Skip(1).ToList();
            Assert.Equal(s.Columns.Count, cells.Count);
            for (var i = 0; i < cells.Count; i++)
            {
                var expected = RealEngine.Truncate(row.Cells[i].CliText, 32);
                if (row.Label == "Fit") Assert.EndsWith(" " + expected, cells[i]); // llmfit puts its emoji first.
                else Assert.Equal(expected, cells[i]);
            }
        }
    }
}
