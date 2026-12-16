using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Settings;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>Save and Browse in Settings with a path on a network drive that does not answer.</summary>
public sealed class PathCheckTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static PathCheck Check(SlowFolder folders) =>
        new(folders, path => LlamaCppSetting.Validate(path, _ => true), PathCheck.FolderNoAnswer);

    [Fact]
    public async Task AFolderThatDoesNotAnswer_DoesNotHoldTheWindow()
    {
        using var gate = new FolderGate();
        var check = Check(new SlowFolder(2, Long, gate.Ask));
        var waiting = await Soon.ReturnsAsync(() => check.RunAsync(() => @"C:\a"));
        Assert.False(waiting.IsCompleted);
        gate.Open();
        Assert.Equal(ValidationOutcome.Ok(@"C:\a"), await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AfterTheTime_TheBoxGetsOnePlainSentence()
    {
        using var gate = new FolderGate();
        var check = Check(new SlowFolder(2, TimeSpan.FromMilliseconds(100), gate.Ask));
        Assert.Equal(ValidationOutcome.Fail(PathCheck.FolderNoAnswer), await Soon.AnswersAsync(() => check.RunAsync(() => @"C:\a")));
    }

    [Fact]
    public async Task ALateAnswerForAnOldText_ChangesNothing()
    {
        using var gate = new FolderGate(); // holds the first only
        var box = @"C:\a";
        var check = Check(new SlowFolder(4, Long, gate.Ask));
        var first = await Soon.ReturnsAsync(() => check.RunAsync(() => Volatile.Read(ref box)));
        await GetModels.Wait.UntilAsync(() => gate.Asked == 1);

        Volatile.Write(ref box, @"C:\b");
        Assert.Equal(ValidationOutcome.Ok(@"C:\b"), await Soon.AnswersAsync(() => check.RunAsync(() => Volatile.Read(ref box))));
        Volatile.Write(ref box, @"C:\a"); // back to the first text, but that was saved as B since
        gate.Open();
        Assert.Null(await first.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task ATextTypedMeanwhile_IsNotSavedAndNotReplaced()
    {
        using var gate = new FolderGate();
        var box = @"C:\a";
        var check = Check(new SlowFolder(4, Long, gate.Ask));
        var waiting = await Soon.ReturnsAsync(() => check.RunAsync(() => Volatile.Read(ref box)));
        Volatile.Write(ref box, @"C:\a\more");
        gate.Open();
        Assert.Null(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Clear_IsImmediate_AlsoWhenEveryPlaceIsTaken()
    {
        using var gate = new FolderGate { Holds = 0 };
        var box = @"C:\a";
        var folders = new SlowFolder(1, Long, gate.Ask);
        var check = Check(folders);
        var waiting = await Soon.ReturnsAsync(() => check.RunAsync(() => Volatile.Read(ref box)));
        Assert.Equal(0, folders.Free);

        Volatile.Write(ref box, "");
        var clear = check.RunAsync(() => Volatile.Read(ref box));
        Assert.True(clear.IsCompletedSuccessfully);
        Assert.Equal(ValidationOutcome.Ok(null), await clear);

        gate.Open();
        Assert.Null(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AfterResetAllOrLeavingThePage_TheAnswerNoLongerCounts()
    {
        using var gate = new FolderGate();
        var check = Check(new SlowFolder(1, Long, gate.Ask));
        var waiting = await Soon.ReturnsAsync(() => check.RunAsync(() => @"C:\a"));
        check.Forget();
        gate.Open();
        Assert.Null(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task TheAnswersOfTheRealChecks_StayAsTheyWere()
    {
        var folders = new SlowFolder();
        var folder = AppContext.BaseDirectory.TrimEnd('\\');
        var missing = Path.Combine(folder, "no such folder");
        var llamaCpp = new PathCheck(folders, path => LlamaCppSetting.Validate(path), PathCheck.FolderNoAnswer);
        Assert.Equal(LlamaCppSetting.Validate(folder), await llamaCpp.RunAsync(() => folder));
        Assert.Equal(LlamaCppSetting.Validate(missing), await llamaCpp.RunAsync(() => missing));
        Assert.StartsWith("Folder not found", (await llamaCpp.RunAsync(() => missing))!.Error);
        var models = new PathCheck(folders, path => SettingsValidator.ValidateCustomModelsFile(path), PathCheck.FileNoAnswer);
        Assert.Equal(SettingsValidator.ValidateCustomModelsFile(missing), await models.RunAsync(() => missing));
    }
}
