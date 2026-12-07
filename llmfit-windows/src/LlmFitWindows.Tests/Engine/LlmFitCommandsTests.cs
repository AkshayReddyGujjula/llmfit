using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Tests.Engine;

public sealed class LlmFitCommandsTests
{
    private static string Args(LlmFitInvocation i) => string.Join(' ', i.ToArgumentList());

    [Fact]
    public void GlobalFlags_AllOfThem_InAStableOrder_BeforeTheSubcommand()
    {
        var g = new GlobalOptions
        {
            Memory = "32G", MemoryPercent = 87.5, Ram = "64G", RamPercent = 90, CpuCores = 8, Profile = "nvidia-rtx-4090",
            LlamaCppPath = @"C:\llama", MaxContext = 8192,
        };
        Assert.Equal(
            @"--no-dashboard --memory=32G --memory-percent=87.5 --ram=64G --ram-percent=90 --cpu-cores=8 --profile=nvidia-rtx-4090 --llama-cpp-path=C:\llama --max-context=8192 system --json",
            Args(LlmFitCommands.System(g)));
    }

    [Fact]
    public void NoOptions_JustTheCommand()
    {
        Assert.Equal("--no-dashboard system --json", Args(LlmFitCommands.System()));
        Assert.Equal("--no-dashboard fit --json", Args(LlmFitCommands.Fit()));
        Assert.Equal("--no-dashboard doctor --json", Args(LlmFitCommands.Doctor()));
        Assert.Equal("--no-dashboard hardware list --json", Args(LlmFitCommands.HardwareList()));
        Assert.Equal("--no-dashboard hardware path --json", Args(LlmFitCommands.HardwarePath()));
        Assert.Equal("--no-dashboard list --json", Args(LlmFitCommands.List()));
        Assert.Equal("--no-dashboard recommend --json", Args(LlmFitCommands.Recommend()));
        Assert.Equal("--no-dashboard storage --json", Args(LlmFitCommands.Storage()));
        Assert.Equal("--no-dashboard diff --json", Args(LlmFitCommands.Diff()));
        Assert.Equal("--no-dashboard update --json", Args(LlmFitCommands.Update()));
        Assert.Equal("--no-dashboard bench --json", Args(LlmFitCommands.Bench()));
    }

    [Fact]
    public void LlamaCppPath_IsPassedOnlyWhenSet()
    {
        Assert.Empty(LlamaCppLocation.ArgsFor(null));
        Assert.Empty(LlamaCppLocation.ArgsFor("  "));
        Assert.Equal(["--llama-cpp-path=D:\\llama.cpp"], LlamaCppLocation.ArgsFor(" D:\\llama.cpp "));
        Assert.DoesNotContain("llama", Args(LlmFitCommands.Run(new RunOptions { Model = "m" })));
    }

