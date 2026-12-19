using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>The user's settings applied to every call, and per-call values kept to their own call.</summary>
public sealed class EngineDefaultsTests
{
    private static readonly EngineDefaults Settings = new()
    {
        LlamaCppPath = @"C:\llama",
        Environment = new Dictionary<string, string?> { ["OLLAMA_HOST"] = "http://box:11434", ["LLMFIT_MODELS_DIR"] = @"D:\models" },
    };

    [Fact]
    public void AddsTheLlamaFolder_WhenTheCallSetNone()
    {
        var run = Settings.ApplyTo(LlmFitCommands.System());
        Assert.Contains(@"--llama-cpp-path=C:\llama", run.ToArgumentList());
    }

    [Fact]
    public void TheCallsOwnLlamaFolderWins()
    {
        var run = Settings.ApplyTo(LlmFitCommands.System(new GlobalOptions { LlamaCppPath = @"E:\other" }));
        var args = run.ToArgumentList();
        Assert.Contains(@"--llama-cpp-path=E:\other", args);
        Assert.DoesNotContain(@"--llama-cpp-path=C:\llama", args);
    }

    [Fact]
    public void NoLlamaFolder_NoFlag()
    {
        var run = EngineDefaults.None.ApplyTo(LlmFitCommands.Fit());
        Assert.DoesNotContain(run.ToArgumentList(), a => a.StartsWith("--llama-cpp-path", StringComparison.Ordinal));
    }

    [Fact]
    public void KeepsTheCallsOtherGlobals()
    {
        var run = Settings.ApplyTo(LlmFitCommands.Plan(new PlanOptions { Model = "m", Context = 4096 },
            new GlobalOptions { Ram = "64G", Profile = "rtx-4090" }));
        var args = run.ToArgumentList();
        Assert.Contains("--ram=64G", args);
        Assert.Contains("--profile=rtx-4090", args);
        Assert.Contains(@"--llama-cpp-path=C:\llama", args);
    }

    [Fact]
    public void MergesEnvironment_CallEntriesWin_NullKept()
    {
        var call = LlmFitCommands.Fit() with
        {
            Environment = new Dictionary<string, string?> { ["ollama_host"] = "http://other:1", ["LLMFIT_DDR_BANDWIDTH"] = "80", ["LLMFIT_MODELS_DIR"] = null },
        };
        var env = Settings.ApplyTo(call).Environment;
        Assert.Equal("http://other:1", env["OLLAMA_HOST"]);
        Assert.Equal("80", env["LLMFIT_DDR_BANDWIDTH"]);
        Assert.True(env.ContainsKey("LLMFIT_MODELS_DIR"));
        Assert.Null(env["LLMFIT_MODELS_DIR"]);
    }

    [Fact]
    public void ABlankValue_IsTheSameAsLeftOut_SoTheAppsOwnValueIsInherited()
    {
        var defaults = new EngineDefaults { Environment = new Dictionary<string, string?> { ["OLLAMA_HOST"] = "", ["VLLM_HOST"] = "  " } };
        Assert.Empty(defaults.ApplyTo(LlmFitCommands.Fit()).Environment);
        var call = LlmFitCommands.Fit() with { Environment = new Dictionary<string, string?> { ["OLLAMA_HOST"] = " " } };
        Assert.Equal("http://box:11434", Settings.ApplyTo(call).Environment["OLLAMA_HOST"]);
    }

    [Theory]
    [InlineData("GITHUB_TOKEN")]
    [InlineData("GH_TOKEN")]
    [InlineData("LLMFIT_GH_CLIENT_ID")]
    [InlineData("LLMFIT_DASHBOARD_PORT")]
    [InlineData("PATH")]
    [InlineData("FAKE_LLMFIT_SCENARIO")]
    public void DropsVariablesTheAppMayNotSet(string name)
    {
        var defaults = new EngineDefaults { Environment = new Dictionary<string, string?> { [name] = "x" } };
        var call = LlmFitCommands.System() with { Environment = new Dictionary<string, string?> { [name] = "y" } };
        Assert.False(defaults.ApplyTo(call).Environment.ContainsKey(name));
        Assert.False(EngineDefaults.IsAllowedVariable(name));
    }

