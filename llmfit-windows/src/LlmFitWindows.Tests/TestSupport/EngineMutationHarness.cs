using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>One change made to one JSON field of a real llmfit answer.</summary>
internal sealed class AnswerMutation
{
    public required string Path { get; init; }
    public required IReadOnlyList<PathStep> Steps { get; init; }
    public required string Change { get; init; }
    public required Func<JsonNode?>? Node { get; init; }
    public bool Remove { get; init; }

    public string Label => $"{Path} :: {Change}";
}

internal readonly record struct PathStep(string? Property, int Index)
{
    public static PathStep Prop(string name) => new(name, -1);
    public static PathStep At(int index) => new(null, index);
    public bool IsProperty => Property is not null;
}

/// <summary>Collects every fault found for one answer kind. Faults are deduplicated by text.</summary>
internal sealed class MutationReport(string kind)
{
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenKnown = new(StringComparer.Ordinal);
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public string Kind { get; } = kind;
    public int Cases { get; set; }
    public int RejectedByParser { get; set; }
    public int AcceptedByParser { get; set; }
    public List<string> Faults { get; } = [];
    public List<string> KnownP2 { get; } = [];
    public TimeSpan Elapsed => _clock.Elapsed;

    public void Add(string fault)
    {
        if (P2Rules.IsKnownP2(fault))
        {
            if (_seenKnown.Add(fault)) KnownP2.Add(fault);
            return;
        }
        if (_seen.Add(fault)) Faults.Add(fault);
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"answer kind: {Kind}");
        sb.AppendLine($"cases: {Cases}");
        sb.AppendLine($"rejected cleanly by the parser: {RejectedByParser}");
        sb.AppendLine($"accepted by the parser and driven through the page views: {AcceptedByParser}");
        sb.AppendLine($"faults (distinct): {Faults.Count}");
        sb.AppendLine($"known P2, llmfit never does this (distinct): {KnownP2.Count}");
        sb.AppendLine($"elapsed: {Elapsed.TotalSeconds:0.0} s");
        foreach (var f in Faults) sb.AppendLine(f);
        if (KnownP2.Count > 0)
        {
            sb.AppendLine("--- known P2 observations (not repaired) ---");
            foreach (var f in KnownP2) sb.AppendLine(f);
        }
        return sb.ToString();
    }

    public string WriteReport()
    {
        var dir = Environment.GetEnvironmentVariable("LLMFIT_TEST_REPORT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) dir = TestPaths.Scratch;
        Directory.CreateDirectory(dir);
        var name = "engine-mutation-" + Regex.Replace(Kind, @"[^A-Za-z0-9]+", "-") + ".txt";
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, ToText());
        return path;
    }

    public string FailureMessage(string reportPath, int maxLines = 70)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Kind}: {Faults.Count} distinct fault(s) over {Cases} changed answers ({RejectedByParser} rejected cleanly, {AcceptedByParser} accepted).");
        sb.AppendLine("Report: " + reportPath);
        foreach (var f in Faults.Take(maxLines)) sb.AppendLine("  " + f);
        if (Faults.Count > maxLines) sb.AppendLine($"  ... and {Faults.Count - maxLines} more in the report file.");
        return sb.ToString();
    }
}

/// <summary>
/// Faults that only come from changing a field to a value llmfit never prints (a negative quantity, an empty name,
/// or leaving out a field llmfit's Rust structs always print). The brief rates these P2: they stay in the report as
/// rows but do not fail the test and are not repaired.
/// </summary>
internal static class P2Rules
{
    public static bool IsKnownP2(string fault)
    {
        var negativeOne = fault.Contains(" :: set to -1 :: ", StringComparison.Ordinal)
                          || fault.Contains(" :: element set to -1 :: ", StringComparison.Ordinal);
        var negative = fault.Contains(" :: NEGATIVE VALUE ", StringComparison.Ordinal)
                       || fault.Contains(" :: NEGATIVE PERCENT ", StringComparison.Ordinal);
        if (negativeOne && negative) return true;

        var emptyText = fault.Contains(" :: set to empty text :: ", StringComparison.Ordinal)
                        || fault.Contains(" :: element set to empty text :: ", StringComparison.Ordinal);
        if (emptyText && (fault.Contains(" :: EMPTY VISIBLE VALUE in ", StringComparison.Ordinal)
                          || fault.Contains(" :: LEADING OR TRAILING SPACE in ", StringComparison.Ordinal)))
            return true;

        if (fault.Contains(" :: MISSING VALUE IN SENTENCE in ", StringComparison.Ordinal))
        {
            var omission = fault.Contains(" :: set to null :: ", StringComparison.Ordinal)
                           || fault.Contains(" :: left out :: ", StringComparison.Ordinal)
                           || fault.Contains(" :: set to empty object :: ", StringComparison.Ordinal);
            var requiredField = fault.Contains(".cpu_cores", StringComparison.Ordinal)
                                || fault.Contains(".total_cpu_cores", StringComparison.Ordinal)
                                || fault.Contains(".ram_gb", StringComparison.Ordinal)
                                || fault.Contains(".minimum", StringComparison.Ordinal);
            if (omission && requiredField) return true;
        }
        return false;
    }
}

