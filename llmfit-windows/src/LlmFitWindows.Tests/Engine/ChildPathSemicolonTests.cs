using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Tests.Engine;

/// <summary>A folder name with ";" is one folder on PATH when it stands in quotes.</summary>
public sealed class ChildPathSemicolonTests
{
    private static string PathFor(string? llamaCpp, string own, string windows = "")
    {
        var env = new Dictionary<string, string?> { ["LLAMA_CPP_PATH"] = llamaCpp, ["PATH"] = own };
        ChildPath.Set(env, (name, t) => name == "PATH" && t == EnvironmentVariableTarget.Machine ? windows : null);
        return env["PATH"]!;
    }

    [Theory]
    [InlineData(@"C:\Tools\llama;stable")]
    [InlineData(@"""C:\Tools\llama;stable""")]
    public void TheLlamaCppFolder_IsOneEntryInQuotes(string folder) =>
        Assert.Equal(@"""C:\Tools\llama;stable"";C:\a", PathFor(folder, @"C:\a"));

    [Fact]
    public void AListSeparatorAtTheEndOfTheVariable_IsNotPartOfTheFolder() =>
        Assert.Equal(@"C:\llama;C:\a", PathFor(@"C:\llama;", @"C:\a"));

    [Fact]
    public void QuotedEntries_StayWhole_AndAreThereOnce() =>
        Assert.Equal(@"C:\llama;""C:\x;y"";C:\a;""C:\p;q""", PathFor(@"C:\llama", @"""C:\x;y"";C:\a", @"C:\a;""C:\X;Y\"";""C:\p;q"""));

    [Fact]
    public void WithoutWmic_KeepsQuotedEntriesWhole() =>
        Assert.Equal(@"""C:\x;y"";C:\a", ChildPath.WithoutWmic(@"""C:\x;y"";C:\Windows\System32\Wbem;C:\a"));

    [Fact]
    public void AQuoteThatIsNeverClosed_ChangesNothing() =>
        Assert.Equal(@"""C:\x;C:\a;C:\b", PathFor(null, @"""C:\x;C:\a", @"C:\b"));
}
