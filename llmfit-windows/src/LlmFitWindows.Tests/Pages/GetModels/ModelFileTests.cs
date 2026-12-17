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

    /// <summary>A llama.cpp folder of our own, so that Chat does the same on a PC with and without llama.cpp.</summary>
    private EngineDefaults WithLlamaCli()
    {
        var folder = Path.Combine(_fake.Dir, "llama cpp");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "llama-cli.exe"), "");
        return new EngineDefaults { Environment = new Dictionary<string, string?> { ["LLAMA_CPP_PATH"] = folder } };
    }

    /// <summary>The model llmfit got from Start server, and the one Chat opens.</summary>
    private async Task<(string? Server, string? Chat, string? Notice)> RunBothAsync(string typed)
    {
        using var host = _fake.Host(WithLlamaCli);
        var terminal = new RecordingTerminal();
        var session = new GetModelsSession(host, new TestNetwork(), terminal) { ModelsDir = _models };
        if ((await session.StartServerAsync(new RunRequest { Model = typed })).Started)
            await Wait.UntilAsync(() => !session.State.ServerRunning);
        var notice = session.State.ServerNotice;
        if ((await session.OpenChatAsync(new RunRequest { Model = typed })).Opened) terminal.Sessions[0].Complete();
        return (_fake.LogLines().LastOrDefault(l => l.StartsWith("ARGS", StringComparison.Ordinal))?.Split('|')[^1],
            terminal.Opened.SingleOrDefault() is { } chat ? ModelOf(chat.Arguments) : null, notice);
    }

    /// <summary>The model in "llama-cli" "-m" "FILE" "-ngl" ..., or the last argument of "llmfit" "run" ... "--" "NAME".</summary>
    private static string ModelOf(string arguments)
    {
        var parts = arguments.Split("\" \"");
        var m = Array.IndexOf(parts, "-m");
        return m >= 0 ? parts[m + 1] : parts[^1].TrimEnd('"');
    }

    /// <summary>llmfit adds "-cnv", which today's llama-cli refuses, so the app opens llama-cli itself.</summary>
    [Fact]
    public void Chat_OpensLlamaCliOnTheFile_WithoutCnv()
    {
        var file = Add("my model.gguf");
        string Line(RunRequest r)
        {
            var start = ChatTerminal.Build(FakeEngine.Exe, WithLlamaCli(), r, _models, out var why);
            Assert.True(start is not null, why);
            return start!.Arguments;
        }
        var cli = Path.Combine(_fake.Dir, "llama cpp", "llama-cli.exe");
        Assert.Equal($"/d /v:off /s /k \"\"{cli}\" \"-m\" \"{file}\" \"-ngl\" \"-1\" \"-c\" \"4096\"\"", Line(new RunRequest { Model = file }));
        Assert.Equal($"/d /v:off /s /k \"\"{cli}\" \"-m\" \"{file}\" \"-ngl\" \"0\" \"-c\" \"2048\"\"", Line(new RunRequest { Model = file, Ngl = 0, CtxSizeU32 = 2048 }));
        // A name that fits no file still goes to llmfit, which says so.
        Assert.StartsWith($"/d /v:off /s /k \"\"{FakeEngine.Exe}\" \"--no-dashboard\" \"run\"", Line(new RunRequest { Model = "gone" }));
        Assert.StartsWith($"/d /v:off /s /k \"\"{FakeEngine.Exe}\" \"--no-dashboard\" \"run\"", Line(new RunRequest { Model = file + "x" }));
    }

    [Fact]
    public void AFileTypedAsTheModelsFolder_IsNotAFolderWithoutAnAnswer()
    {
        var file = Path.Combine(_models, "notes.txt");
        File.WriteAllText(file, "");
        Assert.Empty(ModelFiles.List(file, out var answered));
        Assert.True(answered);
    }

    [Fact]
    public void LlamaCli_IsTheFirstOneOnThePath()
    {
        WithLlamaCli();
        var folder = Path.Combine(_fake.Dir, "llama cpp");
        Assert.Equal(Path.Combine(folder, "llama-cli.exe"), ChatTerminal.LlamaCli($"{_models};;relative; \"{folder}\" ;C:\\Windows"));
        Assert.Null(ChatTerminal.LlamaCli(@"C:\Windows;relative"));

        // A ";" in the name of the folder: it stands on PATH in quotes.
        var odd = Directory.CreateDirectory(Path.Combine(_models, "llama;cpp")).FullName;
        File.WriteAllText(Path.Combine(odd, "llama-cli.exe"), "");
        Assert.Equal(Path.Combine(odd, "llama-cli.exe"), ChatTerminal.LlamaCli($"{_models};\"{odd}\""));
        Assert.Null(ChatTerminal.LlamaCli(null));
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

    // ---------------- who wrote the name in the box ----------------

    private static readonly IReadOnlyList<ModelFile> Two = [new(@"D:\m\a.gguf", "a.gguf"), new(@"D:\m\b.gguf", "b.gguf")];

    private static DownloadState Done(string file) => new() { Phase = TaskPhase.Done, RunTarget = file };

    /// <summary>The whole way with llmfit's lines: A, one that fails, one that is stopped, then B.</summary>
    [Fact]
    public async Task TheBoxFollowsTheDownloads_ButNotOneThatFailedOrWasStopped()
    {
        using var host = _fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal()) { ModelsDir = _models };
        var box = new ModelFileBox();
        async Task<string> AfterDownload(object scenario, TaskPhase end)
        {
            _fake.Scenario(scenario);
            Assert.True((await session.StartDownloadAsync(new DownloadRequest { Model = "x/y" })).Started);
            if (end == TaskPhase.Cancelled) session.CancelDownload();
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Equal(end, session.State.Download.Phase);
            return (box = box.Look(session.State.Download, Two, running: false)).Text;
        }
        static object Saves(string file) => new { steps = new object[] { new { @out = $"  Saved to: {file}\n" } }, exit = 0 };

        Assert.Equal(@"D:\m\a.gguf", await AfterDownload(Saves(@"D:\m\a.gguf"), TaskPhase.Done));
        Assert.Equal(@"D:\m\a.gguf", await AfterDownload(new { steps = new object[] { new { err = "Error: Download failed\n" } }, exit = 1 }, TaskPhase.Failed));
        Assert.Equal(@"D:\m\a.gguf", await AfterDownload(new { steps = new object[] { new { hang = true } } }, TaskPhase.Cancelled));
        Assert.Equal(@"D:\m\b.gguf", await AfterDownload(Saves(@"D:\m\b.gguf"), TaskPhase.Done));
    }

    [Fact]
    public void ANameTheAppWrote_GivesWayToADownload_ATypedOneNever()
    {
        // From the only file in the folder, and from the model the page was opened for.
        var only = new ModelFileBox().Look(new(), [Two[0]], running: false);
        Assert.Equal("a.gguf", only.Text);
        Assert.Equal("b", only.Look(Done("b"), Two, running: false).Text);
        Assert.Equal("b", new ModelFileBox("Qwen3-8B").Look(Done("b"), Two, running: false).Text);

        // The same box, typed over or picked from the list, also when it is the same name.
        Assert.Equal("a.gguf", only.Typed("a.gguf").Look(Done("b"), Two, running: false).Text);
        // Emptied by hand: the box may fill itself again.
        Assert.Equal("b", only.Typed("").Look(Done("b"), Two, running: false).Text);
    }

    /// <summary>Coming back to the page looks again at a download that the box already had.</summary>
    [Fact]
    public void AnOldDownload_IsTakenOnce()
    {
        var a = Done("a");
        var box = new ModelFileBox().Look(a, Two, running: false);
        Assert.Same(box, box.Look(a, Two, running: false));
        var typed = box.Typed("my own");
        Assert.Same(typed, typed.Look(a, Two, running: false));
        Assert.Equal("", box.Typed("").Look(a, Two, running: false).Text);
    }

    [Fact]
    public void WhileAServerOrAChatRuns_ItsNameStays()
    {
        var box = new ModelFileBox().Look(Done("a"), Two, running: false);
        Assert.Same(box, box.Look(Done("b"), Two, running: true));
        Assert.Equal("b", box.Look(Done("b"), Two, running: false).Text);
    }
}
