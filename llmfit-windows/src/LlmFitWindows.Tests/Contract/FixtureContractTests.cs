using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>Gate 2: the parsers over every real fixture captured from the built engine.</summary>
public sealed class FixtureContractTests
{
    public static TheoryData<string> Ok => Fixtures.Names(exit: 0);

    public static TheoryData<string> JsonErrorDocs
    {
        get
        {
            var d = new TheoryData<string>();
            foreach (var f in Fixtures.Real.Where(f => f.Exit == 1 && f.Stdout is not null && f.Format == "json")) d.Add(f.Name);
            return d;
        }
    }

    [Fact]
    public void TheManifestCoversEverySafeCommand()
    {
        var kinds = Fixtures.Real.Select(f => f.Kind).ToHashSet();
        foreach (var k in new[]
                 {
                     "System", "HardwareList", "HardwareShow", "HardwarePath", "Doctor", "Fit", "List", "Search", "Info",
                     "Recommend", "Diff", "Plan", "Concurrency", "Storage", "HfSearch",
                 })
            Assert.Contains(k, kinds);
        Assert.All(Fixtures.Real, f => Assert.Equal("--no-dashboard", f.Args[0]));
        Assert.All(Fixtures.Real, f => Assert.Contains("--json", f.Args));
    }

    [Theory]
    [MemberData(nameof(Ok))]
    public void EverySuccessfulFixture_ParsesAndKeepsTheContract(string name)
    {
        var f = Fixtures.Get(name);
        var bytes = f.StdoutBytes;
        switch (f.Kind)
        {
            case "System":
                ContractChecks.System(Mirror(LlmFitParsers.System, bytes));
                break;
            case "HardwareList":
                ContractChecks.HardwareList(Mirror(LlmFitParsers.HardwareList, bytes));
                break;
            case "HardwareShow":
                ContractChecks.HardwareShow(Mirror(LlmFitParsers.HardwareShow, bytes));
                break;
            case "HardwarePath":
                ContractChecks.HardwarePath(Mirror(LlmFitParsers.HardwarePath, bytes));
                break;
            case "Doctor":
                ContractChecks.Doctor(LlmFitParsers.ParseBytes(LlmFitParsers.Doctor, bytes));
                break;
            case "Fit" or "Info" or "Recommend":
                ContractChecks.Fit(Mirror(LlmFitParsers.Fit, bytes));
                break;
            case "List" or "Search":
                ContractChecks.Catalog(Mirror(LlmFitParsers.Catalog, bytes));
                break;
            default:
                StageThreeContract.Check(f);
                break;
        }
    }

    [Theory]
    [MemberData(nameof(JsonErrorDocs))]
    public void ErrorDocuments_GiveKindAndMessage(string name)
    {
        var (kind, message) = LlmFitRunner.ReadErrorDocument(Fixtures.Bytes(name));
        Assert.False(string.IsNullOrWhiteSpace(kind));
        Assert.False(string.IsNullOrWhiteSpace(message));
    }

    [Fact]
    public void FitWithAndWithoutCodes_ReadTheSame()
    {
        var display = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Fixtures.Bytes("fit-n5")).Models!;
        var codes = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Fixtures.Bytes("fit-n5-codes")).Models!;
        Assert.Equal(display.Select(m => m.Name), codes.Select(m => m.Name));
        Assert.Equal(display.Select(m => m.Fit), codes.Select(m => m.Fit));
        Assert.Equal(display.Select(m => m.Mode), codes.Select(m => m.Mode));
        Assert.Equal(display.Select(m => m.RuntimeKind), codes.Select(m => m.RuntimeKind));
        Assert.Equal(display.Select(m => m.Score?.Text), codes.Select(m => m.Score?.Text));
        Assert.Contains(codes, m => m.FitLevel is "perfect" or "good" or "marginal" or "too_tight");
    }

    [Fact]
    public void TooTight_IsReadFromInfo()
    {
        var huge = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Fixtures.Bytes("info-huge")).Models!.Single();
        Assert.Equal("Too Tight", huge.FitLevel);
        Assert.Equal(FitLevel.TooTight, huge.Fit);
    }

    [Fact]
    public void Numbers_KeepLlmFitsExactText()
    {
        var m = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Fixtures.Bytes("fit-n5")).Models![0];
        using var doc = JsonDocument.Parse(Fixtures.Bytes("fit-n5"));
        var raw = doc.RootElement.GetProperty("models")[0];
        Assert.Equal(raw.GetProperty("score").GetRawText(), m.Score!.Value.Text);
        Assert.Equal(raw.GetProperty("score_components").GetProperty("context").GetRawText(), m.ScoreComponents!.Context!.Value.Text);
        Assert.EndsWith(".0", m.ScoreComponents.Context.Value.Text);
        var sys = LlmFitParsers.ParseBytes(LlmFitParsers.System, Fixtures.Bytes("system")).System!;
        Assert.Equal("-", LlmNumber.Show(sys.GpuAvailableGb));
    }

    [Fact]
    public void EmptySearch_IsAnEmptyList_NotAnError()
    {
        var rows = LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, Fixtures.Bytes("search-none"));
        Assert.Empty(rows);
    }

    [Fact]
    public void TrimmedList_IsMarked_AndValid()
    {
        var f = Fixtures.Get("list");
        Assert.True(f.Trimmed);
        Assert.Equal(20, LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, f.StdoutBytes).Count);
    }

    [Fact]
    public void Doctor_IsKeptExactly()
    {
        var bytes = Fixtures.Bytes("doctor");
        var r = LlmFitParsers.ParseBytes(LlmFitParsers.Doctor, bytes);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(bytes), r.Markdown);
    }

    [Fact]
    public void Fixtures_HoldNoPersonalData()
    {
        var user = Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var machine = Environment.MachineName;
        foreach (var file in Directory.EnumerateFiles(TestPaths.RealFixtures))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain(@"\Users\" + user, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"\\Users\\" + user, text, StringComparison.OrdinalIgnoreCase);
            if (machine.Length > 3) Assert.DoesNotContain(machine, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Parses, then checks every value against the raw JSON and that no key is dropped.</summary>
    internal static T Mirror<T>(OutputParser<T> parser, byte[] bytes)
    {
        var value = LlmFitParsers.ParseBytes(parser, bytes);
        using var doc = JsonDocument.Parse(bytes);
        var unmapped = WireMirror.Compare(doc.RootElement, value).Distinct().ToList();
        Assert.True(unmapped.Count == 0, "keys llmfit printed that the wire types drop: " + string.Join(", ", unmapped));
        return value;
    }
}
