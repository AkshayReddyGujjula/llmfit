using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Updates;

namespace LlmFitWindows.Tests.Pages.Updates;

public sealed class UpdatesCacheWarningsTests
{
    [Fact]
    public void WarningAccompaniesSuccessfulCacheAnswers()
    {
        const string warning = "Warning: could not parse OLLAMA_CONTEXT_LENGTH='32k'";
        const string statusText = "No cache found at cache.json";
        var status = CatalogueStatus.FromResult(new LlmFitResult<string>
        {
            Status = LlmFitStatus.Ok, Value = statusText, Stderr = warning,
        });
        var clear = CatalogueResult.FromOutcome(new LongCommandOutcome
        {
            State = LongCommandState.Done, StdoutLines = ["Cache is already empty."], StderrLines = [warning],
        }, clearing: true);

        Assert.False(status.Failed);
        Assert.Equal(CatalogueStatus.NoUpdateMeaning, status.Meaning);
        Assert.Equal(statusText + "\n\n" + warning, status.Text);
        Assert.Equal(LongCommandState.Done, clear.State);
        Assert.Equal("Cache is already empty.\n\n" + warning, clear.Detail);
    }
}
