using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.Settings;

namespace LlmFitWindows.Tests.Pages;

/// <summary>What a person reads after a wrong number or folder: no variable names, no limits of the program's own types.</summary>
public sealed class InputTextTests
{
    [Theory]
    [InlineData("99999")]
    [InlineData("0")]
    [InlineData("not-a-port")]
    public void PortSaysWhatToType(string typed)
    {
        var errors = SettingsValidator.ValidateAll(new EngineOptions { LlamaServerPort = typed, VllmPort = typed }).Errors;
        Assert.Equal("The port must be a whole number from 1 to 65535.", errors[nameof(EngineOptions.LlamaServerPort)]);
        Assert.Equal("The port must be a whole number from 1 to 65535.", errors[nameof(EngineOptions.VllmPort)]);
    }

    [Fact]
    public void LlamaCppFolderIsCalledAFolder()
    {
        var error = LlamaCppSetting.Validate(@"C:\no-such-folder", _ => false).Error;
        Assert.Contains("Enter a folder that contains the llama.cpp programs", error);
        Assert.DoesNotContain("directory", error);
    }

    [Theory]
    [InlineData("8k", 1, CliInteger.Int32Max, "Context in tokens: enter a whole number of 1 or more.")]
    [InlineData("0", 1, CliInteger.Int32Max, "Context in tokens: enter a whole number of 1 or more.")]
    [InlineData("-5", 1, CliInteger.Int32Max, "Context in tokens: enter a whole number of 1 or more.")]
    [InlineData("++1", 1, CliInteger.Int32Max, "Context in tokens: enter a whole number of 1 or more.")]
    [InlineData("3000000000", 1, CliInteger.Int32Max, "Context in tokens: this number is too large.")]
    [InlineData("99999999999999999999999", 1, CliInteger.Int32Max, "Context in tokens: this number is too large.")]
    [InlineData("500", 1, 200, "Context in tokens: enter a whole number from 1 to 200.")]
    public void NumberBoxSaysWhatToType(string typed, ulong minimum, ulong maximum, string expected)
    {
        Assert.False(CliInteger.TryRead(typed, minimum, maximum, out _));
        Assert.Equal(expected, CliInteger.Refusal(typed, "Context in tokens", minimum, maximum));
    }
}
