using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Contract;

public sealed class WireEfficiencyTests
{
    [Theory]
    [InlineData("100.0")]
    [InlineData("100")]
    [InlineData("100.00")]
    [InlineData("0")]
    [InlineData("-0")]
    [InlineData("-0.0")]
    [InlineData("0.0")]
    [InlineData("17.98202751159668")]
    [InlineData("-3.5e-7")]
    [InlineData("1e500")]
    [InlineData("9223372036854775807")]
    [InlineData("-9223372036854775808")]
    [InlineData("99999999999999999999")]
    [InlineData("123456789012345678901234567890.123456789")]
    public void LlmNumber_ExactTextAndParsedValuesMatchStandardParsing(string text)
    {
        var json = $$"""{"models":[{"score":{{text}}}]}""";
        var fromJson = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Encoding.UTF8.GetBytes(json)).Models![0].Score!.Value;
        var fromCtor = new LlmNumber(text);

        var expectedDouble = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        long? expectedLong = long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var lv) ? lv : null;

        foreach (var n in new[] { fromJson, fromCtor })
        {
            Assert.Equal(text, n.Text);
            Assert.Equal(text, n.ToString());
            Assert.Equal(BitConverter.DoubleToInt64Bits(expectedDouble), BitConverter.DoubleToInt64Bits(n.Value));
            Assert.Equal(expectedLong, n.AsLong);
        }

        Assert.Equal(fromJson, fromCtor);
        Assert.Equal(fromJson.GetHashCode(), fromCtor.GetHashCode());
    }

    [Fact]
    public void LlmNumber_EqualityDistinguishesDifferentPrintedTexts()
    {
        var a = new LlmNumber("100.0");
        var b = new LlmNumber("100");
        var c = new LlmNumber("100.0");

        Assert.Equal(a, c);
        Assert.True(a == c);
        Assert.NotEqual(a, b);
        Assert.True(a != b);
        Assert.Equal(default(LlmNumber), default(LlmNumber));
        Assert.NotEqual(default(LlmNumber), a);
    }

    [Fact]
    public void LlmNumber_ReusesCommonTextInstancesAcrossJsonTokens()
    {
        var json = """{"models":[{"score":100.0,"context_length":8192},{"score":100.0,"context_length":8192}]}"""u8.ToArray();
        var doc = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, json);

        Assert.Same(doc.Models![0].Score!.Value.Text, doc.Models[1].Score!.Value.Text);
        Assert.Same(doc.Models[0].ContextLength!.Value.Text, doc.Models[1].ContextLength!.Value.Text);
    }

    [Fact]
    public void LlmNumber_DefaultAndInvalidDirectCtorPreserveOldSemantics()
    {
        var d = default(LlmNumber);
        Assert.Null(d.Text);
        Assert.Null(d.AsLong);
        Assert.Throws<ArgumentNullException>(() => d.Value);

        var bad = new LlmNumber("not-a-number");
        Assert.Equal("not-a-number", bad.Text);
        Assert.Null(bad.AsLong);
        Assert.Throws<FormatException>(() => bad.Value);

        var padded = new LlmNumber(" 42 ");
        Assert.Equal(" 42 ", padded.Text);
        Assert.Equal(42.0, padded.Value);
        Assert.Null(padded.AsLong);
    }

    [Fact]
    public void LlmNumber_RoundTripWritePreservesExactText()
    {
        var json = JsonSerializer.Serialize(new FitDocument
        {
            Models = [new FitModel { Score = new LlmNumber("100.0"), ContextLength = new LlmNumber("8192") }],
        }, LlmFitParsers.Options);

        Assert.Contains("\"score\":100.0", json);
        Assert.Contains("\"context_length\":8192", json);
    }

    [Fact]
    public void Options_StillDeserializesNonRegisteredTypesAndExtensionData()
    {
        var custom = JsonSerializer.Deserialize<CustomExternalDoc>("""{"tag":"ok","count":7}""", LlmFitParsers.Options);
        Assert.NotNull(custom);
        Assert.Equal("ok", custom!.Tag);
        Assert.Equal("7", custom.Count!.Value.Text);

        var sys = LlmFitParsers.ParseBytes(LlmFitParsers.System,
            """{"system":{},"providers":{"llama.cpp":{"available":true,"extra_field":123}}}"""u8.ToArray());
        Assert.Equal(123, sys.Providers!["llama.cpp"].Other!["extra_field"].GetInt32());
    }

    [Theory]
    [InlineData("fit", """{"system":{"gpus":[null]},"models":[]}""", "$.system.gpus[0]")]
    [InlineData("fit", """{"system":{"gpus":[{"pcie_links":[null]}]},"models":[]}""", "$.system.gpus[0].pcie_links[0]")]
    [InlineData("fit", """{"models":[{"notes":["ok",null]}]}""", "$.models[0].notes[1]")]
    [InlineData("fit", """{"models":[{"gguf_sources":[null]}]}""", "$.models[0].gguf_sources[0]")]
    [InlineData("fit", """{"models":[{"capabilities":[null]}]}""", "$.models[0].capabilities[0]")]
    [InlineData("fit", """{"models":[{"capability_ids":["vision",null]}]}""", "$.models[0].capability_ids[1]")]
    [InlineData("fit", """{"models":[{"notes":[null],"capabilities":[null]}]}""", "$.models[0].notes[0]")]
    [InlineData("diff", """{"system":{"gpus":[{"pcie_links":[null]}]},"models":[]}""", "$.system.gpus[0].pcie_links[0]")]
    [InlineData("diff", """{"models":[{"model":{"gguf_sources":[null]}}]}""", "$.models[0].model.gguf_sources[0]")]
    [InlineData("diff", """{"models":[{"model":{"capabilities":[null]}}]}""", "$.models[0].model.capabilities[0]")]
    [InlineData("diff", """{"models":[{"model":{"languages":[null]}}]}""", "$.models[0].model.languages[0]")]
    [InlineData("diff", """{"models":[{"notes":[null]}]}""", "$.models[0].notes[0]")]
    [InlineData("plan", """{"model_name":"m","run_paths":[null]}""", "$.run_paths[0]")]
    [InlineData("plan", """{"model_name":"m","run_paths":[{"notes":[null]}]}""", "$.run_paths[0].notes[0]")]
    [InlineData("plan", """{"model_name":"m","upgrade_deltas":[null]}""", "$.upgrade_deltas[0]")]
    [InlineData("plan", """{"model_name":"m","kv_alternatives":[null]}""", "$.kv_alternatives[0]")]
    [InlineData("concurrency", """{"estimate":{"ladder":[null]}}""", "$.estimate.ladder[0]")]
    [InlineData("storage", """{"system":{"gpus":[null]},"storage":{}}""", "$.system.gpus[0]")]
    [InlineData("storage", """{"storage":{"models":[null]}}""", "$.storage.models[0]")]
    [InlineData("storage", """{"storage":{"warnings":[null]}}""", "$.storage.warnings[0]")]
    [InlineData("hw-list", """{"profiles":[],"errors":[null]}""", "$.errors[0]")]
    [InlineData("catalog", """[{"name":"a"},{"capabilities":[null]}]""", "$[1].capabilities[0]")]
    [InlineData("catalog", """[{"gguf_sources":[null]}]""", "$[0].gguf_sources[0]")]
    [InlineData("catalog", """[{"languages":[null]}]""", "$[0].languages[0]")]
    public void NullRows_ReportsExactJsonPathForEveryDocumentShape(string kind, string json, string expectedPath)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var ex = Assert.Throws<LlmFitFormatException>(() => kind switch
        {
            "fit" => (object)LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bytes),
            "diff" => LlmFitParsers.ParseBytes(LlmFitParsers.Diff, bytes),
            "plan" => LlmFitParsers.ParseBytes(LlmFitParsers.Plan, bytes),
            "concurrency" => LlmFitParsers.ParseBytes(LlmFitParsers.Concurrency, bytes),
            "storage" => LlmFitParsers.ParseBytes(LlmFitParsers.Storage, bytes),
            "hw-list" => LlmFitParsers.ParseBytes(LlmFitParsers.HardwareList, bytes),
            _ => LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, bytes),
        });
        Assert.Equal($"the output holds an empty entry at {expectedPath}", ex.Message);
    }

    [Fact]
    public void NullRows_BenchDocumentAndUnknownObjectFallbackWorkIdentically()
    {
        var bench = new BenchDocument
        {
            QualityResults = [new QualityResult { Roles = [new QualityRole()], TestResults = [null!] }],
        };
        Assert.Equal("$.quality_results[0].test_results[0]", NullRows.Find(bench));
        Assert.Equal("$.quality_results[0].test_results[0]", ReferenceWalk(bench, "$", 0));

        var parser = LlmFitParsers.Object<CustomExternalDoc>(_ => null);
        var ex = Assert.Throws<LlmFitFormatException>(() =>
            LlmFitParsers.ParseBytes(parser, """{"items":["a",null]}"""u8.ToArray()));
        Assert.Equal("the output holds an empty entry at $.items[1]", ex.Message);
    }

    [Fact]
    public void NullRows_TypedWalkMatchesReferenceReflectionForEveryWireListProperty()
    {
        var wireAssembly = typeof(FitDocument).Assembly;
        var wireNs = typeof(FitDocument).Namespace;
        var wireTypes = wireAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Namespace == wireNs && t.GetConstructor(Type.EmptyTypes) is not null)
            .ToList();

        Assert.NotEmpty(wireTypes);

        foreach (var type in wireTypes)
        {
            var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType
                            && p.GetCustomAttribute<JsonIgnoreAttribute>() is null
                            && p.GetCustomAttribute<JsonExtensionDataAttribute>() is null);

            foreach (var prop in props)
            {
                if (prop.PropertyType == typeof(string) || typeof(IDictionary).IsAssignableFrom(prop.PropertyType))
                    continue;
                if (!prop.PropertyType.IsGenericType)
                    continue;
                var def = prop.PropertyType.GetGenericTypeDefinition();
                if (def != typeof(IReadOnlyList<>))
                    continue;
                var elem = prop.PropertyType.GetGenericArguments()[0];
                if (elem.IsValueType)
                    continue;

                var instance = Activator.CreateInstance(type)!;
                var list = Array.CreateInstance(elem, 1); // single null entry
                prop.SetValue(instance, list);

                var expected = ReferenceWalk(instance, "$", 0);
                var actual = NullRows.Find(instance);
                Assert.NotNull(expected);
                Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public void NullRows_HappyPathAllocatesZeroBytes()
    {
        var doc = new FitDocument
        {
            System = new SystemSpecs { Gpus = [new GpuGroup { PcieLinks = [new PcieLink()] }] },
            Models =
            [
                new FitModel
                {
                    Notes = ["ok"],
                    GgufSources = [new GgufSource { Repo = "r", Provider = "p" }],
                    Capabilities = ["vision"],
                    CapabilityIds = ["vision"],
                    SupportsTp = [new LlmNumber("1"), new LlmNumber("2")],
                },
            ],
        };

        // Warmup
        Assert.Null(NullRows.Find(doc));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = NullRows.Find(doc);
        var after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Null(result);
        Assert.Equal(0, after - before);
    }

    private static string? ReferenceWalk(object node, string path, int depth)
    {
        if (depth > 32) return null;
        var props = node.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType
                        && p.GetCustomAttribute<JsonIgnoreAttribute>() is null
                        && p.GetCustomAttribute<JsonExtensionDataAttribute>() is null);
        foreach (var p in props)
        {
            var value = p.GetValue(node);
            if (value is null or string or IDictionary) continue;
            var name = p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name;
            var here = $"{path}.{name}";
            if (value is IEnumerable list)
            {
                var i = 0;
                foreach (var item in list)
                {
                    if (item is null) return $"{here}[{i}]";
                    if (item.GetType().IsClass && item.GetType().Namespace == typeof(FitDocument).Namespace
                        && ReferenceWalk(item, $"{here}[{i}]", depth + 1) is { } inner) return inner;
                    i++;
                }
            }
            else if (value.GetType().IsClass && value.GetType().Namespace == typeof(FitDocument).Namespace
                     && ReferenceWalk(value, here, depth + 1) is { } inner)
            {
                return inner;
            }
        }
        return null;
    }

    [Fact]
    public void FastConverters_MatchStandardJsonSerializerOnEveryFitAndCatalogProperty()
    {
        var fitSample = """
        {
          "name": "org/model-cafe-\u00e9",
          "provider": "org",
          "parameter_count": "8B",
          "params_b": 8.03,
          "context_length": 131072,
          "usable_context": 32768,
          "effective_context_length": 8192,
          "use_case": "Coding",
          "category": "Coding",
          "release_date": "2026-01-02",
          "is_moe": true,
          "fit_level": "Good",
          "fit_label": "Good",
          "run_mode": "GPU",
          "run_mode_label": "GPU",
          "score": 88.5,
          "score_components": {"quality": 90.0, "speed": 70.5, "fit": 100.0, "context": 80.0},
          "estimated_tps": 42.1,
          "runtime": "llama.cpp",
          "runtime_label": "llama.cpp",
          "best_quant": "Q4_K_M",
          "quantization": "Q4_K_M",
          "format": "gguf",
          "memory_required_gb": 5.2,
          "memory_available_gb": 17.98,
          "moe_offloaded_gb": 1.25,
          "total_memory_gb": 6.45,
          "utilization_pct": 35.8,
          "notes": ["note 1", "caf\u00e9"],
          "gguf_sources": [{"repo": "org/repo", "provider": "org"}],
          "capabilities": ["Tool Use", "Vision"],
          "capability_ids": ["tool_use", "vision"],
          "license": "apache-2.0",
          "supports_tp": [1, 2, 4, 8],
          "installed": true,
          "disk_size_gb": 4.9,
          "ollama_name": "qwen3:8b",
          "estimate_basis": {
            "method": "backend_constant",
            "gpu_bandwidth_gbps": 512.0,
            "ddr_bandwidth_gbps": 64.0,
            "efficiency": 0.55,
            "assumed_context": 8192,
            "local_calibration": 1.05
          },
          "estimate_confidence": "measured_local",
          "estimate_confidence_label": "measured",
          "verify_command": "llama-bench -m x",
          "measured_tps": {
            "tok_s": 44.2,
            "sample_count": 3,
            "hardware_label": "RTX",
            "source": "local",
            "match_grade": "exact"
          },
          "prefill_tps": 310.4,
          "ttft_ms": 120.5,
          "tp_size": 2,
          "pp_size": 1,
          "layout_refusal": {"reason": "vram", "tp_size": 4, "requires": "4x", "message": "too big"},
          "runnable": true,
          "llamacpp_command": "llama-server -m x",
          "unknown_extra": {"nested": [1, 2, 3]}
        }
        """;

        var fastFit = JsonSerializer.Deserialize<FitModel>(fitSample, LlmFitParsers.Options)!;
        var stdFit = JsonSerializer.Deserialize<FitModel>(fitSample, WireFastConverters.WriteFallbackOptions)!;

        // Every JSON property on FitModel must be populated and equal to standard reflection deserialization.
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(FitModel), stdFit, fastFit);
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(ScoreComponents), stdFit.ScoreComponents!, fastFit.ScoreComponents!);
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(GgufSource), stdFit.GgufSources![0], fastFit.GgufSources![0]);
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(EstimateBasis), stdFit.EstimateBasis!, fastFit.EstimateBasis!);
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(MeasuredTps), stdFit.MeasuredTps!, fastFit.MeasuredTps!);
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(LayoutRefusal), stdFit.LayoutRefusal!, fastFit.LayoutRefusal!);

        var catalogSample = """
        {
          "name": "org/cat-model",
          "provider": "org",
          "parameter_count": "30B",
          "parameters_raw": 30000000000,
          "min_ram_gb": 16.0,
          "recommended_ram_gb": 32.0,
          "min_vram_gb": 12.0,
          "quantization": "Q4_K_M",
          "context_length": 131072,
          "use_case": "General",
          "is_moe": true,
          "num_experts": 128,
          "active_experts": 8,
          "active_parameters": 3000000000,
          "release_date": "2026-02-01",
          "gguf_sources": [{"repo": "org/repo", "provider": "org"}],
          "capabilities": ["Vision"],
          "format": "gguf",
          "num_attention_heads": 32,
          "num_key_value_heads": 8,
          "num_hidden_layers": 48,
          "head_dim": 128,
          "attention_layout": {"kind": "gqa"},
          "license": "mit",
          "hidden_size": 4096,
          "moe_intermediate_size": 1536,
          "vocab_size": 151936,
          "shared_expert_intermediate_size": 3072,
          "architecture": "qwen3",
          "languages": ["en", "zh"],
          "unknown_extra": 99
        }
        """;

        var fastCat = JsonSerializer.Deserialize<CatalogModel>(catalogSample, LlmFitParsers.Options)!;
        var stdCat = JsonSerializer.Deserialize<CatalogModel>(catalogSample, WireFastConverters.WriteFallbackOptions)!;
        AssertAllJsonPropertiesPopulatedAndEqual(typeof(CatalogModel), stdCat, fastCat);
        Assert.Equal(stdCat.AttentionLayout!.Value.GetRawText(), fastCat.AttentionLayout!.Value.GetRawText());
    }

    [Fact]
    public void FastConverters_HandleEscapedNamesNumericStringsAndRejectBadTypes()
    {
        var escaped = """{"models":[{"\u006eame":"m","\u0073core":"42.5","supports_tp":[1,2,3,4,5]}]}"""u8.ToArray();
        var doc = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, escaped);
        Assert.Equal("m", doc.Models![0].Name);
        Assert.Equal("42.5", doc.Models[0].Score!.Value.Text);
        Assert.Equal(5, doc.Models[0].SupportsTp!.Count);

        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[{"is_moe":"yes"}]}"""u8.ToArray()));
        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[{"notes":123}]}"""u8.ToArray()));
        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[{"supports_tp":[null]}]}"""u8.ToArray()));
        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[{"name":123}]}"""u8.ToArray()));
        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[]} 123"""u8.ToArray()));
        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[],}"""u8.ToArray()));
        Assert.Throws<LlmFitFormatException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, "null"u8.ToArray()));
        Assert.Throws<LlmFitFormatException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, "[null]"u8.ToArray()));
        Assert.Throws<JsonException>(() => LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, "[] 123"u8.ToArray()));

        // UTF-8 BOM + oversized (>64 KB) single model entry across buffer growth.
        var bigNote = new string('x', 80_000);
        var bomBytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes($$"""{"models":[{"name":"big","notes":["{{bigNote}}"]}]}""")).ToArray();
        var bigDoc = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bomBytes);
        Assert.Equal("big", bigDoc.Models![0].Name);
        Assert.Equal(80_000, bigDoc.Models[0].Notes![0].Length);
    }

    private static void AssertAllJsonPropertiesPopulatedAndEqual(Type type, object expected, object actual)
    {
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetCustomAttribute<JsonPropertyNameAttribute>() is null) continue;
            var e = p.GetValue(expected);
            var a = p.GetValue(actual);
            Assert.True(e is not null, $"Test sample missing {type.Name}.{p.Name}");
            Assert.True(a is not null, $"Fast converter dropped {type.Name}.{p.Name}");
            if (e is JsonElement ej && a is JsonElement aj)
                Assert.Equal(ej.GetRawText(), aj.GetRawText());
            else if (e is IEnumerable el && a is IEnumerable al && e is not string)
                Assert.Equal(el.Cast<object?>().ToList(), al.Cast<object?>().ToList());
            else
                Assert.Equal(e, a);
        }
    }

    private sealed class CustomExternalDoc
    {
        [JsonPropertyName("tag")] public string? Tag { get; init; }
        [JsonPropertyName("count")] public LlmNumber? Count { get; init; }
        [JsonPropertyName("items")] public IReadOnlyList<string>? Items { get; init; }
    }
}
