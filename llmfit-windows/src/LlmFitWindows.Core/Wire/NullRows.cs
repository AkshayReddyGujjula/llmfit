using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

/// <summary>
/// Finds a null entry inside a list of a parsed llmfit document (<c>{"models":[null]}</c>,
/// <c>{"system":{"gpus":[null]}}</c>). Pages treat list entries as rows that are always there, so a document with
/// one is bad output. A missing optional key stays null and is fine; raw maps (profile fields, unknown keys) are
/// passed through as llmfit printed them.
/// </summary>
internal static class NullRows
{
    private const int MaxDepth = 32;
    private static readonly ConcurrentDictionary<Type, (PropertyInfo Property, string Name)[]> s_properties = new();

    /// <summary>The JSON path of the first null list entry in <paramref name="document"/>, or null when there is none.</summary>
    public static string? Find(object document, string root = "$") => Walk(document, root, 0);

    private static string? Walk(object node, string path, int depth)
    {
        if (depth > MaxDepth) return null;
        foreach (var (property, name) in PropertiesOf(node.GetType()))
        {
            var value = property.GetValue(node);
            if (value is null or string or IDictionary) continue;
            var here = $"{path}.{name}";
            if (value is IEnumerable list)
            {
                var i = 0;
                foreach (var item in list)
                {
                    if (item is null) return $"{here}[{i}]";
                    if (IsWireType(item.GetType()) && Walk(item, $"{here}[{i}]", depth + 1) is { } inner) return inner;
                    i++;
                }
            }
            else if (IsWireType(value.GetType()) && Walk(value, here, depth + 1) is { } inner)
            {
                return inner;
            }
        }
        return null;
    }

    private static bool IsWireType(Type t) => t.IsClass && t.Namespace == typeof(NullRows).Namespace;

    /// <summary>The serialised, reference-typed properties of a wire type, with their JSON names.</summary>
    private static (PropertyInfo, string)[] PropertiesOf(Type t) => s_properties.GetOrAdd(t, static type => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType
                    && p.GetCustomAttribute<JsonIgnoreAttribute>() is null
                    && p.GetCustomAttribute<JsonExtensionDataAttribute>() is null)
        .Select(p => (p, p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name))
        .ToArray());
}
