using System.Text.Json;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>
/// A small JSON Schema validator for the keywords llmfit's own schemas use (llmfit-core\data\schema.json and
/// llmfit-core\data\hardware\schema.json): type, properties, required, additionalProperties, items, enum, const,
/// oneOf, allOf, if/then, $ref to #/$defs or #/definitions, minimum, maximum, exclusiveMinimum, minLength,
/// pattern, uniqueItems. "format" and annotations are ignored. Unknown keywords fail loudly, so a schema change
/// cannot silently weaken the check.
/// </summary>
public sealed class MiniJsonSchema
{
    private static readonly HashSet<string> Known =
    [
        "$schema", "$id", "$defs", "definitions", "$ref", "title", "description", "type", "properties", "required",
        "additionalProperties", "items", "enum", "const", "oneOf", "allOf", "if", "then", "minimum", "maximum",
        "exclusiveMinimum", "minLength", "pattern", "uniqueItems", "format", "examples", "default", "$comment",
    ];

    private readonly JsonElement _root;

    public MiniJsonSchema(JsonElement root) => _root = root;

    public List<string> Validate(JsonElement value)
    {
        var errors = new List<string>();
        Check(_root, value, "$", errors);
        return errors;
    }

    private void Check(JsonElement schema, JsonElement v, string path, List<string> errors)
    {
        if (schema.ValueKind == JsonValueKind.True) return;
        if (schema.ValueKind == JsonValueKind.False) { errors.Add($"{path}: not allowed"); return; }
        foreach (var kw in schema.EnumerateObject())
            if (!Known.Contains(kw.Name)) throw new NotSupportedException($"schema keyword {kw.Name} is not supported");

        if (schema.TryGetProperty("$ref", out var r))
        {
            Check(Resolve(r.GetString()!), v, path, errors);
        }
        if (schema.TryGetProperty("type", out var type) && !TypeMatches(type, v))
        {
            errors.Add($"{path}: type {v.ValueKind} does not match {type.GetRawText()}");
            return;
        }
        if (schema.TryGetProperty("const", out var c) && !JsonEqual(c, v)) errors.Add($"{path}: not the const {c.GetRawText()}");
        if (schema.TryGetProperty("enum", out var en) && !en.EnumerateArray().Any(e => JsonEqual(e, v)))
            errors.Add($"{path}: {v.GetRawText()} not in enum");
        if (schema.TryGetProperty("allOf", out var all))
            foreach (var s in all.EnumerateArray()) Check(s, v, path, errors);
        if (schema.TryGetProperty("oneOf", out var one))
        {
            var passing = one.EnumerateArray().Count(s => { var e = new List<string>(); Check(s, v, path, e); return e.Count == 0; });
            if (passing != 1) errors.Add($"{path}: matches {passing} oneOf branches, not 1");
        }
        if (schema.TryGetProperty("if", out var iff))
        {
            var e = new List<string>();
            Check(iff, v, path, e);
            if (e.Count == 0 && schema.TryGetProperty("then", out var then)) Check(then, v, path, errors);
        }
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
            {
                var d = v.GetDouble();
                if (schema.TryGetProperty("minimum", out var min) && d < min.GetDouble()) errors.Add($"{path}: {d} < minimum");
                if (schema.TryGetProperty("maximum", out var max) && d > max.GetDouble()) errors.Add($"{path}: {d} > maximum");
                if (schema.TryGetProperty("exclusiveMinimum", out var xmin) && d <= xmin.GetDouble()) errors.Add($"{path}: {d} <= exclusiveMinimum");
                break;
            }
            case JsonValueKind.String:
            {
                var s = v.GetString()!;
                if (schema.TryGetProperty("minLength", out var ml) && s.Length < ml.GetInt32()) errors.Add($"{path}: shorter than minLength");
                if (schema.TryGetProperty("pattern", out var pat) && !Regex.IsMatch(s, pat.GetString()!)) errors.Add($"{path}: \"{s}\" does not match {pat.GetString()}");
                break;
            }
            case JsonValueKind.Array:
            {
                var items = v.EnumerateArray().ToList();
                if (schema.TryGetProperty("items", out var itemSchema))
                    for (var i = 0; i < items.Count; i++) Check(itemSchema, items[i], $"{path}[{i}]", errors);
                if (schema.TryGetProperty("uniqueItems", out var u) && u.GetBoolean()
                    && items.Select(x => x.GetRawText()).Distinct().Count() != items.Count)
                    errors.Add($"{path}: items are not unique");
                break;
            }
            case JsonValueKind.Object:
            {
                var props = schema.TryGetProperty("properties", out var p) ? p : default;
                if (schema.TryGetProperty("required", out var req))
                    foreach (var name in req.EnumerateArray())
                        if (!v.TryGetProperty(name.GetString()!, out _)) errors.Add($"{path}: required {name.GetString()} is missing");
                foreach (var member in v.EnumerateObject())
                {
                    if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty(member.Name, out var ps))
                        Check(ps, member.Value, $"{path}.{member.Name}", errors);
                    else if (schema.TryGetProperty("additionalProperties", out var ap))
                        Check(ap, member.Value, $"{path}.{member.Name}", errors);
                }
                break;
            }
        }
    }

    private JsonElement Resolve(string reference)
    {
        if (!reference.StartsWith("#/", StringComparison.Ordinal)) throw new NotSupportedException("only local $ref is supported: " + reference);
        var node = _root;
        foreach (var part in reference[2..].Split('/')) node = node.GetProperty(part);
        return node;
    }

    private static bool TypeMatches(JsonElement type, JsonElement v)
    {
        if (type.ValueKind == JsonValueKind.Array) return type.EnumerateArray().Any(t => TypeMatches(t, v));
        return type.GetString() switch
        {
            "null" => v.ValueKind == JsonValueKind.Null,
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "object" => v.ValueKind == JsonValueKind.Object,
            "array" => v.ValueKind == JsonValueKind.Array,
            "string" => v.ValueKind == JsonValueKind.String,
            "number" => v.ValueKind == JsonValueKind.Number,
            "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out _),
            var t => throw new NotSupportedException("type " + t),
        };
    }

    private static bool JsonEqual(JsonElement a, JsonElement b) => a.ValueKind switch
    {
        JsonValueKind.Number => b.ValueKind == JsonValueKind.Number && a.GetDouble() == b.GetDouble(),
        _ => a.GetRawText() == b.GetRawText(),
    };
}
