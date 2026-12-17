using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>A long error of llmfit is shortened in the middle, not at the line that names it.</summary>
public sealed class LongErrorTests
{
    [Fact]
    public void ManyModelFiles_KeepTheLineThatNamesTheError()
    {
        string[] lines = ["Model 'x' not found.", "", @"Available models in D:\models:",
            .. Enumerable.Range(1, 80).Select(i => $"  m{i}.gguf"), "", "Use 'llmfit download <model>' to download a model first."];
        var shown = GetModelsSession.ErrorLinesOf(new LongCommandOutcome { State = LongCommandState.Failed, StderrLines = lines });
        Assert.Equal(60, shown.Count);
        Assert.Equal(lines[..4], shown.Take(4));
        Assert.Equal(lines[^1], shown[^1]);
        Assert.True(new GetModelsViewState
        {
            LlamaCppRunToolsAvailable = false,
            Server = new ServerState { Phase = ServerPhase.Failed, ErrorLines = shown },
        }.ModelAndLlamaCppMissing);
    }
}