/// <summary>Bad-sentence checks run over every visible string and number of a built view state.</summary>
internal static class ViewTextScan
{
    private static readonly Regex BadWord = new(
        @"(?<![A-Za-z])(?:NaN|Infinity|inf|undefined)(?![A-Za-z])|(?<![A-Za-z])null(?![A-Za-z])",
        RegexOptions.Compiled);

    private static readonly Regex NegativeWithUnit = new(
        @"-\d[\d.,eE+]*\s*(?:GB|MB|KB|GB/s|tok/s|ms|tokens?|cores?)\b",
        RegexOptions.Compiled);

    private static readonly Regex NegativePercent = new(@"(?<![/])-\d+(?:\.\d+)?%", RegexOptions.Compiled);

    private static readonly Regex DashPlaceholderUnit = new(
        @"(?<![\w.])-\s?(?:GB|MB|KB|GB/s|tok/s|ms|tokens?|cores?|%)\b",
        RegexOptions.Compiled);

    private static readonly Regex MissingAfterEquals = new(@"=\s*-(?![\d.])", RegexOptions.Compiled);
    private static readonly Regex Year1970 = new(@"\b1970\b", RegexOptions.Compiled);
    private static readonly Regex UnfilledPlaceholder = new(@"%\d", RegexOptions.Compiled);

    private static readonly HashSet<string> VisibleValueNames = new(StringComparer.Ordinal)
    {
        "Title", "Value", "Processor", "Memory", "Graphics", "CpuName", "GpuName", "Backend",
        "SubLine", "Speed", "MemoryText", "ModelName", "Quant", "Runtime", "FitText",
        "RunModeLabel", "RuntimeLabel", "Name", "Provider", "Caption", "Description",
        "Verdict", "BestQuant", "Params", "Score", "Tps", "Date", "Context", "Confidence", "Mode",
        "GpuSummary", "GpuBarSummary", "ReturnedLine", "LibraryLine", "MinimumSsd", "SuggestedSsd",
    };

