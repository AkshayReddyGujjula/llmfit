using LlmFitWindows.Core.ViewState.Benchmark;

namespace LlmFitWindows.Tests.Pages.Benchmark;

public class ModelLabelTests
{
    [Theory]
    [InlineData(@"C:\Users\someone\.cache\llmfit\models\Qwen3-4B-Q4_K_M.gguf", "Qwen3-4B-Q4_K_M.gguf")]
    [InlineData("D:/models/a b.gguf", "a b.gguf")]
    [InlineData(@"\\server\share\m.gguf", "m.gguf")]
    [InlineData("/home/someone/m.gguf", "m.gguf")]
    [InlineData("Qwen/Qwen3-4B", "Qwen/Qwen3-4B")]
    [InlineData("llama3.2:3b", "llama3.2:3b")]
    [InlineData("hf.co/org/repo:Q4_K_M", "hf.co/org/repo:Q4_K_M")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_local_path_shows_as_its_file_name(string? model, string? shown) => Assert.Equal(shown, ModelLabel.Short(model));
}
