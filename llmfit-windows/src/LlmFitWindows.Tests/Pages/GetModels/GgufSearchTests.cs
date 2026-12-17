using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.GetModels;

public sealed class GgufSearchTests
{
    [Theory]
    [InlineData("Qwen/Qwen2.5-Coder-7B-Instruct-AWQ", "Qwen2.5-Coder-7B-Instruct GGUF")]
    [InlineData("Qwen/Qwen2.5-Coder-7B-Instruct-GPTQ-Int4", "Qwen2.5-Coder-7B-Instruct GGUF")]
    [InlineData("letechlead/MiMo-V2.6-Distill-Qwen-9B-INT4-W4A16-AutoRound", "MiMo-V2.6-Distill-Qwen-9B GGUF")]
    [InlineData("cyankiwi/Qwen3-VL-8B-Instruct-AWQ-4bit", "Qwen3-VL-8B-Instruct GGUF")]
    [InlineData("gaurav0506/rag-cpt-qwen2.5-coder-3b", "rag-cpt-qwen2.5-coder-3b GGUF")]
    [InlineData("RedHatAI/Qwen3.5-9B-quantized.w4a16", "Qwen3.5-9B GGUF")]
    [InlineData("RedHatAI/Qwen3.5-9B-FP8-dynamic", "Qwen3.5-9B GGUF")]
    [InlineData("unsloth/DeepSeek-R1-Distill-Qwen-7B-unsloth-bnb-4bit", "DeepSeek-R1-Distill-Qwen-7B GGUF")]
    [InlineData("owner/some_model_awq_int8", "some_model GGUF")]
    [InlineData("owner/Model-8bit-MLX", "Model GGUF")]
    [InlineData("owner/Model-AutoRound-GPTQ", "Model GGUF")]
    [InlineData("bartowski/Qwen2.5-0.5B-Instruct-GGUF", "Qwen2.5-0.5B-Instruct GGUF")]
    [InlineData("Qwen2.5-7B-Instruct-AWQ", "Qwen2.5-7B-Instruct GGUF")] // without an owner
    [InlineData("owner/AWQ-4bit", "AWQ GGUF")] // only marks: never an empty name
    [InlineData("owner/-AWQ", "AWQ GGUF")] // and never a word that llmfit takes for an option
    [InlineData("owner/", "owner GGUF")]
    public void Words_AreTheModelNameWithoutOtherFormats(string model, string words) =>
        Assert.Equal(words, GgufSearch.Words(model));

    [Theory]
    [InlineData("Qwen/Qwen2.5-7B-Instruct", "text-generation", "text-generation  |  May hold no GGUF file. List files shows it.")]
    [InlineData("gguf-org/Qwen2.5-VL-7B", "", "-  |  May hold no GGUF file. List files shows it.")] // only the owner says it
    [InlineData("bartowski/Qwen2.5-7B-Instruct-GGUF", "text-generation", "text-generation")]
    [InlineData("owner/qwen-gguf-q4", "", "-")]
    public void SearchResultWithoutGgufInItsName_SaysSo(string repository, string type, string line) =>
        Assert.Equal(line, GgufSearch.RowLine(new HfSearchRow(repository, type)));

    [Theory]
    [InlineData("No GGUF files found in repository 'Qwen/Qwen2.5-7B-Instruct'.", "Qwen/Qwen2.5-7B-Instruct")]
    [InlineData("No GGUF file found matching quantization 'Q9' in bartowski/X-GGUF.", null)]
    [InlineData("No GGUF models found for 'zzz'. Try a different search term.", null)]
    [InlineData("No GGUF files found in repository ''.", null)]
    public void OnlyLlmfitsOwnLine_MeansARepositoryWithoutGguf(string line, string? repository)
    {
        Assert.Equal(repository, new DownloadState { Phase = TaskPhase.Failed, ErrorLines = [line] }.RepositoryWithoutGguf);
        Assert.Equal(repository, new FileListState { Phase = TaskPhase.Failed, ErrorLines = [line] }.RepositoryWithoutGguf);
        Assert.Null(new DownloadState { Phase = TaskPhase.Cancelled, ErrorLines = [line] }.RepositoryWithoutGguf);
    }
}
