using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>The question before a download replaces a file, is too big, or is only a helper file. The fake llmfit prints
/// llmfit's lines and puts a file in place the way llmfit does: first "X.gguf.part", then moved over "X.gguf".</summary>
[Collection(ProcessCollection.Name)]
public sealed class DownloadQuestionTests : IDisposable
{
    private const string Name = "model-Q4_K_M.gguf";
    private readonly FakeEngine _fake = new();
    private readonly EngineHost _host;
    private readonly GetModelsSession _session;
    private readonly string _models;

    public DownloadQuestionTests()
    {
        _models = Directory.CreateDirectory(Path.Combine(_fake.Dir, "models")).FullName;
        _host = _fake.Host();
        _session = new GetModelsSession(_host, new TestNetwork(), new RecordingTerminal()) { ModelsDir = _models };
    }

    public void Dispose()
    {
        _host.Dispose();
        _fake.Dispose();
    }

    private string Model(string name) => Path.Combine(_models, name);

    private int Runs => _fake.LogLines().Count(l => l.StartsWith("ARGS", StringComparison.Ordinal));

    private DownloadState Download => _session.State.Download;

    /// <summary>llmfit's lines up to "Downloading ...", then the file, then the end.</summary>
    private void Plays(string lines, string name = Name, int beforeFile = 0, string size = "0.4 GB", string? folder = null) => _fake.Scenario(new
    {
        log = _fake.LogFile,
        steps = new object[]
        {
            new { @out = $"Fetching available files from a/b...\n{lines}\nDownloading {name} ({size}) to {folder ?? _models}\n" },
            new { sleep_ms = beforeFile },
            new { save = new { path = Model(name), text = "new" } },
            new { @out = $"\n\n\u2713 Download complete!\n  Saved to: {Model(name)}\n" },
        },
        exit = 0,
    });

    private async Task<DownloadState> RunAsync(DownloadRequest? request = null)
    {
        await _session.StartDownloadAsync(request ?? new DownloadRequest { Model = "a/b" });
        await Wait.UntilAsync(() => Download.Phase != TaskPhase.Running);
        return Download;
    }

    [Theory]
    [InlineData(true)] // a file so small that llmfit is at its end before the app has read its first line
    [InlineData(false)]
    public async Task AFileWithThisName_IsNotTouched_UntilYes(bool faster)
    {
        File.WriteAllText(Model(Name), "old");
        Plays("Selected model-Q4_K_M.gguf (0.4 GB) for 16 GB memory budget\n", beforeFile: faster ? 0 : 3000);
        if (faster) _session.Changed += () => { if (Download.Log.Count > 0) SpinWait.SpinUntil(() => !_host.Long.IsRunning, 10_000); };
        var question = (await RunAsync()).Question;
        Assert.Equal($"{Name} is already in {_models}. Download it again and replace it?", question!.Text);
        Assert.Equal(("Replace this file?", "Replace", "Keep the file"), (question.Title, question.Yes, question.No));
        Assert.Equal("old", File.ReadAllText(Model(Name)));
        Assert.Null(_host.Long.BusyKind);

        await _session.AnswerDownloadAsync(question, yes: false);
        Assert.Equal((TaskPhase.Cancelled, "Nothing was changed."), (Download.Phase, Download.Message));
        Assert.Equal([Model(Name)], Directory.GetFiles(_models)); // no .part either
        Assert.Equal("old", File.ReadAllText(Model(Name)));

        question = (await RunAsync()).Question;
        await _session.AnswerDownloadAsync(question!, yes: true);
        await Wait.UntilAsync(() => Download.Phase == TaskPhase.Done);
        Assert.Equal("new", File.ReadAllText(Model(Name)));
        Assert.Equal(3, Runs);
    }

