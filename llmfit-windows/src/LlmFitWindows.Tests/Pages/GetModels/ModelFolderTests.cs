using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.ViewState.Settings;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>Fault 6: a typed folder must be a full path, and every place uses the same final text.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ModelFolderTests
{
    private const string FullFolder = @"Type the full path of the models folder, for example D:\models.";

    // ---------------- models folder on the Get models page ----------------

    [Theory]
    [InlineData("models")]
    [InlineData(@".\models")]
    [InlineData("D:models")]
    [InlineData(@"\models")]
    public async Task RelativeModelsFolder_RefusesDownloadAndListFiles(string typed)
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new { log, steps = Array.Empty<object>(), exit = 0 });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal()) { ModelsDir = typed };

        var download = await session.StartDownloadAsync(new DownloadRequest { Model = "repo/model" });
        Assert.False(download.Started);
        Assert.Equal(FullFolder, download.Reason);
        Assert.Equal(FullFolder, session.State.DownloadNotice);

        var list = await session.ListFilesAsync("repo/model");
        Assert.False(list.Started);
        Assert.Equal(FullFolder, list.Reason);
        Assert.Equal(FullFolder, session.State.DownloadNotice);
        Assert.False(File.Exists(log));
    }

    [Theory]
    [InlineData("models")]
    [InlineData(@".\models")]
    [InlineData("D:models")]
    [InlineData(@"\models")]
    public async Task RelativeModelsFolder_RefusesServerAndChat(string typed)
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new { log, steps = Array.Empty<object>(), exit = 0 });
        using var host = fake.Host();
        var terminal = new RecordingTerminal();
        var session = new GetModelsSession(host, new TestNetwork(), terminal) { ModelsDir = typed };

        var server = await session.StartServerAsync(new RunRequest { Model = "a.gguf" });
        Assert.False(server.Started);
        Assert.Equal(FullFolder, server.Reason);
        Assert.Equal(FullFolder, session.State.ServerNotice);

        var chat = await session.OpenChatAsync(new RunRequest { Model = "a.gguf" });
        Assert.False(chat.Opened);
        Assert.Equal(FullFolder, chat.Reason);
        Assert.Equal(FullFolder, session.State.ServerNotice);
        Assert.Empty(terminal.Opened);
        Assert.False(File.Exists(log));
    }

    [Fact]
    public void RelativeModelsFolder_IsNotListedUnderTheAppsWorkingFolder()
    {
        var leak = Path.Combine(Directory.GetCurrentDirectory(), "models");
        if (Directory.Exists(leak)) Assert.Fail("A models folder already exists beside the test runner.");
        Directory.CreateDirectory(leak);
        try
        {
            File.WriteAllText(Path.Combine(leak, "leak.gguf"), "");
            Assert.Empty(ModelFiles.List("models"));
            Assert.Empty(ModelFiles.List(@".\models"));
        }
        finally
        {
            try { Directory.Delete(leak, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ModelsFolder_QuotesAndVariables_AreOneFinalTextEverywhere()
    {
        var root = Path.Combine(Path.GetTempPath(), "llmfit-models-folder-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var model = Path.Combine(root, "t.gguf");
        File.WriteAllText(model, "");
        var old = Environment.GetEnvironmentVariable("LLMFIT_TEST_MODELS_FOLDER");
        Environment.SetEnvironmentVariable("LLMFIT_TEST_MODELS_FOLDER", root);
        try
        {
            var typed = "  \"%LLMFIT_TEST_MODELS_FOLDER%\"  ";
            using var fake = new FakeEngine();
            var log = Path.Combine(fake.Dir, "args.txt");
            fake.Scenario(new
            {
                log,
                log_env = new[] { "LLMFIT_MODELS_DIR" },
                steps = new object[] { new { @out = "  Saved to: " + model + "\n" } },
                exit = 0,
            });
            using var host = fake.Host();
            var terminal = new RecordingTerminal();
            var session = new GetModelsSession(host, new TestNetwork(), terminal) { ModelsDir = typed };
            Assert.Equal(root, session.ModelsDir); // the text the page reads the list with

            await Wait.Started(session.StartDownloadAsync(new DownloadRequest { Model = "repo/model" }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Contains($"ENV LLMFIT_MODELS_DIR={root}", File.ReadAllText(log));

            Assert.True((await session.OpenChatAsync(new RunRequest { Model = "t" })).Opened);
            Assert.Equal(root, Assert.Single(terminal.Opened).Environment["LLMFIT_MODELS_DIR"]);
            Assert.Contains(model, terminal.Opened[0].Arguments);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LLMFIT_TEST_MODELS_FOLDER", old);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    // ---------------- Settings: llama.cpp folder and custom models file ----------------

    [Theory]
    [InlineData("models")]
    [InlineData(@".\models")]
    [InlineData("D:models")]
    [InlineData(@"\models")]
    public void Settings_LlamaCppFolder_RelativeIsRefusedWithoutLookingAtAGuessedFolder(string typed)
    {
        var looked = false;
        var result = LlamaCppSetting.Validate(typed, _ => { looked = true; return true; });
        Assert.False(result.IsValid);
        Assert.Null(result.NormalizedValue);
        Assert.NotNull(result.Error);
        Assert.Contains("full", result.Error!, StringComparison.OrdinalIgnoreCase);
        Assert.False(looked);
    }

    [Fact]
    public void Settings_LlamaCppFolder_QuotesAndVariablesExpandToTheFinalFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "llmfit-llama-folder-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var old = Environment.GetEnvironmentVariable("LLMFIT_TEST_LLAMA_FOLDER");
        Environment.SetEnvironmentVariable("LLMFIT_TEST_LLAMA_FOLDER", dir);
        try
        {
            var check = LlamaCppSetting.Validate("  \"%LLMFIT_TEST_LLAMA_FOLDER%\"  ", Directory.Exists);
            Assert.True(check.IsValid, check.Error);
            Assert.Equal(dir, check.NormalizedValue);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LLMFIT_TEST_LLAMA_FOLDER", old);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("custom.json")]
    [InlineData(@".\custom.json")]
    [InlineData("D:custom.json")]
    [InlineData(@"\custom.json")]
    public void Settings_CustomModelsFile_RelativeIsRefusedWithoutLookingAtAGuessedFile(string typed)
    {
        var looked = false;
        var result = SettingsValidator.ValidateCustomModelsFile(typed, _ => { looked = true; return true; });
        Assert.False(result.IsValid);
        Assert.Null(result.NormalizedValue);
        Assert.NotNull(result.Error);
        Assert.Contains("full", result.Error!, StringComparison.OrdinalIgnoreCase);
        Assert.False(looked);
    }

    [Fact]
    public void Settings_CustomModelsFile_QuotesAndVariablesExpandToTheFinalFile()
    {
        var file = Path.Combine(Path.GetTempPath(), "llmfit-custom-models-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        File.WriteAllText(file, "[]");
        var old = Environment.GetEnvironmentVariable("LLMFIT_TEST_CUSTOM_MODELS");
        Environment.SetEnvironmentVariable("LLMFIT_TEST_CUSTOM_MODELS", file);
        try
        {
            var check = SettingsValidator.ValidateCustomModelsFile("\"%LLMFIT_TEST_CUSTOM_MODELS%\"", File.Exists);
            Assert.True(check.IsValid, check.Error);
            Assert.Equal(file, check.NormalizedValue);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LLMFIT_TEST_CUSTOM_MODELS", old);
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    [Fact]
    public void Settings_ValidateAll_RejectsRelativeFoldersAndFilesWithoutGuessing()
    {
        var result = SettingsValidator.ValidateAll(new EngineOptions
        {
            LlamaCppPath = "models",
            CustomModelsPath = @"custom\models.json",
        }, _ => true, _ => true);

        Assert.False(result.IsValid);
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.LlamaCppPath)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.CustomModelsPath)));
        Assert.Null(result.Normalized.LlamaCppPath);
        Assert.Null(result.Normalized.CustomModelsPath);
    }

    // ---------------- typed model file names ----------------

    /// <summary>llmfit answers these itself, with the models it has.</summary>
    [Theory]
    [InlineData(@"models\a.gguf")]
    [InlineData("Qwen/Qwen2.5-0.5B")]
    public void TypedModelFile_ThatFitsNoFile_GoesToLlmfitAsTyped(string typed)
    {
        using var fake = new FakeEngine();
        File.WriteAllText(Path.Combine(fake.Dir, "Other-7B-Q4_K_M.gguf"), "");
        Assert.Equal(typed, ModelFiles.Resolve(typed, fake.Dir));
    }

    [Fact]
    public async Task TypedModelFile_FullPathInQuotesAndVariable_IsExpandedAndUsedEverywhere()
    {
        var models = Path.Combine(Path.GetTempPath(), "llmfit-model-var-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(models);
        var file = Path.Combine(models, "a.gguf");
        File.WriteAllText(file, "");
        var old = Environment.GetEnvironmentVariable("LLMFIT_TEST_MODEL_FILE");
        Environment.SetEnvironmentVariable("LLMFIT_TEST_MODEL_FILE", models);
        try
        {
            var typed = "\"%LLMFIT_TEST_MODEL_FILE%\\a.gguf\"";
            Assert.Equal(file, ModelFiles.Resolve(typed, models));

            using var fake = new FakeEngine();
            var log = Path.Combine(fake.Dir, "args.txt");
            fake.Scenario(new { log, steps = Array.Empty<object>(), exit = 0 });
            using var host = fake.Host();
            var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal()) { ModelsDir = models };
            var server = await session.StartServerAsync(new RunRequest { Model = typed });
            Assert.True(server.Started, server.Reason);
            await Wait.UntilAsync(() => session.State.Server.Phase is ServerPhase.Ended or ServerPhase.Failed);
            Assert.Contains($"ARGS --no-dashboard|run|--server|--json|--|{file}", File.ReadAllText(log));
        }
        finally
        {
            Environment.SetEnvironmentVariable("LLMFIT_TEST_MODEL_FILE", old);
            try { Directory.Delete(models, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void TypedModelFile_RelativeNameInsideTheModelsFolder_ResolvesToItsFullPath()
    {
        var models = Path.Combine(Path.GetTempPath(), "llmfit-model-nested-" + Guid.NewGuid().ToString("N")[..8]);
        var sub = Path.Combine(models, "sub");
        Directory.CreateDirectory(sub);
        try
        {
            var file = Path.Combine(sub, "b.gguf");
            File.WriteAllText(file, "");
            Assert.Equal(file, ModelFiles.Resolve(@"sub\b.gguf", models));
        }
        finally
        {
            try { Directory.Delete(models, recursive: true); } catch (IOException) { }
        }
    }
}