    [Fact]
    public void PerCommandFlags()
    {
        Assert.Equal("--no-dashboard fit --show-incompatible --perfect --tool-use --providers=unsloth,bartowski --limit=5 --sort=tps --codes --json",
            Args(LlmFitCommands.Fit(new FitOptions
            {
                ShowIncompatible = true, Perfect = true, ToolUse = true, Providers = ["unsloth", " bartowski ", ""], Limit = 5, Sort = "tps", Codes = true,
            })));
        Assert.Equal("--no-dashboard list --sort=params --json", Args(LlmFitCommands.List("params")));
        Assert.Equal("--no-dashboard recommend --limit=3 --use-case=coding --min-fit=good --runtime=llamacpp --force-runtime=mlx --capability=vision,tool_use --license=mit --output-llamacpp --codes --json",
            Args(LlmFitCommands.Recommend(new RecommendOptions
            {
                Limit = 3, UseCase = "coding", MinFit = "good", Runtime = "llamacpp", ForceRuntime = "mlx", Capabilities = ["vision", "tool_use"],
                Licenses = ["mit"], OutputLlamaCpp = true, Codes = true,
            })));
        Assert.Equal("--no-dashboard info --codes --json -- Qwen/Qwen2.5-7B-Instruct", Args(LlmFitCommands.Info("Qwen/Qwen2.5-7B-Instruct", codes: true)));
        Assert.Equal("--no-dashboard search --json -- -qwen", Args(LlmFitCommands.Search("-qwen")));
        Assert.Equal("--no-dashboard hardware show --json -- nvidia-rtx-4090", Args(LlmFitCommands.HardwareShow("nvidia-rtx-4090")));
        Assert.Equal("--no-dashboard diff --sort=score --fit=good --limit=4 --json -- a b",
            Args(LlmFitCommands.Diff(new DiffOptions { ModelA = "a", ModelB = "b", Sort = "score", Fit = "good", Limit = 4 })));
        Assert.Equal("--no-dashboard plan --context=8192 --quant=Q4_K_M --kv-quant=q8_0 --target-tps=12.5 --json -- m",
            Args(LlmFitCommands.Plan(new PlanOptions { Model = "m", Context = 8192, Quant = "Q4_K_M", KvQuant = "q8_0", TargetTps = 12.5 })));
        Assert.Equal("--no-dashboard concurrency --quant=Q8_0 --kv-quant=fp8 --context=4096 --users=4 --json -- m",
            Args(LlmFitCommands.Concurrency(new ConcurrencyOptions { Model = "m", Quant = "Q8_0", KvQuant = "fp8", Context = 4096, Users = 4 })));
        Assert.Equal("--no-dashboard storage --keep=5 --selection=largest --os-reserve=50G --scratch=auto --headroom=10 --perfect --search=qwen --json",
            Args(LlmFitCommands.Storage(new StorageOptions { Keep = 5, Selection = "largest", OsReserve = "50G", Scratch = "auto", Headroom = 10, Perfect = true, Search = "qwen" })));
        Assert.Equal("--no-dashboard hf-search --limit=3 --json -- qwen", Args(LlmFitCommands.HfSearch("qwen", 3)));
        Assert.Equal("--no-dashboard download --quant=Q4_K_M --budget=8 --list --output-dir=D:\\models --json -- repo/x",
            Args(LlmFitCommands.Download(new DownloadOptions { Model = "repo/x", Quant = "Q4_K_M", Budget = 8, List = true, OutputDir = "D:\\models" })));
        Assert.Equal("--no-dashboard run --server --port=8081 --ngl=99 --ctx-size=4096 --json -- m",
            Args(LlmFitCommands.Run(new RunOptions { Model = "m", Server = true, Port = 8081, Ngl = 99, CtxSize = 4096 })));
        Assert.Equal("--no-dashboard bench --provider=ollama --url=http://localhost:11434 --runs=2 --all --quality --routing --roles=coder --quality-config=q.yaml --skip=a,b --json",
            Args(LlmFitCommands.Bench(new BenchOptions
            {
                Provider = "ollama", Url = "http://localhost:11434", Runs = 2, All = true, Quality = true, Routing = true, Roles = ["coder"],
                QualityConfig = "q.yaml", Skip = ["a", "b"],
            })));
        Assert.Equal("--no-dashboard bench --tool-calls --json -- m", Args(LlmFitCommands.Bench(new BenchOptions { Model = "m", ToolCalls = true })));
        Assert.Equal("--no-dashboard update --trending=10 --downloads=5 --token=t --status --clear --json",
            Args(LlmFitCommands.Update(new UpdateOptions { Trending = 10, Downloads = 5, Token = "t", Status = true, Clear = true })));
    }

    [Fact]
    public void NumbersUseInvariantCulture()
    {
        var old = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Contains("--memory-percent=87.5", Args(LlmFitCommands.System(new GlobalOptions { MemoryPercent = 87.5 })));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = old;
        }
    }

    [Fact]
    public void LongCommands_AreMarked()
    {
        Assert.True(LlmFitCommands.Download(new DownloadOptions { Model = "m" }).IsLong);
        Assert.True(LlmFitCommands.Run(new RunOptions { Model = "m" }).IsLong);
        Assert.True(LlmFitCommands.Bench().IsLong);
        Assert.True(LlmFitCommands.Update().IsLong);
        Assert.False(LlmFitCommands.Fit().IsLong);
        Assert.False(LlmFitCommands.HfSearch("q").IsLong);
    }

    [Theory]
    [InlineData("serve")]
    [InlineData("cluster")]
    [InlineData("claim")]
    [InlineData("--share")]
    [InlineData("--share=true")]
    [InlineData("--tui")]
    public void Check_RefusesLeftOutWords_BeforeTheSeparator(string word)
    {
        Assert.NotNull(LlmFitInvocation.Check(["--no-dashboard", word]));
        Assert.Null(LlmFitInvocation.Check(["--no-dashboard", "search", "--json", "--", word]));
    }

    [Fact]
    public void Check_RequiresNoDashboard() => Assert.NotNull(LlmFitInvocation.Check(["fit", "--json"]));

    [Fact]
    public void AValueThatLooksLikeAFlag_StaysAValue()
    {
        var args = LlmFitCommands.Storage(new StorageOptions { Search = "--share" }).ToArgumentList();
        Assert.Contains("--search=--share", args);
        Assert.Null(LlmFitInvocation.Check(args));
    }
}
