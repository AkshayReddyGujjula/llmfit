using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>After Cancel the page names the unfinished file, only when there is one.</summary>
[Collection(ProcessCollection.Name)]
public sealed class UnfinishedFileTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_NamesTheFileThatStays(bool begun)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            steps = new object[] { new { @out = $"\nDownloading Q4/qwen-Q4_K_M.gguf (0.4 GB) to {fake.Dir}\n\r\u001b[K  1.0% - Downloading 0.0/0.4 GB" }, new { hang = true } },
            exit = 0,
        });
        if (begun) File.WriteAllText(Path.Combine(fake.Dir, "qwen-Q4_K_M.gguf.part"), "half");
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await Wait.Started(session.StartDownloadAsync(new DownloadRequest { Model = "a/b" }));
        await Wait.UntilAsync(() => session.State.Download.Log.Any(l => l.StartsWith("Downloading ", StringComparison.Ordinal)));
        session.CancelDownload();
        await Wait.UntilAsync(() => session.State.Download.Phase == TaskPhase.Cancelled);
        if (begun) await Wait.UntilAsync(() => session.State.Download.Message != "Download stopped.");
        else await Task.Delay(300);
        Assert.Equal(begun ? $"Download stopped. The unfinished file qwen-Q4_K_M.gguf.part stays in {fake.Dir}." : "Download stopped.",
            session.State.Download.Message);
    }

    [Fact]
    public void Plan_ReadsLlmfitsLines_AlsoForAModelInParts()
    {
        Assert.Null(DownloadText.Plan(["Fetching available files from a/b...", "Selected m.gguf (0.4 GB) for 16 GB memory budget"]));
        var one = DownloadText.Plan(["", @"Downloading m Q4.gguf (0.4 GB) to C:\my models (2.0 GB) to keep"])!;
        Assert.Equal(("m Q4.gguf", "0.4 GB", @"C:\my models (2.0 GB) to keep"), (Assert.Single(one.Files), one.Size, one.Folder));
        var parts = DownloadText.Plan(["Detected sharded model: 2 parts (total 40.0 GB)", "  [1/2] Q8/m-00001-of-00002.gguf (20.0 GB)",
            "  [2/2] Q8/m-00002-of-00002.gguf (20.0 GB)", "", @"Downloading Q8/m-00001-of-00002.gguf (40.0 GB) to D:\models"])!;
        Assert.Equal(["m-00001-of-00002.gguf", "m-00002-of-00002.gguf"], parts.Files);
        Assert.Equal("40.0 GB", parts.Size);
    }
}
