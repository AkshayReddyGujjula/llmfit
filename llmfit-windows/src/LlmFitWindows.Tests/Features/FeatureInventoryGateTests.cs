using LlmFitWindows.Core;
using LlmFitWindows.Core.Features;
using LlmFitWindows.Tests.TestSupport;
using Xunit.Abstractions;

namespace LlmFitWindows.Tests.Features;

/// <summary>
/// Gate 6: every "app" row of docs\feature-inventory.md is declared by exactly its page's
/// <see cref="IPageFeatureSet"/> in Core\Features, and no page declares an id that is not an app row of that page.
/// Strict by default: an app row whose page has no feature set fails. A development run can set
/// LLMFIT_WINDOWS_GATE6=lenient; the strict test then shows as skipped (never silently green) and the lenient one
/// lists the undeclared rows. A release run (LLMFIT_WINDOWS_RELEASE=1) is always strict, whatever LLMFIT_WINDOWS_GATE6
/// says. What this gate proves is that the declarations match the table; it does not prove
/// that a page implements what it declares (the page tests and the UI walk do that).
/// </summary>
public sealed class FeatureInventoryGateTests(ITestOutputHelper output)
{
    public const string ModeVariable = "LLMFIT_WINDOWS_GATE6";

    public static bool IsLenient =>
        LenientFor(Environment.GetEnvironmentVariable(ModeVariable), LiveEngines.IsRelease);

    /// <summary>Lenient only when asked for and not a release run. A release run always runs the strict gate.</summary>
    public static bool LenientFor(string? modeValue, bool isRelease) =>
        !isRelease && string.Equals(modeValue?.Trim(), "lenient", StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("", false, false)]
    [InlineData("strict", false, false)]
    [InlineData("lenient", false, true)]
    [InlineData("LENIENT", false, true)]
    [InlineData("lenient", true, false)]
    [InlineData(null, true, false)]
    public void Gate6Mode_ReleaseAlwaysRunsStrict(string? modeValue, bool isRelease, bool expectedLenient) =>
        Assert.Equal(expectedLenient, LenientFor(modeValue, isRelease));

    [Fact]
    public void Inventory_IsWellFormed()
    {
        var rows = FeatureInventory.Read();
        var problems = FeatureInventory.FormatProblems(rows);
        Assert.True(problems.Count == 0, "feature-inventory.md:\n" + string.Join("\n", problems));
        Assert.Contains(rows, r => r.IsApp);
    }

    [Gate6Fact(lenient: false)]
    public void Gate6_FeatureSetsMatchTheInventory() => RunGate(strict: true);

    [Gate6Fact(lenient: true)]
    public void Gate6_Lenient_ListsPagesWithoutAFeatureSet() => RunGate(strict: false);

