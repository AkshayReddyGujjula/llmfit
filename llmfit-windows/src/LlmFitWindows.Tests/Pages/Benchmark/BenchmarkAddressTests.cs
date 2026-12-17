using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

public sealed class BenchmarkAddressTests
{
    [Theory]
    [InlineData("  host:8080/v1///  ", "http://host:8080")]
    [InlineData("localhost:1234", "http://localhost:1234")]
    [InlineData("192.168.1.5:8080", "http://192.168.1.5:8080")]
    public void TypedAddressUsesTheServerBaseUrl(string typed, string expected)
    {
        var request = new BenchmarkRequest { Provider = "llamacpp", Url = typed };
        Assert.Contains("--url=" + expected, request.ToInvocation().Flags);
        var server = new BenchServer { Ready = true, Url = expected };
        Assert.True(server.IsUsedBy(request));
    }

    [Theory]
    [InlineData("http://")]
    [InlineData("ftp://host:8080")]
    [InlineData("host")]
    [InlineData("host:notaport")]
    [InlineData("two words:8080")]
    public void TextThatCannotBeAnAddressIsRefused(string typed)
    {
        Assert.Throws<FormatException>(() => new BenchmarkRequest { Provider = "llamacpp", Url = typed }.ToInvocation());
    }
}
