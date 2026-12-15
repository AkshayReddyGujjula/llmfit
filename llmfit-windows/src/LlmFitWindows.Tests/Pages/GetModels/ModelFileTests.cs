using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>"Model file" takes the name the user downloaded: llmfit always gets the full path of the file it means.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ModelFileTests : IDisposable
{
    private readonly FakeEngine _fake = new();
    private readonly string _models;

    public ModelFileTests()
    {
        _models = Path.Combine(_fake.Dir, "my models");
        _fake.Scenario(new { log = _fake.LogFile, steps = Array.Empty<object>(), exit = 0 });
    }

    public void Dispose() => _fake.Dispose();

    private string Add(string name)
    {
        var path = Path.Combine(_models, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    /// <summary>The last argument llmfit got from Start server, and the one from Chat.</summary>
    private async Task<(string? Server, string? Chat, string? Notice)> RunBothAsync(string typed)
    {
        using var host = _fake.Host();
        var terminal = new RecordingTerminal();
        var session = new GetModelsSession(host, new TestNetwork(), terminal) { ModelsDir = _models };
        if ((await session.StartServerAsync(new RunRequest { Model = typed })).Started)
            await Wait.UntilAsync(() => !session.State.ServerRunning);
        var notice = session.State.ServerNotice;
        if ((await session.OpenChatAsync(new RunRequest { Model = typed })).Opened) terminal.Sessions[0].Complete();
        return (_fake.LogLines().LastOrDefault(l => l.StartsWith("ARGS", StringComparison.Ordinal))?.Split('|')[^1],
            terminal.Opened.SingleOrDefault()?.Arguments.Split("\" \"")[^1].TrimEnd('"'), notice);
    }

    [Theory]
    [InlineData("Qwen2.5-0.5B-Instruct-GGUF")] // the name the user downloaded
    [InlineData("Qwen/Qwen2.5-0.5B-Instruct-GGUF")]
    [InlineData("Qwen2.5-0.5B-Instruct")]
    [InlineData("qwen2.5-0.5b-instruct-q8_0.gguf")] // the file name, as llmfit lists it
    [InlineData("qwen2.5-0.5b-instruct-q8_0")]
    public async Task EveryNameOfADownloadedModel_GivesLlmfitItsFullPath(string typed)
    {
        Add("Other-7B-Q4_K_M.gguf");
        var file = Add("qwen2.5-0.5b-instruct-q8_0.gguf");

        var (server, chat, _) = await RunBothAsync(typed);

        Assert.Equal(file, server);
        Assert.Equal(file, chat);
    }

    [Fact]
    public async Task ANameThatFitsSeveralFiles_StartsNothing_AndAsksToChoose()
    {
        Add("qwen2.5-0.5b-instruct-q4_k_m.gguf");
        Add("qwen2.5-0.5b-instruct-q8_0.gguf");

        var (server, chat, notice) = await RunBothAsync("Qwen2.5-0.5B-Instruct-GGUF");

        Assert.Null(server);
        Assert.Null(chat);
        Assert.Equal(GetModelsSession.SeveralFiles, notice);
    }

    [Fact]
    public async Task ANameThatFitsNoFile_GoesToLlmfitAsTyped()
    {
        Add("Other-7B-Q4_K_M.gguf");
        var (server, chat, _) = await RunBothAsync("Qwen2.5-0.5B-Instruct-GGUF");
        Assert.Equal("Qwen2.5-0.5B-Instruct-GGUF", server);
        Assert.Equal("Qwen2.5-0.5B-Instruct-GGUF", chat);
    }

    [Fact]
    public async Task AFullPath_IsUsedAsItIs_AlsoWithTheQuotesOfCopyAsPath()
    {
        Add("a.gguf");
        var elsewhere = Path.Combine(_fake.Dir, "a.gguf");
        File.WriteAllText(elsewhere, "");
        var (server, chat, _) = await RunBothAsync($"\"{elsewhere}\"");
        Assert.Equal(elsewhere, server);
        Assert.Equal(elsewhere, chat);
        Assert.Equal("D:/gone/a.gguf", ModelFiles.Resolve("D:/gone/a.gguf", _models)); // not the file here with the same name
    }

    [Fact]
    public void TheList_HoldsEveryModelOnce_ByItsPathInTheFolder()
    {
        Add("b.GGUF");
        Add(@"Qwen\Qwen3.5-2B\a-Q4_K_M.gguf");
        Add(@"Qwen\Qwen3.5-2B\mmproj-a.gguf"); // the image part of a model
        Add("gemma-3-4b-it.mmproj-f16.gguf");
        Add("big-00001-of-00012.gguf");
        Add("big-00002-of-00012.gguf");
        Add("big-00011-of-00012.gguf");
        Add("half.gguf.part");
        Add("notes.txt");
        Add(@"one\two\three\too-deep.gguf"); // llmfit looks three levels deep
        Assert.Equal(["b.GGUF", "big-00001-of-00012.gguf", @"Qwen\Qwen3.5-2B\a-Q4_K_M.gguf"], ModelFiles.List(_models).Select(f => f.Name));
        Assert.All(ModelFiles.List(_models), f => Assert.True(File.Exists(f.Path), f.Path));
    }

    [Fact]
    public void AMissingFolder_GivesAnEmptyList()
    {
        Assert.Empty(ModelFiles.List(Path.Combine(_models, "gone")));
        Assert.Empty(ModelFiles.List("not a folder: <>|"));
    }

    [Fact]
    public void WithNoFolderOnThePage_TheListIsLlmfitsOwnFolder()
    {
        // FakeEngine puts the old value back.
        Environment.SetEnvironmentVariable("LLMFIT_MODELS_DIR", _models);
        Assert.Equal(_models, ModelFiles.Folder(" "));
        Environment.SetEnvironmentVariable("LLMFIT_MODELS_DIR", null);
        Assert.EndsWith(@"\AppData\Local\llmfit\models", ModelFiles.Folder(null));
        Assert.Equal(@"D:\m", ModelFiles.Folder(@" D:\m "));
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("qwen", 3)]
    [InlineData("QWEN3-8B-Q", 1)]
    [InlineData("3-8b", 2)]
    [InlineData("qwen3-8b.gguf", 1)] // this very file, although another name holds the text too
    [InlineData("unsloth/Qwen3-8B-GGUF", 1)]
    [InlineData("unsloth/Qwen2-GGUF", 1)]
    [InlineData(@"x\qwen2.gguf", 1)]
    [InlineData(@"x\qw", 1)]
    [InlineData("mradermacher/Big-7B-i1-GGUF", 1)] // a dot where the download has a dash
    [InlineData("llama", 0)]
    public void TypingMakesTheListShorter(string typed, int expected)
    {
        ModelFile[] files = [.. new[] { "qwen3-8b.gguf", "Qwen3-8B-Q4_K_M.gguf", @"x\qwen2.gguf", "phi.gguf", "Big-7B.i1-Q4_K_M.gguf" }.Select(n => new ModelFile(@"C:\m\" + n, n))];
        Assert.Equal(expected, ModelFiles.Find(files, typed).Count);
    }
}