    public static void CheckString(MutationReport report, string page, string path, string text)
    {
        static string Short(string s) => s.Length <= 220 ? s : s[..220] + "...";
        var badWords = text.Replace("(prefill and TTFT report null)", "", StringComparison.Ordinal);
        if (BadWord.IsMatch(badWords))
            report.Add($"{page} :: BAD WORD \"{BadWord.Match(badWords).Value}\" in {path} = \"{Short(text)}\"");
        if (NegativeWithUnit.IsMatch(text))
            report.Add($"{page} :: NEGATIVE VALUE \"{NegativeWithUnit.Match(text).Value}\" in {path} = \"{Short(text)}\"");
        if (NegativePercent.IsMatch(text) && !path.EndsWith(".Savings", StringComparison.Ordinal))
            report.Add($"{page} :: NEGATIVE PERCENT \"{NegativePercent.Match(text).Value}\" in {path} = \"{Short(text)}\"");
        if (DashPlaceholderUnit.IsMatch(text) || MissingAfterEquals.IsMatch(text))
            report.Add($"{page} :: MISSING VALUE IN SENTENCE in {path} = \"{Short(text)}\"");
        if (Year1970.IsMatch(text))
            report.Add($"{page} :: 1970 in {path} = \"{Short(text)}\"");
        if (UnfilledPlaceholder.IsMatch(text))
            report.Add($"{page} :: UNFILLED PLACEHOLDER in {path} = \"{Short(text)}\"");
        if (!text.Contains('\n') && !text.Contains('\r') && text.Length > 0
            && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
            report.Add($"{page} :: LEADING OR TRAILING SPACE in {path} = \"{Short(text)}\"");
        if (text.Length == 0)
        {
            var last = path;
            var dot = last.LastIndexOf('.');
            if (dot >= 0) last = last[(dot + 1)..];
            var bracket = last.IndexOf('[');
            if (bracket >= 0) last = last[..bracket];
            if (VisibleValueNames.Contains(last))
                report.Add($"{page} :: EMPTY VISIBLE VALUE in {path}");
        }
    }

    public static void Walk(MutationReport report, string page, object? root)
    {
        Walk(report, page, "value", root, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static void Walk(MutationReport report, string page, string path, object? value, int depth,
        HashSet<object> visited)
    {
        if (value is null || depth > 18) return;
        switch (value)
        {
            case string s:
                CheckString(report, page, path, s);
                return;
            case double d:
                if (double.IsNaN(d) || double.IsInfinity(d))
                    report.Add($"{page} :: NON-FINITE NUMBER in {path} = {d}");
                return;
            case float f:
                if (float.IsNaN(f) || float.IsInfinity(f))
                    report.Add($"{page} :: NON-FINITE NUMBER in {path} = {f}");
                return;
            case JsonElement or JsonNode or JsonDocument or Type or MemberInfo or Delegate:
                return;
        }
        if (value is Enum) return;
        switch (value)
        {
            case bool or char or byte or sbyte or short or ushort or int or uint or long or ulong or decimal:
                return;
        }

        var type = value.GetType();
        if (value is IEnumerable list)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>)) visited.Add(value);
            var i = 0;
            foreach (var item in list)
            {
                if (i >= 2000) break;
                Walk(report, page, $"{path}[{i}]", item, depth + 1, visited);
                i++;
            }
            return;
        }

        if (!type.IsValueType)
        {
            if (!visited.Add(value)) return;
        }

        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length != 0) continue;
            if (prop.PropertyType == typeof(JsonElement) || prop.PropertyType == typeof(JsonElement?)) continue;
            // Raw answers kept on a view row for filters, sorting or the top strip are not shown themselves.
            if (prop.Name is "Source" or "CatalogSource") continue;
            if (prop.PropertyType == typeof(FitModel) || prop.PropertyType == typeof(CatalogModel)
                || prop.PropertyType == typeof(SystemSpecs)) continue;
            object? child;
            try
            {
                child = prop.GetValue(value);
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException { InnerException: { } ie } ? ie : ex;
                report.Add($"{page} :: PROPERTY GETTER THREW in {path}.{prop.Name}: {inner.GetType().Name}: {inner.Message}");
                continue;
            }
            Walk(report, page, $"{path}.{prop.Name}", child, depth + 1, visited);
        }
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.FieldType == typeof(JsonElement) || field.FieldType == typeof(JsonElement?)) continue;
            object? child;
            try
            {
                child = field.GetValue(value);
            }
            catch (Exception ex)
            {
                report.Add($"{page} :: FIELD READ THREW in {path}.{field.Name}: {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            Walk(report, page, $"{path}.{field.Name}", child, depth + 1, visited);
        }
    }
}

/// <summary>Builds one page view for one changed answer and records any exception or bad visible text.</summary>
internal sealed class PageDriver(MutationReport report, string mutation)
{
    public void Try(string page, Func<object?> build)
    {
        object? result;
        try
        {
            result = build();
        }
        catch (Exception ex)
        {
            report.Add($"{mutation} :: EXCEPTION in {page}: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}");
            return;
        }
        var scratch = new MutationReport("scratch");
        ViewTextScan.Walk(scratch, page, result);
        foreach (var fault in scratch.Faults) report.Add($"{mutation} :: {fault}");
        foreach (var observation in scratch.KnownP2) report.Add($"{mutation} :: {observation}");
    }
}

/// <summary>
/// Walks every field of one real llmfit JSON answer, changes it in every way the brief lists, and feeds each changed
/// answer through the real parser and the page view-state builders.
/// </summary>
internal static class AnswerMutations
{
    public static void Run<T>(MutationReport report, string fixturePath, OutputParser<T> parser,
        Action<PageDriver, T> drive)
    {
        var bytes = File.ReadAllBytes(fixturePath);
        using (var originalDoc = JsonDocument.Parse(bytes))
        {
            var targets = new List<AnswerMutation>();
            Collect(originalDoc.RootElement, [], "$", new HashSet<string>(StringComparer.Ordinal), targets);
            AddRootMutations(targets);
            report.Cases = targets.Count + 1;

            // The unchanged real answer first: it must be clean, so a fault later is from the change alone.
            DriveBytes(report, "ORIGINAL", bytes, parser, drive, out _);

            var root = JsonNode.Parse(bytes) ?? throw new InvalidOperationException("fixture is not JSON");
            foreach (var target in targets)
            {
                var clone = root.DeepClone();
                var mutated = Apply(clone, target);
                var json = mutated?.ToJsonString() ?? "null";
                var mutatedBytes = Encoding.UTF8.GetBytes(json);
                DriveBytes(report, target.Label, mutatedBytes, parser, drive, out _);
            }
        }
    }

