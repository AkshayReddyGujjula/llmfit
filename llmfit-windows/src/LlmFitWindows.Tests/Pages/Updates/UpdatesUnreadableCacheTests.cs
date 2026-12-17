using LlmFitWindows.Core.ViewState.Updates;

namespace LlmFitWindows.Tests.Pages.Updates;

public sealed class UpdatesUnreadableCacheTests
{
    [Fact]
    public void ExistingCacheWithZeroModelsExplainsTheFallback()
    {
        var status = new CatalogueStatus("Cache file : cache.json\r\nModels     : 0\r\nLast update: today", false);
        Assert.Equal("The saved model list could not be read, so llmfit uses its built-in list until you choose Update to fetch it again.",
            status.Meaning);
    }
}
