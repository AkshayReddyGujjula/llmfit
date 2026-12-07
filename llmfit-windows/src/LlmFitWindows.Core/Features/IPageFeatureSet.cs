using System.Reflection;

namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features one page implements, as ids from <c>docs\feature-inventory.md</c>. Each page declares its
/// own in <c>Core\Features\&lt;Page&gt;Features.cs</c>:
/// <code>
/// public sealed class ThisPcFeatures : IPageFeatureSet
/// {
///     public AppPage Page => AppPage.ThisPc;
///     public IReadOnlyCollection&lt;string&gt; FeatureIds { get; } = ["cmd-system", "cmd-hardware-list", "cmd-doctor"];
/// }
/// </code>
/// The gate 6 test reads the inventory and fails if an "app" row has no page declaring it (or a different page
/// declares it), or a page declares an id that is not an "app" row.
/// </summary>
public interface IPageFeatureSet
{
    /// <summary>The page that implements these features.</summary>
    AppPage Page { get; }

    /// <summary>Inventory ids (the table's Id column) this page implements.</summary>
    IReadOnlyCollection<string> FeatureIds { get; }
}

/// <summary>Finds every <see cref="IPageFeatureSet"/> in the Core assembly by reflection.</summary>
public static class PageFeatureSets
{
    /// <summary>One instance of every public or internal, non-abstract class in <paramref name="assembly"/> (Core by
    /// default) that implements <see cref="IPageFeatureSet"/> and has a parameterless constructor.</summary>
    public static IReadOnlyList<IPageFeatureSet> Discover(Assembly? assembly = null)
    {
        assembly ??= typeof(IPageFeatureSet).Assembly;
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t is not null).ToArray()!;
        }
        return types
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IPageFeatureSet).IsAssignableFrom(t)
                        && t.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (IPageFeatureSet)Activator.CreateInstance(t, nonPublic: true)!)
            .ToList();
    }

    /// <summary>Every declared id with the page that declares it. An id declared twice appears twice.</summary>
    public static IReadOnlyList<(string Id, AppPage Page, string DeclaredBy)> Declarations(IEnumerable<IPageFeatureSet> sets) =>
        sets.SelectMany(s => s.FeatureIds.Select(id => (id, s.Page, s.GetType().Name))).ToList();
}