    public static void CheckOne<T>(MutationReport report, string label, byte[] bytes, OutputParser<T> parser,
        Action<PageDriver, T> drive)
    {
        DriveBytes(report, label, bytes, parser, drive, out var accepted);
        if (!accepted) report.Cases++;
    }

    private static void DriveBytes<T>(MutationReport report, string label, byte[] bytes, OutputParser<T> parser,
        Action<PageDriver, T> drive, out bool accepted)
    {
        T value;
        var sw = Stopwatch.StartNew();
        try
        {
            value = LlmFitParsers.ParseBytes(parser, bytes);
        }
        catch (Exception ex) when (ex is JsonException or LlmFitFormatException)
        {
            report.RejectedByParser++;
            accepted = false;
            return;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or DecoderFallbackException
                                       or FormatException or ArgumentException)
        {
            // LlmFitRunner.ParseAndDrainAsync treats these as bad shape and shows BadOutput.
            report.RejectedByParser++;
            accepted = false;
            return;
        }
        catch (Exception ex)
        {
            report.AcceptedByParser++;
            report.Add($"{label} :: PARSER EXCEPTION ESCAPES THE RUNNER: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}");
            accepted = false;
            return;
        }
        sw.Stop();
        accepted = true;
        report.AcceptedByParser++;
        if (sw.Elapsed > TimeSpan.FromSeconds(20))
            report.Add($"{label} :: SLOW PARSE {sw.Elapsed.TotalSeconds:0.0} s");

        var driver = new PageDriver(report, label);
        var driveClock = Stopwatch.StartNew();
        var task = Task.Run(() =>
        {
            try
            {
                drive(driver, value);
            }
            catch (Exception ex)
            {
                report.Add($"{label} :: EXCEPTION OUTSIDE A PAGE: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}");
            }
        });
        if (!task.Wait(TimeSpan.FromSeconds(60)))
        {
            report.Add($"{label} :: ENDLESS WAIT in page views (no result after 60 s)");
        }
        else if (driveClock.Elapsed > TimeSpan.FromSeconds(20))
        {
            report.Add($"{label} :: SLOW PAGE VIEW {driveClock.Elapsed.TotalSeconds:0.0} s");
        }
    }

    // ----- building the list of changes -----

    private static void AddRootMutations(List<AnswerMutation> targets)
    {
        targets.Add(Root("root", "set to null", null));
        targets.Add(Root("root", "set to empty text", () => JsonValue.Create("")));
        targets.Add(Root("root", "set to text", () => JsonValue.Create("not an answer")));
        targets.Add(Root("root", "set to number", () => JsonValue.Create(12345)));
        targets.Add(Root("root", "set to empty list", () => new JsonArray()));
        targets.Add(Root("root", "set to empty object", () => new JsonObject()));
    }

    private static AnswerMutation Root(string label, string change, Func<JsonNode?>? node) =>
        new() { Path = label, Steps = [], Change = change, Node = node };

