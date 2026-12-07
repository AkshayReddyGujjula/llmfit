using System.Text.Json;
using System.Text.Json.Nodes;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>llmfit ships two JSON schemas that cover command output: the catalogue schema (the entries printed by
/// <c>list</c> and <c>search</c>) and the hardware profile schema (the <c>profile</c> printed by
/// <c>hardware show</c>). The real fixtures are validated against them.</summary>
public sealed class SchemaTests
{
    private static MiniJsonSchema Load(params string[] parts)
    {
        var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine([TestPaths.RepoRoot, "llmfit-core", "data", .. parts])));
        return new MiniJsonSchema(doc.RootElement.Clone());
    }

    [Theory]
    [InlineData("search-qwen")]
    [InlineData("search-none")]
    [InlineData("list")]
    public void CatalogueEntries_MatchLlmFitsCatalogueSchema(string fixture)
    {
        var schema = Load("schema.json");
        using var doc = JsonDocument.Parse(Fixtures.Bytes(fixture));
        var errors = schema.Validate(doc.RootElement);
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
    }

    [Fact]
    public void HardwareShowProfile_MatchesLlmFitsProfileSchema()
    {
        var schema = Load("hardware", "schema.json");
        using var doc = JsonDocument.Parse(Fixtures.Bytes("hardware-show"));
        var errors = schema.Validate(doc.RootElement.GetProperty("profile"));
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
    }

    [Fact]
    public void TheValidator_CatchesABrokenEntry()
    {
        var schema = Load("schema.json");
        var node = JsonNode.Parse(Fixtures.Bytes("search-qwen"))!.AsArray();
        node[0]!.AsObject().Remove("name");
        node[1]!["context_length"] = "long";
        using var doc = JsonDocument.Parse(node.ToJsonString());
        var errors = schema.Validate(doc.RootElement);
        Assert.Contains(errors, e => e.Contains("name"));
        Assert.Contains(errors, e => e.Contains("context_length"));
    }
}
