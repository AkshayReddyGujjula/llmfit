using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>The top pick cards: the face shows llmfit's values, and Details keeps every value the old card had.</summary>
public sealed class PickCardTests
{
    private static ModelRowView Row(string json) => ModelRowView.FromFit(LlmFitParsers.ParseBytes(LlmFitParsers.Fit,
        Encoding.UTF8.GetBytes("{\"models\":[" + json + "]}")).Models![0]);

    [Fact]
    public void Every_value_llmfit_printed_for_a_pick_is_on_the_card_or_in_its_details()
    {
        var bytes = File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, "fit-n5.json"));
        using var raw = JsonDocument.Parse(bytes);
        var rows = ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bytes));
        var i = 0;
        foreach (var m in raw.RootElement.GetProperty("models").EnumerateArray())
        {
            var card = PickCardView.From(rows[i++]);
            string N(string key) => m.GetProperty(key).GetRawText();
            string S(string key) => m.GetProperty(key).GetString()!;
            string Fact(string label) => card.Facts.Single(f => f.Label == label).Value;

            Assert.Equal(S("name"), card.Owner + "/" + card.Title);
            Assert.Equal(N("estimated_tps") + " tok/s", card.Speed);
            Assert.Equal(S("estimate_confidence_label"), card.SpeedBasis);
            Assert.Equal($"Needs {N("memory_required_gb")} of {N("memory_available_gb")} GB memory", card.MemoryText);
            Assert.Equal(m.GetProperty("memory_required_gb").GetDouble(), card.MemoryNeeded);
            Assert.Equal(m.GetProperty("memory_available_gb").GetDouble(), card.MemoryAvailable);
            Assert.Contains(S("category"), card.SubLine, StringComparison.Ordinal);

            Assert.Equal(S("name"), Fact("Full name"));
            Assert.Equal(N("score"), Fact("Score"));
            Assert.Equal(S("parameter_count"), Fact("Size"));
            Assert.Equal(S("run_mode_label"), Fact("Mode"));
            Assert.Equal(N("utilization_pct") + "%", Fact("Memory used"));
            Assert.Equal(S("best_quant"), Fact("Quant"));
            Assert.Equal(rows[i - 1].Context, Fact("Context"));
            Assert.Equal(S("runtime_label"), Fact("Runtime"));
            Assert.Equal(N("disk_size_gb") + " GB", Fact("Disk space"));
            Assert.Equal(S("provider"), Fact("Maker"));
            Assert.Equal(S("release_date"), Fact("Released"));
        }
        Assert.Equal(5, i);
    }

    [Theory]
    [InlineData("deepseek-ai/DeepSeek-R1", "deepseek-ai", "DeepSeek-R1")]
    [InlineData("no-owner", "", "no-owner")]
    [InlineData("a/b/c", "a", "b/c")]
    [InlineData("/odd", "", "/odd")]
    [InlineData("odd/", "", "odd/")]
    public void The_name_splits_into_owner_and_title(string name, string owner, string title) =>
        Assert.Equal((owner, title), PickCardView.Split(name));

    [Fact]
    public void A_measured_speed_says_so_once_and_keeps_llmfits_tick()
    {
        var card = PickCardView.From(Row("""{"name":"a/b","estimated_tps":7.0,"measured_tps":{"tok_s":9.4},"estimate_confidence_label":"measured (this machine)"}"""));
        Assert.Equal("9.4 tok/s " + ModelRowView.MeasuredMark, card.Speed);
        Assert.Equal("measured (this machine)", card.SpeedBasis);
        Assert.DoesNotContain("estimated", card.AccessibleName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Missing_values_show_a_dash_and_no_bar()
    {
        var card = PickCardView.From(Row("""{"name":"solo","provider":"Maker"}"""));
        Assert.Equal("solo", card.Title);
        Assert.Equal("Maker", card.Owner);
        Assert.Equal("-", card.Speed);
        Assert.Equal("", card.SpeedBasis);
        Assert.Equal("-", card.MemoryText);
        Assert.False(card.HasBar);
        Assert.Equal("-", card.Facts.Single(f => f.Label == "Score").Value);
    }

    // ----- the plain words -----

    [Fact]
    public void Every_explanation_is_there_short_and_plain()
    {
        Assert.True(PlainWords.All.Count >= 10);
        foreach (var w in PlainWords.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(w.Term));
            Assert.False(string.IsNullOrWhiteSpace(w.Text));
            Assert.DoesNotContain('\u2014', w.Term + w.Text);
            Assert.DoesNotContain('\u2013', w.Term + w.Text);
            Assert.True(w.Text.Length <= 420, $"{w.Term}: {w.Text.Length} characters");
        }
        Assert.Equal(PlainWords.All.Count, PlainWords.All.Select(w => w.Term).Distinct().Count());
    }

    /// <summary>The fit explanation names llmfit's limits; every fit level in the real output keeps to them.</summary>
    [Fact]
    public void The_fit_explanation_matches_llmfits_own_verdicts()
    {
        var rows = ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit,
            File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, "fit-n5.json"))));
        Assert.NotEmpty(rows);
        foreach (var r in rows)
        {
            var used = r.Source!.UtilizationPct!.Value.Value;
            var limit = r.Fit switch { FitLevel.Perfect => 60.0, FitLevel.Good => 85.0, FitLevel.Marginal => 98.0, _ => double.MaxValue };
            Assert.True(used <= limit, $"{r.Name}: {r.FitText} at {used}%");
        }
        foreach (var limit in new[] { "60%", "85%", "98%" }) Assert.Contains(limit, PlainWords.Fit.Text, StringComparison.Ordinal);
    }
}
