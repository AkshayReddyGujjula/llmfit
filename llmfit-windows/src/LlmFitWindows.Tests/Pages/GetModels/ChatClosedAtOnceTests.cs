using System.Diagnostics;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>A chat window that closes by itself at once, as where a company blocks the command prompt.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ChatClosedAtOnceTests
{
    /// <summary>The real launcher with a window that ends at once, or stays.</summary>
    private sealed class Window(string arguments) : ITerminalLauncher
    {
        public ITerminalSession? TryOpen(ProcessStartInfo start, out string? reason)
        {
            start.Arguments = arguments;
            return new ConsoleTerminalLauncher().TryOpen(start, out reason);
        }
    }

    [Theory]
    [InlineData("/d /c exit", false, GetModelsSession.ChatClosedAtOnce)]
    [InlineData("/d /k", true, "Terminal chat ended.")] // Stop chat is no surprise
    public async Task TheReasonIsNamed_OnlyWhenTheWindowClosedByItself(string arguments, bool stop, string message)
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        ConsoleTerminalLauncher.HideWindowForTests = true;
        try
        {
            var session = new GetModelsSession(host, new TestNetwork(), new Window(arguments));
            Assert.True((await session.OpenChatAsync(new RunRequest { Model = "a" })).Opened);
            if (stop) session.StopChat();
            await Wait.UntilAsync(() => !session.State.ChatRunning);
            Assert.Equal(message, session.State.Chat.Message);
        }
        finally { ConsoleTerminalLauncher.HideWindowForTests = false; }
    }
}
