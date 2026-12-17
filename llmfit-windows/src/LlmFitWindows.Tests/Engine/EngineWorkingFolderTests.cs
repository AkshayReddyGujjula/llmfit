using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>The folder llmfit runs in: the temporary folder, or another one when that is not there.</summary>
[Collection(ProcessCollection.Name)]
public sealed class EngineWorkingFolderTests
{
    private static string SystemJson => Path.Combine(TestPaths.RealFixtures, "system.json");

    [Fact]
    public async Task TheTemporaryFolder_WhenItIsThere()
    {
        using var fake = new FakeEngine();
        File.Copy(SystemJson, Path.Combine(fake.Dir, "only-here.json"));
        fake.Scenario(new { steps = new object[] { new { out_file = "only-here.json" } }, exit = 0 });
        var r = await SystemWithTemp(fake, fake.Dir);
        Assert.True(r.IsOk, r.Message);
    }

    [Fact]
    public async Task AMissingTemporaryFolder_DoesNotStopLlmfit()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        var missing = Path.Combine(fake.Dir, "not-there");
        for (var start = 0; start < 2; start++)
        {
            var r = await SystemWithTemp(fake, missing);
            Assert.True(r.IsOk, r.Message);
        }
    }

    private static async Task<LlmFitResult<SystemDocument>> SystemWithTemp(FakeEngine fake, string temp)
    {
        EngineProcess.TempFolderForTests = temp;
        try
        {
            using var runner = fake.Runner();
            return await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        }
        finally
        {
            EngineProcess.TempFolderForTests = null;
        }
    }
}
