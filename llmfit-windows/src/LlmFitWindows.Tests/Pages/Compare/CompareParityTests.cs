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

    [LiveEngineFact("built")]
    public async Task Named_pair_cells_equal_llmfits_diff_text()
    {
        var exe = LiveEngines.Require("built");
        await AssertSameAsText(exe, new CompareRequest { ModelA = A, ModelB = B }, [A, B]);
    }

    [LiveEngineFact("built")]
    public async Task Auto_compare_cells_equal_llmfits_diff_text()
    {
        var exe = LiveEngines.Require("built");
        await AssertSameAsText(exe, new CompareRequest { Auto = true, Limit = 3, Sort = "tps", Fit = "good" }, ["--limit=3", "--sort=tps", "--fit=good"]);
    }

    [LiveEngineFact("built")]
    public async Task Too_tight_pair_keeps_llmfits_order_and_text()
    {
        var exe = LiveEngines.Require("built");
        // Named with the model that cannot run first: llmfit moves it to M2.
        var s = await AssertSameAsText(exe, new CompareRequest { ModelA = "meta-llama/Llama-3.1-405B-Instruct", ModelB = A }, ["meta-llama/Llama-3.1-405B-Instruct", A]);
        Assert.Equal(A, s.Columns[0].Name);
        Assert.True(s.OrderChanged);
    }

    [LiveEngineFact("built")]
    public async Task Raw_values_equal_diff_json()
    {
        var exe = LiveEngines.Require("built");
        var json = await RealEngine.TextAsync(exe, [.. RealEngine.PinnedArgs, "diff", "--json", "--", A, B]);
        using var raw = JsonDocument.Parse(json);
        using var runner = new LlmFitRunner(exe);
        var s = await CompareLoader.LoadAsync(new LlmFitClient(runner), new CompareRequest { ModelA = A, ModelB = B }, RealEngine.Pinned);
        Assert.Equal(CompareStateKind.Ready, s.Kind);
        var models = raw.RootElement.GetProperty("models");
        Assert.Equal(models.GetArrayLength(), s.Columns.Count);
        for (var i = 0; i < models.GetArrayLength(); i++)
        {
            var m = models[i];
            Assert.Equal(m.GetProperty("model").GetProperty("name").GetString(), s.Columns[i].Name);
            string Detail(string label) => s.DetailRows.Single(r => r.Label == label).Cells[i].Text;
            Assert.Equal(m.GetProperty("effective_context_length").GetRawText() + " tokens", Detail("Effective context"));
            Assert.Equal(m.GetProperty("usable_context").GetRawText() + " tokens", Detail("Usable context"));
            Assert.Equal(m.GetProperty("best_quant").GetString(), s.Rows.Single(r => r.Label == "Best Quant").Cells[i].Text);
            Assert.Equal(m.GetProperty("estimate_confidence").GetString(), Detail("Estimate confidence"));
        }
    }

    [LiveEngineFact("built")]
    public async Task Unknown_model_shows_llmfits_not_found_message()
    {
        var exe = LiveEngines.Require("built");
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
        // fit --json prints the backend's display label from the same hardware overrides as diff.
        var fit = await RealEngine.TextAsync(exe, [.. RealEngine.PinnedArgs, "fit", "--limit=1", "--json"]);
        using var fitDoc = JsonDocument.Parse(fit);
        var backend = fitDoc.RootElement.GetProperty("system").GetProperty("backend").GetString();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var text = await RealEngine.TextAsync(exe, [.. RealEngine.PinnedArgs, "diff", .. diffArgs]);
            using var runner = new LlmFitRunner(exe);
            var s = await CompareLoader.LoadAsync(new LlmFitClient(runner), request, RealEngine.Pinned);
            try
            {
                Check(text, s);
                Assert.Equal(backend, s.System.Single(row => row.Label == "Backend").Value);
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
        var metricRows = lines.SkipWhile(l => l != header).Skip(2).TakeWhile(l => l.Length > 0)
            .Select(line => Regex.Split(line, @"\s{2,}")).ToArray();
        Assert.NotEmpty(metricRows);
        Assert.Equal(metricRows.Select(cells => cells[0]), s.Rows.Select(row => row.Label));
        for (var rowIndex = 0; rowIndex < metricRows.Length; rowIndex++)
        {
            var row = s.Rows[rowIndex];
            var cells = metricRows[rowIndex].Skip(1).ToList();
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