    [Fact]
    public async Task TheNormalDownload_AsksNothing_AndLeavesTheOtherModelsFree()
    {
        File.WriteAllText(Model("other.gguf"), "other");
        Plays("Selected model-Q4_K_M.gguf (0.4 GB) for 16 GB memory budget\n", beforeFile: 1500);
        await Wait.Started(_session.StartDownloadAsync(new DownloadRequest { Model = "a/b" }));
        await Wait.UntilAsync(() => Download.Log.Any(l => l.StartsWith("Downloading ", StringComparison.Ordinal)));
        Assert.Equal(TaskPhase.Running, Download.Phase);
        File.Delete(Model("other.gguf")); // nothing is held any more
        await Wait.UntilAsync(() => Download.Phase == TaskPhase.Done);
        Assert.Null(Download.Question);
        Assert.Equal(1, Runs);
    }

    [Fact]
    public async Task ATypedBudget_IsNamedAsTyped()
    {
        Plays("Warning: No quantization fits within 0 GB. Downloading smallest: m.gguf (0.4 GB)\n\n", "m.gguf", beforeFile: 3000, size: "0.4 GB"); // llmfit rounds it
        var question = (await RunAsync(new DownloadRequest { Model = "a/b", Budget = 0.1 })).Question;
        Assert.Equal("llmfit found no file that fits a memory budget of 0.1 GB. It would download m.gguf (0.4 GB). Download it anyway?", question!.Text);
    }

    [Fact]
    public async Task TooBigForTheBudget_IsAskedWithTheWholeSize()
    {
        Plays("Warning: No quantization fits within 4 GB. Downloading smallest: m-00003-of-00003.gguf (1.0 GB)\n\n" +
              "Detected sharded model: 3 parts (total 41.0 GB)\n  [1/3] m-00001-of-00003.gguf (20.0 GB)\n" +
              "  [2/3] m-00002-of-00003.gguf (20.0 GB)\n  [3/3] m-00003-of-00003.gguf (1.0 GB)\n",
            "m-00001-of-00003.gguf", beforeFile: 3000, size: "41.0 GB");
        var question = (await RunAsync()).Question;
        Assert.Equal("llmfit found no file that fits a memory budget of 4 GB. It would download m-00001-of-00003.gguf (41.0 GB in 3 parts). " +
            "Download it anyway?", question!.Text);
        Assert.Empty(Directory.GetFiles(_models));

        // Some parts are there by now: that was not answered yet.
        File.WriteAllText(Model("m-00001-of-00003.gguf"), "");
        File.WriteAllText(Model("m-00002-of-00003.gguf"), "");
        await _session.AnswerDownloadAsync(question, yes: true);
        await Wait.UntilAsync(() => Download.Question is not null);
        Assert.Equal($"The download has 3 files, and 2 files with the same names are already in {_models}, for example m-00001-of-00003.gguf. Download them again and replace them?",
            Download.Question!.Text);
    }

    [Fact]
    public async Task OnlyThePictureHelper_IsAsked_UnlessItWasChosen_AndIsNeverTheModelToRun()
    {
        Plays("Selected mmproj-F16.gguf (1.0 GB) for 4 GB memory budget\n", "mmproj-F16.gguf", beforeFile: 1000, size: "1.0 GB");
        var question = (await RunAsync()).Question;
        Assert.Equal("llmfit chose mmproj-F16.gguf (1.0 GB). This is only the helper file for pictures, it cannot run on its own. " +
            "To get the model, type a quantization, for example Q4_K_M. Download it anyway?", question!.Text);

        var chosen = await RunAsync(new DownloadRequest { Model = "a/b", Quant = "mmproj-F16" });
        Assert.Equal(TaskPhase.Done, chosen.Phase);
        Assert.Null(chosen.RunTarget);
    }

