using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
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
    public static string? Find(object document, string root = "$")
    {
        var suffix = FindSuffix(document, 0);
        return suffix is null ? null : string.Concat(root, suffix);
    }

    /// <summary>Typed check for <see cref="CatalogModel"/> inside a top-level array; allocates the index path only on failure.</summary>
    public static string? FindInCatalogRow(CatalogModel row, int index)
    {
        var suffix = CheckCatalogModel(row);
        return suffix is null ? null : $"$[{index}]{suffix}";
    }

    private static string? FindSuffix(object document, int depth) => document switch
    {
        FitDocument d => CheckFitDocument(d),
        CatalogModel d => CheckCatalogModel(d),
        SystemDocument d => CheckSystemDocument(d),
        DiffDocument d => CheckDiffDocument(d),
        PlanDocument d => CheckPlanDocument(d),
        ConcurrencyDocument d => CheckConcurrencyDocument(d),
        StorageDocument d => CheckStorageDocument(d),
        HardwareListDocument d => CheckHardwareListDocument(d),
        HardwareShowDocument => null,
        HardwarePathDocument => null,
        BenchDocument d => CheckBenchDocument(d),
        FitModel d => CheckFitModel(d),
        SystemSpecs d => CheckSystemSpecs(d),
        GpuGroup d => CheckGpuGroup(d),
        DiffSystem d => CheckDiffSystem(d),
        DiffGpu d => CheckDiffGpu(d),
        DiffModel d => CheckDiffModel(d),
        RunPathPlan d => CheckRunPathPlan(d),
        ConcurrencyEstimate d => CheckConcurrencyEstimate(d),
        StorageEstimate d => CheckStorageEstimate(d),
        BenchResult d => CheckBenchResult(d),
        QualityResult d => CheckQualityResult(d),
        HfSearchResult d => CheckHfSearchResult(d),
        ScoreComponents or GgufSource or EstimateBasis or MeasuredTps or LayoutRefusal
            or PcieLink or ProviderStatus or HardwareProfileRow or HardwareProfileError
            or HardwareProfile or HardwareEffective or DoctorReport or ErrorDocument or ErrorInfo
            or HardwareNeed or CurrentFit or UpgradeDelta or KvAlternative
            or ConcurrencySlot or StorageModel or ScratchPolicy
            or BenchRun or BenchSummary or QualityRole or QualityTest or RoutingPick
            or HfSearchRow => null,
        _ => WalkUnknown(document, depth),
    };

    private static string? CheckFitDocument(FitDocument d)
    {
        if (d.System is { } s && CheckSystemSpecs(s) is { } sp) return $".system{sp}";
        if (d.Models is { } models)
        {
            if (models is List<FitModel> list)
            {
                var span = CollectionsMarshal.AsSpan(list);
                for (var i = 0; i < span.Length; i++)
                {
                    var m = span[i];
                    if (m is null) return $".models[{i}]";
                    if (CheckFitModel(m) is { } mp) return $".models[{i}]{mp}";
                }
            }
            else
            {
                for (var i = 0; i < models.Count; i++)
                {
                    var m = models[i];
                    if (m is null) return $".models[{i}]";
                    if (CheckFitModel(m) is { } mp) return $".models[{i}]{mp}";
                }
            }
        }
        return null;
    }

    private static string? CheckFitModel(FitModel m)
    {
        if (FirstNullIndex(m.Notes) is var n and >= 0) return $".notes[{n}]";
        if (FirstNullIndex(m.GgufSources) is var g and >= 0) return $".gguf_sources[{g}]";
        if (FirstNullIndex(m.Capabilities) is var c and >= 0) return $".capabilities[{c}]";
        if (FirstNullIndex(m.CapabilityIds) is var ci and >= 0) return $".capability_ids[{ci}]";
        return null;
    }

    private static string? CheckCatalogModel(CatalogModel m)
    {
        if (FirstNullIndex(m.GgufSources) is var g and >= 0) return $".gguf_sources[{g}]";
        if (FirstNullIndex(m.Capabilities) is var c and >= 0) return $".capabilities[{c}]";
        if (FirstNullIndex(m.Languages) is var l and >= 0) return $".languages[{l}]";
        return null;
    }

    private static string? CheckSystemDocument(SystemDocument d) =>
        d.System is { } s && CheckSystemSpecs(s) is { } sp ? $".system{sp}" : null;

    private static string? CheckSystemSpecs(SystemSpecs s)
    {
        if (s.Gpus is { } gpus)
        {
            for (var i = 0; i < gpus.Count; i++)
            {
                var g = gpus[i];
                if (g is null) return $".gpus[{i}]";
                if (CheckGpuGroup(g) is { } gp) return $".gpus[{i}]{gp}";
            }
        }
        return null;
    }

    private static string? CheckGpuGroup(GpuGroup g) =>
        FirstNullIndex(g.PcieLinks) is var i and >= 0 ? $".pcie_links[{i}]" : null;

    private static string? CheckHardwareListDocument(HardwareListDocument d)
    {
        if (FirstNullIndex(d.Profiles) is var p and >= 0) return $".profiles[{p}]";
        if (FirstNullIndex(d.Errors) is var e and >= 0) return $".errors[{e}]";
        return null;
    }

    private static string? CheckDiffDocument(DiffDocument d)
    {
        if (d.System is { } s && CheckDiffSystem(s) is { } sp) return $".system{sp}";
        if (d.Models is { } models)
        {
            for (var i = 0; i < models.Count; i++)
            {
                var m = models[i];
                if (m is null) return $".models[{i}]";
                if (CheckDiffModel(m) is { } mp) return $".models[{i}]{mp}";
            }
        }
        return null;
    }

    private static string? CheckDiffSystem(DiffSystem s)
    {
        if (s.Gpus is { } gpus)
        {
            for (var i = 0; i < gpus.Count; i++)
            {
                var g = gpus[i];
                if (g is null) return $".gpus[{i}]";
                if (CheckDiffGpu(g) is { } gp) return $".gpus[{i}]{gp}";
            }
        }
        return null;
    }

    private static string? CheckDiffGpu(DiffGpu g) =>
        FirstNullIndex(g.PcieLinks) is var i and >= 0 ? $".pcie_links[{i}]" : null;

    private static string? CheckDiffModel(DiffModel m)
    {
        if (m.Model is { } cm && CheckCatalogModel(cm) is { } cp) return $".model{cp}";
        if (FirstNullIndex(m.Notes) is var n and >= 0) return $".notes[{n}]";
        return null;
    }

    private static string? CheckPlanDocument(PlanDocument d)
    {
        if (d.RunPaths is { } paths)
        {
            for (var i = 0; i < paths.Count; i++)
            {
                var rp = paths[i];
                if (rp is null) return $".run_paths[{i}]";
                if (CheckRunPathPlan(rp) is { } rpp) return $".run_paths[{i}]{rpp}";
            }
        }
        if (FirstNullIndex(d.UpgradeDeltas) is var u and >= 0) return $".upgrade_deltas[{u}]";
        if (FirstNullIndex(d.KvAlternatives) is var k and >= 0) return $".kv_alternatives[{k}]";
        return null;
    }

    private static string? CheckRunPathPlan(RunPathPlan rp) =>
        FirstNullIndex(rp.Notes) is var i and >= 0 ? $".notes[{i}]" : null;

    private static string? CheckConcurrencyDocument(ConcurrencyDocument d) =>
        d.Estimate is { } e && CheckConcurrencyEstimate(e) is { } ep ? $".estimate{ep}" : null;

    private static string? CheckConcurrencyEstimate(ConcurrencyEstimate e) =>
        FirstNullIndex(e.Ladder) is var i and >= 0 ? $".ladder[{i}]" : null;

    private static string? CheckStorageDocument(StorageDocument d)
    {
        if (d.System is { } s && CheckSystemSpecs(s) is { } sp) return $".system{sp}";
        if (d.Storage is { } st && CheckStorageEstimate(st) is { } stp) return $".storage{stp}";
        return null;
    }

    private static string? CheckStorageEstimate(StorageEstimate e)
    {
        if (FirstNullIndex(e.Models) is var m and >= 0) return $".models[{m}]";
        if (FirstNullIndex(e.Warnings) is var w and >= 0) return $".warnings[{w}]";
        return null;
    }

    private static string? CheckBenchDocument(BenchDocument d)
    {
        if (d.Result is { } r && CheckBenchResult(r) is { } rp) return $".result{rp}";
        if (d.Results is { } results)
        {
            for (var i = 0; i < results.Count; i++)
            {
                var br = results[i];
                if (br is null) return $".results[{i}]";
                if (CheckBenchResult(br) is { } brp) return $".results[{i}]{brp}";
            }
        }
        if (d.QualityResults is { } qr)
        {
            for (var i = 0; i < qr.Count; i++)
            {
                var q = qr[i];
                if (q is null) return $".quality_results[{i}]";
                if (CheckQualityResult(q) is { } qp) return $".quality_results[{i}]{qp}";
            }
        }
        if (FirstNullIndex(d.Routing) is var rt and >= 0) return $".routing[{rt}]";
        if (FirstNullIndex(d.RunnerUps) is var ru and >= 0) return $".runner_ups[{ru}]";
        if (FirstNullIndex(d.Attempts) is var a and >= 0) return $".attempts[{a}]";
        return null;
    }

    private static string? CheckBenchResult(BenchResult r) =>
        FirstNullIndex(r.Runs) is var i and >= 0 ? $".runs[{i}]" : null;

    private static string? CheckQualityResult(QualityResult q)
    {
        if (FirstNullIndex(q.Roles) is var r and >= 0) return $".roles[{r}]";
        if (FirstNullIndex(q.TestResults) is var t and >= 0) return $".test_results[{t}]";
        return null;
    }

    private static string? CheckHfSearchResult(HfSearchResult r) =>
        FirstNullIndex(r.Rows) is var i and >= 0 ? $".Rows[{i}]" : null;

    private static int FirstNullIndex<T>(IReadOnlyList<T>? list) where T : class
    {
        if (list is null) return -1;
        if (list is List<T> concrete)
        {
            var span = CollectionsMarshal.AsSpan(concrete);
            for (var i = 0; i < span.Length; i++)
                if (span[i] is null) return i;
            return -1;
        }
        if (list is T[] array)
        {
            for (var i = 0; i < array.Length; i++)
                if (array[i] is null) return i;
            return -1;
        }
        for (var i = 0; i < list.Count; i++)
            if (list[i] is null) return i;
        return -1;
    }

    /// <summary>Fallback for any non-built-in document type passed to <see cref="LlmFitParsers.Object{T}"/>;
    /// still builds the path text only when a null entry is actually found.</summary>
    private static string? WalkUnknown(object node, int depth)
    {
        if (depth > MaxDepth) return null;
        foreach (var (property, name) in PropertiesOf(node.GetType()))
        {
            var value = property.GetValue(node);
            if (value is null or string or IDictionary) continue;
            if (value is IEnumerable list)
            {
                var i = 0;
                foreach (var item in list)
                {
                    if (item is null) return $".{name}[{i}]";
                    if (IsWireType(item.GetType()))
                    {
                        var inner = FindSuffix(item, depth + 1);
                        if (inner is not null) return $".{name}[{i}]{inner}";
                    }
                    i++;
                }
            }
            else if (IsWireType(value.GetType()))
            {
                var inner = FindSuffix(value, depth + 1);
                if (inner is not null) return $".{name}{inner}";
            }
        }
        return null;
    }

    private static bool IsWireType(Type t) => t.IsClass && t.Namespace == typeof(NullRows).Namespace;

    private static (PropertyInfo, string)[] PropertiesOf(Type t) => s_properties.GetOrAdd(t, static type => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType
                    && p.GetCustomAttribute<JsonIgnoreAttribute>() is null
                    && p.GetCustomAttribute<JsonExtensionDataAttribute>() is null)
        .Select(p => (p, p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name))
        .ToArray());
}
