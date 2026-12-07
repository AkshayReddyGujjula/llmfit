using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>
/// Walks llmfit's raw JSON and the parsed wire object side by side. Every value must come through unchanged:
/// numbers with the exact text llmfit printed, strings, booleans and nulls equal. Every key llmfit printed must
/// land on a wire property (or an extension-data bag); keys the wire types do not cover are collected so a test
/// can show them.
/// </summary>
public static class WireMirror
{
    public static List<string> Compare(JsonElement json, object? value)
    {
        var unmapped = new List<string>();
        Walk(json, value, "$", unmapped);
        return unmapped;
    }

    private static void Walk(JsonElement json, object? value, string path, List<string> unmapped)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.Null:
                if (value is JsonElement je) Assert.Equal(JsonValueKind.Null, je.ValueKind);
                else Assert.True(value is null, $"{path}: llmfit printed null, parsed {value}");
                return;
            case JsonValueKind.Number:
                if (value is JsonElement jn) { Assert.Equal(json.GetRawText(), jn.GetRawText()); return; }
                var n = Assert.IsType<LlmNumber>(value);
                Assert.True(json.GetRawText() == n.Text, $"{path}: llmfit printed {json.GetRawText()}, parsed {n.Text}");
                return;
            case JsonValueKind.String:
                if (value is JsonElement js) { Assert.Equal(json.GetString(), js.GetString()); return; }
                Assert.True(json.GetString() == (string?)value, $"{path}: llmfit printed \"{json.GetString()}\", parsed \"{value}\"");
                return;
            case JsonValueKind.True:
            case JsonValueKind.False:
                if (value is JsonElement jb) { Assert.Equal(json.ValueKind, jb.ValueKind); return; }
                Assert.True(json.GetBoolean() == (bool?)value, $"{path}: bool differs");
                return;
            case JsonValueKind.Array:
            {
                if (value is JsonElement ja) { Assert.Equal(json.GetRawText(), ja.GetRawText()); return; }
                var list = Assert.IsAssignableFrom<IEnumerable>(value).Cast<object?>().ToList();
                var items = json.EnumerateArray().ToList();
                Assert.True(items.Count == list.Count, $"{path}: {items.Count} items printed, {list.Count} parsed");
                for (var i = 0; i < items.Count; i++) Walk(items[i], list[i], $"{path}[{i}]", unmapped);
                return;
            }
            case JsonValueKind.Object:
            {
                Assert.True(value is not null, $"{path}: llmfit printed an object, parsed null");
                if (value is JsonElement jo) { Assert.Equal(json.GetRawText(), jo.GetRawText()); return; }
                if (value is IDictionary dict)
                {
                    foreach (var p in json.EnumerateObject())
                    {
                        Assert.True(dict.Contains(p.Name), $"{path}.{p.Name}: missing from the parsed map");
                        Walk(p.Value, dict[p.Name], $"{path}.{p.Name}", unmapped);
                    }
                    return;
                }
                var type = value!.GetType();
                var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Select(pi => (pi, name: pi.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name))
                    .Where(x => x.name is not null)
                    .ToDictionary(x => x.name!, x => x.pi);
                var extra = type.GetProperties().FirstOrDefault(pi => pi.GetCustomAttribute<JsonExtensionDataAttribute>() is not null);
                var bag = extra?.GetValue(value) as IDictionary<string, JsonElement>;
                foreach (var p in json.EnumerateObject())
                {
                    if (props.TryGetValue(p.Name, out var pi)) Walk(p.Value, pi.GetValue(value), $"{path}.{p.Name}", unmapped);
                    else if (bag is not null && bag.TryGetValue(p.Name, out var kept)) Assert.Equal(p.Value.GetRawText(), kept.GetRawText());
                    else unmapped.Add(Generalise($"{path}.{p.Name}"));
                }
                return;
            }
        }
    }

    /// <summary>"$.models[3].x" becomes "$.models[].x", so a missing key is listed once.</summary>
    private static string Generalise(string path) => System.Text.RegularExpressions.Regex.Replace(path, @"\[\d+\]", "[]");
}