    [Fact]
    public async Task ANameKnownFromListFiles_IsAskedBeforeLlmfitStarts()
    {
        File.WriteAllText(Model("m-Q8_0-00002-of-00002.gguf"), "old");
        _fake.Scenario(new
        {
            log = _fake.LogFile,
            steps = new object[] { new { @out = "\nAvailable GGUF files in a/b:\nFilename   Size\n------------\nm-Q4_K_M.gguf   2.0 GB\n" +
                "Q8/m-Q8_0-00001-of-00002.gguf   20.0 GB\nQ8/m-Q8_0-00002-of-00002.gguf   1.0 GB\n" } },
            exit = 0,
        });
        await _session.ListFilesAsync("a/b");
        await Wait.UntilAsync(() => _session.State.Files.Phase == TaskPhase.Done);
        var question = (await RunAsync(new DownloadRequest { Model = "a/b", Quant = "q8_0" })).Question;
        Assert.Equal($"m-Q8_0-00002-of-00002.gguf is already in {_models}. Download it again and replace it?", question!.Text);
        Assert.Equal(1, Runs); // only the list
    }

    [Fact]
    public async Task AFolderInAnotherSpelling_IsTheSameFolder_SoYesReplacesTheFile()
    {
        File.WriteAllText(Model(Name), "old");
        var typed = _models.Replace('\\', '/') + "/sub/../";
        _session.ModelsDir = typed;
        Plays("", beforeFile: 1000, folder: typed);
        var question = (await RunAsync()).Question;
        Assert.Equal($"{Name} is already in {_models}. Download it again and replace it?", question!.Text);
        await _session.AnswerDownloadAsync(question, yes: true);
        await Wait.UntilAsync(() => Download.Phase != TaskPhase.Running);
        Assert.Equal(TaskPhase.Done, Download.Phase);
        Assert.Equal("new", File.ReadAllText(Model(Name)));
    }

    [Fact]
    public async Task AfterCancel_ALateYesStartsNothing()
    {
        File.WriteAllText(Model(Name), "old");
        Plays("", beforeFile: 3000);
        var question = (await RunAsync()).Question;
        _session.CancelDownload();
        Assert.Equal((TaskPhase.Cancelled, "Nothing was changed."), (Download.Phase, Download.Message));
        await _session.AnswerDownloadAsync(question!, yes: true);
        Assert.Equal((TaskPhase.Cancelled, 1), (Download.Phase, Runs));
        Assert.Equal("old", File.ReadAllText(Model(Name)));
    }

    [Fact]
    public async Task CancelOrANewDownload_IsANo()
    {
        File.WriteAllText(Model(Name), "old");
        Plays("", beforeFile: 3000);
        var first = (await RunAsync()).Question;
        var second = (await RunAsync()).Question;
        await _session.AnswerDownloadAsync(first!, yes: true); // the page has a newer one
        Assert.Same(second, Download.Question);
        Assert.Equal(2, Runs);
        Assert.Equal("old", File.ReadAllText(Model(Name)));
    }

    [Fact]
    public async Task AFolderThatDoesNotAnswer_StartsNothing()
    {
        using var gate = new FolderGate();
        var session = new GetModelsSession(_host, new TestNetwork(), new RecordingTerminal(), new SlowFolder(4, TimeSpan.FromMilliseconds(100), gate.Ask))
            { ModelsDir = _models };
        Plays("");
        Assert.False((await session.StartDownloadAsync(new DownloadRequest { Model = "a/b" })).Started);
        Assert.Equal(GetModelsSession.SaveNoAnswer, session.State.DownloadNotice);
        Assert.Equal((TaskPhase.Idle, 0), (session.State.Download.Phase, Runs));
        gate.Open();
    }

    /// <summary>The line above a list of files says that a part of a file name will do: it reaches llmfit as typed.</summary>
    [Fact]
    public async Task APartOfAFileName_InQuantization_ReachesLlmfitAsTyped()
    {
        Plays("");
        var download = await RunAsync(new DownloadRequest { Model = "a/b", Quant = " Model-q4_K_M.gg " });
        Assert.Equal(TaskPhase.Done, download.Phase);
        Assert.Contains(_fake.LogLines(), l => l.StartsWith("ARGS", StringComparison.Ordinal) && l.Contains("--quant=Model-q4_K_M.gg"));
    }
}