    private void RunGate(bool strict)
    {
        var rows = FeatureInventory.Read();
        var sets = PageFeatureSets.Discover();
        var problems = FeatureInventory.GateProblems(rows, sets, strict, out var notYet);

        output.WriteLine($"Feature sets found: {string.Join(", ", sets.Select(s => $"{s.GetType().Name} ({s.Page}, {s.FeatureIds.Count} ids)"))}");
        output.WriteLine(strict ? "Mode: strict (every page with app rows must declare them)." : "Mode: lenient (development only).");
        foreach (var page in notYet.GroupBy(r => r.Page))
            output.WriteLine($"Not declared yet, no {page.Key} feature set: {string.Join(", ", page.Select(r => r.Id))}");

        Assert.True(problems.Count == 0, "Gate 6:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void Discovery_FindsPublicAndInternalSets_AndSkipsAbstractOnes()
    {
        var sets = PageFeatureSets.Discover(typeof(FeatureInventoryGateTests).Assembly);
        Assert.Contains(sets, s => s is SampleHelpFeatures);
        Assert.Contains(sets, s => s is SampleInternalAboutFeatures);
        Assert.DoesNotContain(sets, s => s is SampleAbstractFeatures);
    }

    [Fact]
    public void Discovery_OverCore_ReturnsOnlyCoreTypes()
    {
        var sets = PageFeatureSets.Discover();
        Assert.All(sets, s => Assert.Same(typeof(IPageFeatureSet).Assembly, s.GetType().Assembly));
    }

    // The gate's own rules, on a small made-up inventory.

    private static readonly IReadOnlyList<InventoryRow> Rows = FeatureInventory.Parse(
    [
        "# test",
        FeatureInventory.Header,
        "|---|---|---|---|---|---|",
        "| cmd-fit | fit | command | app | Models | via `fit`. |",
        "| cmd-plan | plan | command | app | Plan | via `plan`. |",
        "| flag-plan-context | plan --context | flag | app | Plan | via `plan --context`. |",
        "| cmd-serve | serve | command | left-out | - | No servers. |",
        "",
        "| Other | table |",
    ]);

    private sealed class Set(AppPage page, params string[] ids) : IPageFeatureSet
    {
        public AppPage Page => page;
        public IReadOnlyCollection<string> FeatureIds => ids;
    }

    private static IReadOnlyList<string> Gate(bool allPages, params IPageFeatureSet[] sets) =>
        FeatureInventory.GateProblems(Rows, sets, allPages, out _);

    [Fact]
    public void Parse_ReadsOnlyTheFeatureTable()
    {
        Assert.Equal(["cmd-fit", "cmd-plan", "flag-plan-context", "cmd-serve"], Rows.Select(r => r.Id));
        Assert.Empty(FeatureInventory.FormatProblems(Rows));
    }

    [Fact]
    public void Passes_WhenEachPageDeclaresExactlyItsRows()
    {
        Assert.Empty(Gate(true, new Set(AppPage.Models, "cmd-fit"), new Set(AppPage.Plan, "cmd-plan", "flag-plan-context")));
    }

    [Fact]
    public void Fails_WhenAnAppRowIsMissingFromItsPage()
    {
        var p = Gate(false, new Set(AppPage.Models, "cmd-fit"), new Set(AppPage.Plan, "cmd-plan"));
        Assert.Contains(p, x => x.Contains("flag-plan-context", StringComparison.Ordinal) && x.Contains("no Plan feature set declares it", StringComparison.Ordinal));
    }

    [Fact]
    public void PageWithoutASet_IsListed_OrFailsWhenStrict()
    {
        Assert.Empty(FeatureInventory.GateProblems(Rows, [new Set(AppPage.Models, "cmd-fit")], allPages: false, out var notYet));
        Assert.Equal(["cmd-plan", "flag-plan-context"], notYet.Select(r => r.Id));
        Assert.Equal(2, Gate(true, new Set(AppPage.Models, "cmd-fit")).Count);
    }

    [Fact]
    public void Fails_WhenAPageDeclaresAnIdThatIsNotAnAppRow()
    {
        var p = Gate(false, new Set(AppPage.Models, "cmd-fit", "cmd-serve", "cmd-made-up"));
        Assert.Contains(p, x => x.Contains("cmd-serve", StringComparison.Ordinal) && x.Contains("left-out", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("cmd-made-up", StringComparison.Ordinal) && x.Contains("not in the inventory", StringComparison.Ordinal));
    }

    [Fact]
    public void Fails_WhenAnotherPageDeclaresTheRow()
    {
        var p = Gate(false, new Set(AppPage.Models, "cmd-fit", "cmd-plan"), new Set(AppPage.Plan, "flag-plan-context"));
        Assert.Contains(p, x => x.Contains("declares cmd-plan, which the inventory gives to Plan", StringComparison.Ordinal));
    }

    [Fact]
    public void Fails_OnTwoSetsForOnePage_OrAnIdDeclaredTwice()
    {
        var p = Gate(false, new Set(AppPage.Models, "cmd-fit"), new Set(AppPage.Models, "cmd-fit"));
        Assert.Contains(p, x => x.Contains("Page Models has 2 feature sets", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("cmd-fit is declared 2 times", StringComparison.Ordinal));
    }

    [Fact]
    public void FormatProblems_CatchesBadRows()
    {
        var rows = FeatureInventory.Parse(
        [
            FeatureInventory.Header,
            "|---|---|---|---|---|---|",
            "| cmd-x | x | flag | app | Models | r |",
            "| cmd-y | y | command | maybe | Models | r |",
            "| cmd-z | z | command | app | Nowhere | r |",
            "| cmd-w | w | command | left-out | Models | r |",
            "| cmd-w | w | command | app | Models | |",
            "| Cmd_V | v | command | app | Models | r |",
        ]);
        var p = FeatureInventory.FormatProblems(rows);
        Assert.Contains(p, x => x.Contains("kind flag ids start with flag-", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("not app or left-out", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("\"Nowhere\" is not an AppPage name", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("a left-out row has page \"-\"", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("Id cmd-w is used 2 times", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("the reason is empty", StringComparison.Ordinal));
        Assert.Contains(p, x => x.Contains("(Cmd_V): the id is not lower-case", StringComparison.Ordinal));
    }
}

public sealed class SampleHelpFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Help;
    public IReadOnlyCollection<string> FeatureIds => [];
}

internal sealed class SampleInternalAboutFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.About;
    public IReadOnlyCollection<string> FeatureIds => [];
}

public abstract class SampleAbstractFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Settings;
    public IReadOnlyCollection<string> FeatureIds => [];
}

/// <summary>The strict gate runs unless LLMFIT_WINDOWS_GATE6=lenient; the lenient listing runs only then. Whichever
/// is not running shows as skipped with the reason.</summary>
public sealed class Gate6FactAttribute : FactAttribute
{
    public Gate6FactAttribute(bool lenient)
    {
        if (lenient && !FeatureInventoryGateTests.IsLenient)
            Skip = $"Development mode only ({FeatureInventoryGateTests.ModeVariable}=lenient); the strict gate runs instead.";
        else if (!lenient && FeatureInventoryGateTests.IsLenient)
            Skip = $"Skipped: {FeatureInventoryGateTests.ModeVariable}=lenient is set, so the strict gate 6 did not run. Unset it for a real gate run.";
    }
}