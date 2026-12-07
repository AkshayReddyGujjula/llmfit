using System.Text.Json;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>Contract checks for diff, plan, concurrency, storage and hf-search fixtures.</summary>
internal static class StageThreeContract
{
    public static void Check(RealFixture f)
    {
        if (f.Format == "json")
        {
            using var doc = JsonDocument.Parse(f.StdoutBytes);
            Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        }
        else
        {
            Assert.NotEmpty(f.StdoutBytes);
        }
    }
}
