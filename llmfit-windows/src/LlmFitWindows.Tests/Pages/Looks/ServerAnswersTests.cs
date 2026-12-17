using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Looks;

/// <summary>No llama.cpp program found, but something answers on its port: llmfit then calls the provider
/// available and running. The words say what is known, and only in exactly this case; with a found program
/// nothing changes.</summary>
public sealed class ServerAnswersTests
{
    private static ProviderStatusView Provider(bool? available, bool? running, string? cli, string? server) =>
        ThisPcViewStateBuilder.BuildSystem(new SystemDocument
        {
            Providers = new Dictionary<string, ProviderStatus>
            {
                ["llama.cpp"] = new() { Available = available, ServerRunning = running, LlamaCliPath = cli, LlamaServerPath = server },
            },
        }).Providers.Single();

    [Fact]
    public void Something_answering_with_no_program_found_is_said_plainly()
    {
        var p = Provider(available: true, running: true, cli: null, server: null);
        Assert.Equal("Something answers on its port", p.AvailableText);
        Assert.Equal("Something answers on its port", p.ServerRunningText);
    }

    [Fact]
    public void A_found_program_keeps_available_and_running()
    {
        var p = Provider(available: true, running: true, cli: "llama-cli.exe", server: null);
        Assert.Equal("Available", p.AvailableText);
        Assert.Equal("Running", p.ServerRunningText);
    }

    [Fact]
    public void Nothing_answering_keeps_not_detected_and_not_running()
    {
        var p = Provider(available: false, running: false, cli: null, server: null);
        Assert.Equal("Not detected", p.AvailableText);
        Assert.Equal("Not running", p.ServerRunningText);
    }
}
