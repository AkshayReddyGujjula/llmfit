using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

[Collection(ProcessCollection.Name)]
public sealed class EngineProbeTests
{
    [Fact]
    public async Task Ready_WhenVersionIsTheMinimum()
    {
        using var fake = new FakeEngine().Fixtures().Version("llmfit 1.1.22");
        var s = await EngineProbe.CheckAsync(FakeEngine.Exe);
        Assert.Equal(EngineState.Ready, s.State);
        Assert.Equal("1.1.22", s.Version!.ToString());
        Assert.Equal("llmfit 1.1.22", s.VersionText);
        Assert.Equal("", s.Message);
        Assert.True(s.IsReady);
    }

    [Fact]
    public async Task Ready_WhenNewer_WithASuffix()
    {
        using var fake = new FakeEngine().Fixtures().Version("llmfit 1.2.0-dev+abc");
        var s = await EngineProbe.CheckAsync(FakeEngine.Exe);
        Assert.Equal(EngineState.Ready, s.State);
    }

    [Fact]
    public async Task TooOld_WhenOlder()
    {
        using var fake = new FakeEngine().Fixtures().Version("llmfit 1.1.21");
        var s = await EngineProbe.CheckAsync(FakeEngine.Exe);
        Assert.Equal(EngineState.TooOld, s.State);
        Assert.Contains("1.1.21", s.Message);
        Assert.Contains(ProductInfo.MinimumEngineVersion, s.Message);
    }

    [Fact]
    public async Task Broken_WhenNoVersionIsPrinted()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = "hello\n" } }, exit = 0 });
        var s = await EngineProbe.CheckAsync(FakeEngine.Exe);
        Assert.Equal(EngineState.Broken, s.State);
    }

    [Fact]
    public async Task Broken_WhenItFails_WithItsOwnText()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { err = "some dll is missing\n" } }, exit = 3 });
        var s = await EngineProbe.CheckAsync(FakeEngine.Exe);
        Assert.Equal(EngineState.Broken, s.State);
        Assert.Contains("some dll is missing", s.Message);
    }

    [Fact]
    public async Task Broken_WhenItHangs_AndNothingIsLeftRunning()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } } });
        var s = await EngineProbe.CheckAsync(FakeEngine.Exe, TimeSpan.FromSeconds(2));
        Assert.Equal(EngineState.Broken, s.State);
        Assert.True(FakeEngine.WaitGone(fake.LoggedPids("PID")[0], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Missing_WhenThereIsNoFile()
    {
        var path = Path.Combine(TestPaths.Scratch, "missing", "llmfit.exe");
        var s = await EngineProbe.CheckAsync(path);
        Assert.Equal(EngineState.Missing, s.State);
        Assert.Contains(path, s.Message);
    }

    [Fact]
    public async Task Broken_WhenTheFileIsNotAProgram()
    {
        var path = Path.Combine(TestPaths.Scratch, "text-" + Guid.NewGuid().ToString("N")[..6] + ".exe");
        File.WriteAllText(path, "not a program");
        var s = await EngineProbe.CheckAsync(path);
        Assert.Equal(EngineState.Broken, s.State);
    }

    [Fact]
    public void Locator_UsesTheOverrideVariable_ElseTheEngineFolder()
    {
        var old = Environment.GetEnvironmentVariable(EngineLocator.OverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(EngineLocator.OverrideVariable, null);
            Assert.Equal(Path.Combine(@"C:\Apps\X", "engine", "llmfit.exe"), EngineLocator.Resolve(@"C:\Apps\X"));
            Environment.SetEnvironmentVariable(EngineLocator.OverrideVariable, "\"" + FakeEngine.Exe + "\"");
            Assert.Equal(FakeEngine.Exe, EngineLocator.Resolve(@"C:\Apps\X"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineLocator.OverrideVariable, old);
        }
    }
}

public sealed class EngineVersionTests
{
    [Theory]
    [InlineData("llmfit 1.1.22", 1, 1, 22, "")]
    [InlineData("llmfit 1.10.3-beta.1", 1, 10, 3, "-beta.1")]
    [InlineData("2.0", 2, 0, 0, "")]
    public void Parses(string text, int major, int minor, int patch, string suffix) =>
        Assert.Equal(new EngineVersion(major, minor, patch, suffix), EngineVersion.TryParse(text));

    [Theory]
    [InlineData("")]
    [InlineData("llmfit")]
    [InlineData(null)]
    public void NoVersion(string? text) => Assert.Null(EngineVersion.TryParse(text));

    [Fact]
    public void ComparesNumerically_NotAsText()
    {
        Assert.True(EngineVersion.TryParse("1.1.100")! > EngineVersion.TryParse("1.1.22")!);
        Assert.True(EngineVersion.TryParse("1.2.0")! > EngineVersion.TryParse("1.1.99")!);
        Assert.True(EngineVersion.TryParse("1.1.22-dev")! >= EngineVersion.TryParse("1.1.22")!);
    }
}