    [Fact]
    public void EveryAllowedVariable_IsAnAppEnvRowOfTheInventory()
    {
        var path = Path.Combine(TestPaths.AppRoot, "docs", "feature-inventory.md");
        var appEnv = File.ReadLines(path)
            .Where(l => l.StartsWith("| env-", StringComparison.Ordinal))
            .Select(l => l.Split('|').Select(c => c.Trim()).ToArray())
            .Where(c => c[4] == "app")
            .Select(c => c[2])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(appEnv.OrderBy(x => x, StringComparer.OrdinalIgnoreCase),
            EngineDefaults.Variables.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnvironmentValues_NeverAppearInToString()
    {
        var run = new EngineDefaults { Environment = new Dictionary<string, string?> { ["LMSTUDIO_API_KEY"] = "hf_secret" } }
            .ApplyTo(LlmFitCommands.System());
        Assert.DoesNotContain("hf_secret", run.ToString());
        Assert.DoesNotContain(run.ToArgumentList(), a => a.Contains("hf_secret", StringComparison.Ordinal));
    }

    [Fact]
    public void ABrokenProvider_GivesNone()
    {
        Assert.Same(EngineDefaults.None, EngineDefaults.Read(null));
        Assert.Same(EngineDefaults.None, EngineDefaults.Read(() => null!));
        Assert.Same(EngineDefaults.None, EngineDefaults.Read(() => throw new IOException("settings file locked")));
    }
}

/// <summary>The shared host: one runner and one long runner for the app, and settings reaching the child process.</summary>
[Collection(ProcessCollection.Name)]
public sealed class EngineHostTests
{
    [Fact]
    public void Host_LeavesRoomForWorkersWhileEnginePipesAreBlocked()
    {
        ThreadPool.GetMinThreads(out var workersBefore, out var ioBefore);

        using var host = new EngineHost(() => "unused.exe");

        ThreadPool.GetMinThreads(out var workers, out var io);
        Assert.True(workers >= Math.Max(Environment.ProcessorCount + 8, workersBefore), $"The worker minimum was {workers}.");
        Assert.Equal(ioBefore, io);
    }

    [Fact]
    public void Shared_IsOneHost_WithOneRunnerAndOneLongRunner()
    {
        var a = EngineHost.Shared;
        var b = EngineHost.Shared;
        Assert.Same(a, b);
        Assert.Same(a.Client, b.Client);
        Assert.Same(a.Runner, a.Client.Runner);
        Assert.Same(a.Long, b.Long);
    }

    [Fact]
    public void UseDefaults_IsReadOnEveryCall()
    {
        using var host = new EngineHost(() => "unused.exe", llamaCppFolder: new LlamaCppFolder(_ => true, TimeSpan.FromSeconds(5)));
        Assert.Same(EngineDefaults.None, host.Defaults);
        var path = @"C:\one";
        host.UseDefaults(() => new EngineDefaults { LlamaCppPath = path });
        Assert.Equal(@"C:\one", host.Defaults.LlamaCppPath);
        path = @"C:\two";
        Assert.Equal(@"C:\two", host.Defaults.LlamaCppPath);
        host.UseDefaults(null);
        Assert.Same(EngineDefaults.None, host.Defaults);
    }

    private static object LoggingScenario(FakeEngine fake, params string[] envNames) => new
    {
        log = fake.LogFile,
        log_env = envNames,
        steps = new object[] { new { out_file = Path.Combine(TestPaths.RealFixtures, "system.json") } },
        exit = 0,
    };

    [Fact]
    public async Task EveryQuickCall_GetsTheSettings_AndTheChildSeesTheEnvironment()
    {
        using var fake = new FakeEngine();
        fake.Scenario(LoggingScenario(fake, "OLLAMA_HOST", "GITHUB_TOKEN"));
        using var host = fake.Host(() => new EngineDefaults
        {
            LlamaCppPath = @"C:\llama",
            Environment = new Dictionary<string, string?> { ["OLLAMA_HOST"] = "http://box:11434", ["GITHUB_TOKEN"] = "must-not-pass" },
        });

        var r = await host.Client.SystemAsync();

        Assert.True(r.IsOk, r.Message);
        var log = fake.LogLines();
        Assert.Contains(log, l => l.StartsWith("ARGS ", StringComparison.Ordinal) && l.Contains(@"--llama-cpp-path=C:\llama", StringComparison.Ordinal));
        Assert.Contains("ENV OLLAMA_HOST=http://box:11434", log);
        Assert.DoesNotContain("ENV GITHUB_TOKEN=must-not-pass", log);
    }

    [Fact]
    public async Task PerCallGlobals_DoNotLeakIntoTheNextCall()
    {
        using var fake = new FakeEngine();
        fake.Scenario(LoggingScenario(fake));
        using var host = fake.Host(() => new EngineDefaults { LlamaCppPath = @"C:\llama" });

        await host.Client.SystemAsync(new GlobalOptions { Ram = "64G", Profile = "rtx-4090", LlamaCppPath = @"E:\what-if" });
        await host.Client.SystemAsync();

        var args = fake.LogLines().Where(l => l.StartsWith("ARGS ", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, args.Count);
        Assert.Contains("--ram=64G", args[0]);
        Assert.Contains(@"--llama-cpp-path=E:\what-if", args[0]);
        Assert.DoesNotContain("--ram", args[1]);
        Assert.DoesNotContain("--profile", args[1]);
        Assert.Contains(@"--llama-cpp-path=C:\llama", args[1]);
    }

    [Fact]
    public async Task AChangedSetting_ReachesTheNextCall()
    {
        using var fake = new FakeEngine();
        fake.Scenario(LoggingScenario(fake));
        var folder = @"C:\first";
        using var host = fake.Host(() => new EngineDefaults { LlamaCppPath = folder });

        await host.Client.SystemAsync();
        folder = @"C:\second";
        await host.Client.SystemAsync();

        var args = fake.LogLines().Where(l => l.StartsWith("ARGS ", StringComparison.Ordinal)).ToList();
        Assert.Contains(@"--llama-cpp-path=C:\first", args[0]);
        Assert.Contains(@"--llama-cpp-path=C:\second", args[1]);
    }

    [Fact]
    public async Task ANullValue_RemovesAnInheritedVariable()
    {
        const string name = "LLMFIT_CUSTOM_MODELS";
        var old = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, "inherited-from-app");
        try
        {
            using var fake = new FakeEngine();
            fake.Scenario(LoggingScenario(fake, name));
            using var host = fake.Host(() => new EngineDefaults { Environment = new Dictionary<string, string?> { [name] = null } });
            await host.Client.SystemAsync();
            Assert.Contains($"ENV {name} unset", fake.LogLines());
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, old);
        }
    }

    [Fact]
    public async Task LongCommands_GetTheSettingsToo_AndOnlyOneRunsInTheHost()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            log = fake.LogFile,
            log_env = new[] { "LLMFIT_MODELS_DIR" },
            steps = new object[] { new { @out = "Updating model cache\n" }, new { hang = true } },
            exit = 0,
        });
        using var host = fake.Host(() => new EngineDefaults
        {
            LlamaCppPath = @"C:\llama",
            Environment = new Dictionary<string, string?> { ["LLMFIT_MODELS_DIR"] = @"D:\models" },
        });

        await host.CheckEngineAsync(); // TryStart does not wait for the version check (the app's pages use TryStartAsync, which does)
        Assert.True(host.Long.TryStart(LlmFitCommands.Update(), out var cmd, out var why), why);
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out _, out var refused));
        Assert.Contains("Another long task is running", refused);

        await LlmFitRunnerTests.WaitForAsync(() => fake.LogLines().Any(l => l.StartsWith("ENV ", StringComparison.Ordinal)), 20_000);
        var log = fake.LogLines();
        Assert.Contains(log, l => l.StartsWith("ARGS ", StringComparison.Ordinal) && l.Contains(@"--llama-cpp-path=C:\llama", StringComparison.Ordinal));
        Assert.Contains(@"ENV LLMFIT_MODELS_DIR=D:\models", log);

        cmd!.Cancel();
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Cancelled, outcome.State);
        foreach (var pid in fake.LoggedPids("PID")) Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(10)), $"fake {pid} still running");
    }

    [Fact]
    public void Dispose_StopsLongCommandsStartingLater()
    {
        using var fake = new FakeEngine();
        var host = fake.Host();
        host.Dispose();
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out _, out var why));
        Assert.Equal("The app is closing.", why);
    }
    [Fact]
    public void QuickOllamaCheck_FillsOnlyAnAddressNobodySet()
    {
        const string name = "OLLAMA_HOST";
        var other = new EngineDefaults { LlamaCppPath = @"C:\llama", Environment = new Dictionary<string, string?> { ["VLLM_PORT"] = "9000" } };
        var quick = other.WithQuickOllamaCheck(" ");
        Assert.Equal((EngineDefaults.OllamaDefaultAddress, "9000", @"C:\llama"), (quick.Environment[name], quick.Environment["VLLM_PORT"], quick.LlamaCppPath));
        Assert.Same(other, other.WithQuickOllamaCheck("http://10.0.0.5:11434"));
        var chosen = new EngineDefaults { Environment = new Dictionary<string, string?> { [name] = "http://pc:1" } };
        Assert.Same(chosen, chosen.WithQuickOllamaCheck(null));
    }
}
