using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>The list under Model file: a folder that gives no answer is not an empty folder.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ModelListAnswerTests
{
    [Fact]
    public async Task AFolderThatHangs_IsReportedInTime()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        using var gate = new FolderGate();
        var slow = new SlowFolder(4, TimeSpan.FromMilliseconds(100), gate.Ask);
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal(), new SlowFolder(), null, slow) { ModelsDir = fake.Dir };
        var (files, problem) = await session.ListModelsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(files);
        Assert.Equal(GetModelsSession.ModelsNoAnswer, problem);
        gate.Open();
    }

    [Fact]
    public async Task ADriveThatIsGone_IsNoAnswer_AMissingFolderIsEmpty()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        var gone = "ZYXWVUTSRQPONMLKJIHGFED".First(letter => !Directory.Exists($@"{letter}:\"));
        session.ModelsDir = $@"{gone}:\models";
        Assert.Equal(GetModelsSession.ModelsNoAnswer, (await session.ListModelsAsync()).Problem);
        session.ModelsDir = Path.Combine(fake.Dir, "not-there-yet");
        Assert.Null((await session.ListModelsAsync()).Problem);
    }
}
