using System.Text.Json;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>Compares two JSON documents by shape: the key paths and JSON types, not the values. Null matches any
/// type, and a path under an array that is empty on one side is not a difference (different models may simply
/// have no GGUF sources).</summary>
public static class JsonShape
{
    public static List<string> Differences(JsonElement a, JsonElement b)
    {
        var pa = Paths(a);
        var pb = Paths(b);
        var problems = new List<string>();
        foreach (var p in pa.Keys.Union(pb.Keys).Order(StringComparer.Ordinal))
        {
            var inA = pa.TryGetValue(p, out var ta);
            var inB = pb.TryGetValue(p, out var tb);
            if (!inA || !inB)
            {
                var other = inA ? pb : pa;
                if (Ancestors(p).Any(anc => anc.EndsWith("[]", StringComparison.Ordinal) && !other.ContainsKey(anc))) continue;
                problems.Add($"{p}: only in {(inA ? "the first" : "the second")}");
                continue;
            }
            var sa = ta!.Where(t => t != "null").ToHashSet();
            var sb = tb!.Where(t => t != "null").ToHashSet();
            if (sa.Count > 0 && sb.Count > 0 && !sa.SetEquals(sb))
                problems.Add($"{p}: {string.Join("/", sa)} vs {string.Join("/", sb)}");
        }
        return problems;
    }

    public static Dictionary<string, HashSet<string>> Paths(JsonElement e)
    {
        var d = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        Walk(e, "$", d);
        return d;
    }

    private static void Walk(JsonElement e, string path, Dictionary<string, HashSet<string>> d)
    {
        if (!d.TryGetValue(path, out var set)) d[path] = set = [];
        set.Add(e.ValueKind switch
        {
            JsonValueKind.Null => "null",
            JsonValueKind.True or JsonValueKind.False => "bool",
            JsonValueKind.Number => "number",
            JsonValueKind.String => "string",
            JsonValueKind.Array => "array",
            _ => "object",
        });
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject()) Walk(p.Value, $"{path}.{p.Name}", d);
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var x in e.EnumerateArray()) Walk(x, path + "[]", d);
    }

    private static IEnumerable<string> Ancestors(string p)
    {
        yield return p;
        while (true)
        {
            if (p.EndsWith("[]", StringComparison.Ordinal)) p = p[..^2];
            else
            {
                var cut = p.LastIndexOf('.');
                if (cut <= 0) yield break;
                p = p[..cut];
            }
            yield return p;
        }
    }
}
