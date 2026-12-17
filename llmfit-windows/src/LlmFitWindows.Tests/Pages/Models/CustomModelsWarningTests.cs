using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>llmfit answers without the user's own models file when it cannot read it: Models says so.</summary>
[Collection(ProcessCollection.Name)]
public sealed class CustomModelsWarningTests
{
    [Theory]
    [InlineData("Warning: skipping custom models: invalid JSON in C:\\a b\\m.json: expected value at line 1 column 1\r\n", "invalid JSON in C:\\a b\\m.json: expected value at line 1 column 1")]
    [InlineData("something else\nWarning: skipping custom models: cannot read C:\\m.json: Access is denied. (os error 5)\nmore", "cannot read C:\\m.json: Access is denied. (os error 5)")]
    [InlineData("Warning: the cache is old\n", null)]
    [InlineData("Warning: skipping custom models: ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_this_warning_gives_a_reason(string? stderr, string? reason) => Assert.Equal(reason, CustomModelsWarning.Reason(stderr));

    [Theory]
    [InlineData("Warning: skipping custom models: invalid JSON in C:\\m.json: expected value at line 1 column 1\n",
        "Your own models are not in this list, because llmfit skipped the file: invalid JSON in C:\\m.json: expected value at line 1 column 1.")]
    [InlineData("Warning: something new\n", null)]
    public async Task The_reason_stays_with_the_rows_of_a_call_that_succeeded(string stderr, string? sentence)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { err = stderr }, new { @out = """{"models":[{"name":"m/a","provider":"m","fit_level":"Good"}]}""" } } });
        using var runner = fake.Runner();
        var load = await ModelsLoader.FitAsync(new LlmFitClient(runner), ModelsQuery.Default, null, default);
        Assert.True(load.IsReady, load.Message);
        Assert.Single(load.Rows);
        Assert.Equal(sentence, load.CustomModelsSkipped is { } reason ? CustomModelsWarning.Sentence(reason) : null);
        Assert.Equal(load.CustomModelsSkipped, KnownMakers.From(load).CustomModelsSkipped); // the makers' table says it too
    }
}
