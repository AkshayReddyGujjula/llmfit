using System.Globalization;
using System.Text.Json;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Benchmark;

/// <summary>The expected texts are what Rust's <c>{:.1}</c> and <c>{:.0}</c> print for the same values, because llmfit's
/// text output uses these two.</summary>
public class BenchTextTests
{
    [Theory]
    [InlineData("37.20882013844375", "37.2")]
    [InlineData("37.11646168275892", "37.1")]
    [InlineData("37.3325300036566", "37.3")]
    [InlineData("29.96", "30.0")]
    [InlineData("300", "300.0")]
    [InlineData("0.4371", "0.4")]
    [InlineData("0.04", "0.0")]
    [InlineData("0", "0.0")]
    [InlineData("0.0", "0.0")]
    [InlineData("123456789012.345", "123456789012.3")]
    [InlineData("1e3", "1000.0")]
    [InlineData(null, "-")]
    public void Speed_and_quality_have_one_decimal(string? json, string shown) =>
        Assert.Equal(shown, BenchText.OneDecimal(Number(json)));

    [Theory]
    [InlineData("8062.6525999999985", "8063")]
    [InlineData("8035.887199999999", "8036")]
    [InlineData("8082.667", "8083")]
    [InlineData("300.0", "300")]
    [InlineData("310.5", "310")]
    [InlineData("0.37", "0")]
    [InlineData("0", "0")]
    [InlineData("123456789012.345", "123456789012")]
    [InlineData(null, "-")]
    public void Milliseconds_and_average_tokens_have_no_decimals(string? json, string shown) =>
        Assert.Equal(shown, BenchText.Whole(Number(json)));

    [Theory]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    public void The_region_of_Windows_changes_nothing(string culture)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            Assert.Equal("37.2", BenchText.OneDecimal(Number("37.20882013844375")));
            Assert.Equal("8063", BenchText.Whole(Number("8062.6525999999985")));
            Assert.Equal("-", BenchText.OneDecimal(null));
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }

    private static LlmNumber? Number(string? json) => JsonSerializer.Deserialize<LlmNumber?>(json ?? "null");
}
