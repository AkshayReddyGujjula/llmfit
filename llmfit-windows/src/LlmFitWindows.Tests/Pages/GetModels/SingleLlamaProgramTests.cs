using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>Chat with a llama.cpp that is one single llama.exe: it starts "llama.exe cli", chosen as llmfit chooses.</summary>
public sealed class SingleLlamaProgramTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(TestPaths.Scratch, "one-llama-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Folder(params string[] programs)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, Guid.NewGuid().ToString("N")[..6])).FullName;
        foreach (var program in programs) File.WriteAllText(Path.Combine(folder, program), "");
        return folder;
    }

    [Fact]
    public void LlamaExe_IsUsedOnlyWithoutTheSeparatePrograms()
    {
        var one = Folder("llama.exe");
        var both = Folder("llama.exe", "llama-cli.exe", "llama-server.exe");
        Assert.Equal([Path.Combine(one, "llama.exe"), "cli"], ChatTerminal.ChatProgram(one, singleProgram: true));
        Assert.Equal([Path.Combine(both, "llama-cli.exe")], ChatTerminal.ChatProgram($"{one};{both}", singleProgram: true));
        Assert.Null(ChatTerminal.ChatProgram($"{one};{Folder("llama-server.exe")}", singleProgram: true));
        Assert.Null(ChatTerminal.ChatProgram(one, singleProgram: false)); // llmfit found no llama.cpp: another "llama"
    }
}