    private static void Collect(JsonElement el, List<PathStep> actual, string norm, HashSet<string> seen,
        List<AnswerMutation> targets)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in el.EnumerateObject())
            {
                var steps = new List<PathStep>(actual) { PathStep.Prop(prop.Name) };
                var childNorm = norm + "." + prop.Name;
                var path = FormatPath(steps);
                AddValueMutations(prop.Value, steps, path, childNorm, seen, targets);
                Collect(prop.Value, steps, childNorm, seen, targets);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var item in el.EnumerateArray())
            {
                var steps = new List<PathStep>(actual) { PathStep.At(i) };
                AddElementMutations(item, steps, FormatPath(steps), norm + "[]", seen, targets);
                Collect(item, steps, norm + "[]", seen, targets);
                i++;
            }
        }
    }

    private static void AddValueMutations(JsonElement value, List<PathStep> steps, string path, string norm,
        HashSet<string> seen, List<AnswerMutation> targets)
    {
        void Add(string change, Func<JsonNode?>? node, bool remove = false)
        {
            if (!seen.Add(norm + "|" + value.ValueKind + "|" + change)) return;
            targets.Add(new AnswerMutation { Path = path, Steps = steps, Change = change, Node = node, Remove = remove });
        }

        if (value.ValueKind != JsonValueKind.Null)
        {
            Add("set to null", null);
            Add("left out", null, remove: true);
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
                Add("set to text \"abc\"", () => JsonValue.Create("abc"));
                Add("set to number 12345", () => JsonValue.Create(12345));
                Add("set to empty text", () => JsonValue.Create(""));
                Add("set to -1", () => JsonValue.Create(-1));
                Add("set to 0", () => JsonValue.Create(0));
                Add("set to 1e308", () => JsonNode.Parse("1e308"));
                Add("set to 2^63", () => JsonNode.Parse("9223372036854775808"));
                Add("set to empty list", () => new JsonArray());
                Add("set to empty object", () => new JsonObject());
                break;
            case JsonValueKind.Object:
                Add("set to empty list", () => new JsonArray());
                break;
            case JsonValueKind.Array:
                Add("set to empty object", () => new JsonObject());
                Add("set to empty list", () => new JsonArray());
                break;
            case JsonValueKind.String:
                Add("set to number 12345", () => JsonValue.Create(12345));
                Add("set to empty text", () => JsonValue.Create(""));
                break;
            case JsonValueKind.Number:
                Add("set to text \"abc\"", () => JsonValue.Create("abc"));
                Add("set to text \"NaN\"", () => JsonValue.Create("NaN"));
                Add("set to text \"Infinity\"", () => JsonValue.Create("Infinity"));
                Add("set to -1", () => JsonValue.Create(-1));
                Add("set to 0", () => JsonValue.Create(0));
                Add("set to 1e308", () => JsonNode.Parse("1e308"));
                Add("set to 2^63", () => JsonNode.Parse("9223372036854775808"));
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                Add("set to text \"true\"", () => JsonValue.Create("true"));
                Add("set to number 1", () => JsonValue.Create(1));
                break;
        }
    }

    private static void AddElementMutations(JsonElement item, List<PathStep> steps, string path, string norm,
        HashSet<string> seen, List<AnswerMutation> targets)
    {
        void Add(string change, Func<JsonNode?>? node)
        {
            if (!seen.Add(norm + "[]|" + item.ValueKind + "|" + change)) return;
            targets.Add(new AnswerMutation { Path = path, Steps = steps, Change = change, Node = node });
        }

        if (item.ValueKind != JsonValueKind.Null) Add("element set to null", null);
        switch (item.ValueKind)
        {
            case JsonValueKind.Object:
                Add("element set to empty list", () => new JsonArray());
                break;
            case JsonValueKind.Array:
                Add("element set to empty object", () => new JsonObject());
                break;
            case JsonValueKind.String:
                Add("element set to number 12345", () => JsonValue.Create(12345));
                Add("element set to empty text", () => JsonValue.Create(""));
                break;
            case JsonValueKind.Null:
                Add("element set to text", () => JsonValue.Create("x"));
                Add("element set to number 0", () => JsonValue.Create(0));
                Add("element set to empty list", () => new JsonArray());
                Add("element set to empty object", () => new JsonObject());
                break;
            case JsonValueKind.Number:
                Add("element set to text \"abc\"", () => JsonValue.Create("abc"));
                Add("element set to text \"NaN\"", () => JsonValue.Create("NaN"));
                Add("element set to -1", () => JsonValue.Create(-1));
                Add("element set to 0", () => JsonValue.Create(0));
                Add("element set to 1e308", () => JsonNode.Parse("1e308"));
                Add("element set to 2^63", () => JsonNode.Parse("9223372036854775808"));
                break;
        }
    }

    private static string FormatPath(IReadOnlyList<PathStep> steps)
    {
        var sb = new StringBuilder("$");
        foreach (var s in steps)
        {
            if (s.IsProperty)
            {
                sb.Append('.');
                sb.Append(s.Property);
            }
            else
            {
                sb.Append('[').Append(s.Index).Append(']');
            }
        }
        return sb.ToString();
    }

    private static JsonNode? Apply(JsonNode? root, AnswerMutation mutation)
    {
        if (mutation.Steps.Count == 0) return mutation.Node?.Invoke();
        var cursor = root;
        for (var i = 0; i < mutation.Steps.Count - 1; i++)
        {
            var step = mutation.Steps[i];
            cursor = step.IsProperty ? ((JsonObject)cursor!)[step.Property!] : ((JsonArray)cursor!)[step.Index];
        }
        var last = mutation.Steps[^1];
        if (last.IsProperty)
        {
            var obj = (JsonObject)cursor!;
            if (mutation.Remove) obj.Remove(last.Property!);
            else obj[last.Property!] = mutation.Node?.Invoke();
        }
        else
        {
            var arr = (JsonArray)cursor!;
            arr[last.Index] = mutation.Node?.Invoke();
        }
        return root;
    }
}
