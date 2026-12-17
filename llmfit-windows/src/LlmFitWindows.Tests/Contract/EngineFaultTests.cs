using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.About;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.ViewState.Settings;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.ViewState.Updates;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>
/// Broken, cut, wrongly encoded and failed engine output: through the real parser, the real runner and the view
/// states of every page. A test fails on an exception that reaches a view state, a hang, or a false or senseless
/// sentence on a page.
/// </summary>
[Collection(ProcessCollection.Name)]
public sealed class EngineFaultTests
{
    private static string Real(string name) => Path.Combine(TestPaths.RealFixtures, name);

    private static string ReportDir()
    {
        var dir = Environment.GetEnvironmentVariable("LLMFIT_TEST_REPORT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) dir = TestPaths.Scratch;
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Observe(string line)
    {
        File.AppendAllText(Path.Combine(ReportDir(), "engine-fault-observations.txt"), line + Environment.NewLine);
    }

    private static void Finish(MutationReport report)
    {
        var path = report.WriteReport();
        Assert.True(report.Faults.Count == 0, report.FailureMessage(path));
    }

    private static LlmFitResult<T> Copy<T, TSource>(LlmFitResult<TSource> r) => new()
    {
        Status = r.Status,
        ExitCode = r.ExitCode,
        Message = r.Message,
        ErrorKind = r.ErrorKind,
        EngineError = r.EngineError,
        Stderr = r.Stderr,
        Arguments = r.Arguments,
        Detail = r.Detail,
    };

    private static LlmFitResult<T> Ok<T>(T value) => new() { Status = LlmFitStatus.Ok, Value = value };

    /// <summary>Drives every page's view state from a runner result that has no value (or any status).</summary>
    internal static void DriveAllPages<T>(PageDriver d, LlmFitResult<T> r)
    {
        d.Try("ThisPc", () => new object?[]
        {
            ThisPcViewStateBuilder.FromSystemResult(Copy<SystemDocument, T>(r)),
            ThisPcViewStateBuilder.BuildProfiles(Copy<HardwareListDocument, T>(r), Copy<HardwarePathDocument, T>(r)),
            ThisPcViewStateBuilder.BuildDoctor(Copy<DoctorReport, T>(r)),
        });
        d.Try("Models", () => new object?[]
        {
            ModelsLoad.From(r, _ => []),
            ModelsLoad.From(Copy<FitDocument, T>(r), ModelsLoad.FitRows, x => x.System),
            FitBarView.From(null, null, false),
            TableFacts.From([]),
        });
        d.Try("Picks", () => PicksLoad.From(Copy<FitDocument, T>(r)));
        d.Try("ModelDetail", () => ModelDetailViewStateBuilder.FromResult("m", Copy<FitDocument, T>(r)));
        d.Try("Compare", () => CompareViewStateBuilder.FromResult(Copy<DiffDocument, T>(r),
            new CompareRequest { ModelA = "a", ModelB = "b" }));
        d.Try("Plan", () => new object?[]
        {
            PlanViewBuilder.FromResult(Copy<PlanDocument, T>(r)),
            ConcurrencyViewBuilder.FromResult(Copy<ConcurrencyDocument, T>(r)),
            StorageViewBuilder.FromResult(Copy<StorageDocument, T>(r)),
            WhatIfViewBuilder.FromResult(Copy<FitDocument, T>(r), WhatIfInput.None),
        });
        d.Try("Problems", () => new object?[]
        {
            LlmFitProblem.From(r, "Plan"),
            LlmFitProblem.From(r, "Compare"),
            LlmFitProblem.From(r, "Search"),
        });
        var stderrLines = r.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        d.Try("GetModels", () => new object?[]
        {
            new SearchState { Phase = SearchPhase.Failed, Query = "q", Message = r.Message },
            new FileListState { Phase = TaskPhase.Failed, Repo = "r", Message = r.Message, ErrorLines = stderrLines },
            new DownloadState { Phase = TaskPhase.Failed, Model = "m", Message = r.Message, ErrorLines = stderrLines },
            new ServerState { Phase = ServerPhase.Failed, Model = "m", Message = r.Message, ErrorLines = stderrLines },
        });
        var longState = r.Status == LlmFitStatus.Cancelled ? LongCommandState.Cancelled : LongCommandState.Failed;
        d.Try("Updates", () => new object?[]
        {
            CatalogueStatus.FromResult(Copy<string, T>(r)),
            CatalogueResult.FromOutcome(new LongCommandOutcome
            {
                State = longState,
                ExitCode = r.ExitCode,
                Message = r.Message,
                StderrLines = stderrLines,
            }, clearing: false),
        });
        d.Try("Benchmark", () => BenchmarkSession.Finish(new BenchmarkViewState(), new LongCommandOutcome
        {
            State = longState,
            ExitCode = r.ExitCode,
            Message = r.Message,
            StderrLines = stderrLines,
        }));
        d.Try("Settings", () => SettingsViewStateBuilder.FromStateData(null));
    }

    private static AboutViewState AboutState(EngineStatus status)
    {
        var manifest = new EngineManifestReader.ReadResult(null, null, null);
        var result = AboutViewStateBuilder.Build("1.0.3", status, manifest,
            new AboutDocumentInfo { Title = "llmfit licence (MIT)", MissingMessage = "missing" },
            new AboutDocumentInfo { Title = "Third-party notices", MissingMessage = "missing" },
            []);
        return result;
    }

    // ----- JSON cut off at 10 places -----

    private static readonly (string Kind, string File, Action<MutationReport, string, byte[]> Check)[] JsonKinds =
    {
        ("System", Real("system.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.System, EngineMutationTests.DriveSystem)),
        ("Fit", Real("fit-n5.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Fit, EngineMutationTests.DriveFit)),
        ("Info", Real("info.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Fit, (d, doc) =>
        {
            EngineMutationTests.DriveFit(d, doc);
            d.Try("ModelDetail", () => ModelDetailViewStateBuilder.FromResult("Qwen/Qwen2.5-7B-Instruct", Ok(doc)));
        })),
        ("List", Real("list.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Catalog, EngineMutationTests.DriveCatalog)),
        ("Diff", Real("diff-two.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Diff, EngineMutationTests.DriveDiff)),
        ("Plan", Real("plan.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Plan, EngineMutationTests.DrivePlan)),
        ("Concurrency", Real("concurrency.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Concurrency, EngineMutationTests.DriveConcurrency)),
        ("Storage", Real("storage.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.Storage, EngineMutationTests.DriveStorage)),
        ("HardwareList", Real("hardware-list.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.HardwareList, EngineMutationTests.DriveHardwareList)),
        ("HardwareShow", Real("hardware-show.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.HardwareShow, EngineMutationTests.DriveHardwareShow)),
        ("HardwarePath", Real("hardware-path.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, LlmFitParsers.HardwarePath, EngineMutationTests.DriveHardwarePath)),
        ("Bench", Path.Combine(TestPaths.ModelledFixtures, "bench", "success-llamacpp.stdout.json"), (r, l, b) => AnswerMutations.CheckOne(r, l, b, EngineMutationTests.BenchParser, EngineMutationTests.DriveBench)),
    };

    [Fact]
    public void TruncatedJson_AtTenPlaces_EveryAnswerKind_IsRejectedWithoutAFalsePage()
    {
        var report = new MutationReport("EngineFault-TruncatedJson");
        foreach (var (kind, file, check) in JsonKinds)
        {
            var bytes = File.ReadAllBytes(file);
            for (var i = 1; i <= 10; i++)
            {
                var cut = bytes.AsSpan(0, bytes.Length * i / 11).ToArray();
                var acceptedBefore = report.AcceptedByParser;
                check(report, $"{kind} truncated at {i}/11", cut);
                if (report.AcceptedByParser > acceptedBefore)
                    report.Add($"{kind} truncated at {i}/11 :: TRUNCATED OUTPUT WAS ACCEPTED AS A COMPLETE ANSWER");
            }
        }
        Finish(report);
    }

    [Fact]
    public async Task TruncatedFit_ThroughTheRealRunner_IsBadOutput_EveryPageStaysOpen()
    {
        var report = new MutationReport("EngineFault-RunnerTruncatedFit");
        using var fake = new FakeEngine();
        using var runner = fake.Runner(TimeSpan.FromSeconds(15));
        var bytes = File.ReadAllBytes(Real("fit-n5.json"));
        for (var i = 1; i <= 10; i++)
        {
            var path = Path.Combine(fake.Dir, $"cut-{i}.json");
            File.WriteAllBytes(path, bytes.AsSpan(0, bytes.Length * i / 11).ToArray());
            fake.Scenario(new { steps = new object[] { new { out_file = path } }, exit = 0 });
            var sw = Stopwatch.StartNew();
            var r = await runner.RunAsync(LlmFitCommands.Fit(new FitOptions { Limit = 5 }), LlmFitParsers.Fit)
                .WaitAsync(TimeSpan.FromSeconds(20));
            Observe($"truncated fit {i}/11: status={r.Status} exit={r.ExitCode} message=\"{r.Message}\" ({sw.Elapsed.TotalMilliseconds:0} ms)");
            if (r.Status != LlmFitStatus.BadOutput)
                report.Add($"cut {i}/11 :: expected BadOutput, got {r.Status}: {r.Message}");
            if (r.Message != LlmFitMessages.BadJson)
                report.Add($"cut {i}/11 :: unexpected message \"{r.Message}\"");
            var d = new PageDriver(report, $"Fit cut {i}/11");
            DriveAllPages(d, r);
            d.Try("ModelDetail", () => ModelDetailViewStateBuilder.FromResult("Qwen/Qwen2.5-7B-Instruct", r));
        }
        Finish(report);
    }

    // ----- other odd output shapes -----

    private static string CorruptValueWithCp1252(byte[] source, params string[] anchors)
    {
        foreach (var anchor in anchors)
        {
            var a = Encoding.UTF8.GetBytes(anchor);
            var idx = IndexOf(source, a);
            if (idx < 0) continue;
            var copy = (byte[])source.Clone();
            copy[idx + a.Length] = 0x96; // an en dash in Windows-1252, not valid UTF-8
            return Encoding.Latin1.GetString(copy);
        }
        return Encoding.Latin1.GetString(source);
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var ok = true;
            for (var j = 0; j < needle.Length; j++)
                if (haystack[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }

    /// <summary>Returns a Latin1-string view whose bytes include 0x96 in place of one valid character.</summary>
    private static string CorruptValue(byte[] source, string kind)
    {
        var anchors = kind switch
        {
            "System" => new[] { "\"cpu_name\": \"", "\"name\": \"" },
            "HardwarePath" => new[] { "\"path\": \"" },
            "Plan" => new[] { "\"model_name\": \"", "\"provider\": \"" },
            "Doctor" or "HfSearch" => Array.Empty<string>(),
            _ => new[] { "\"name\": \"", "\"model\": \"", "\"model_name\": \"", "\"cpu_name\": \"" },
        };
        return CorruptValueWithCp1252(source, anchors);
    }

    [Fact]
    public void OddOutputShapes_EveryJsonAnswerKind_StayOpenAndTrue()
    {
        var report = new MutationReport("EngineFault-OddOutputShapes");
        foreach (var (kind, file, check) in JsonKinds)
        {
            var bytes = File.ReadAllBytes(file);
            var bom = new byte[3 + bytes.Length];
            bom[0] = 0xEF; bom[1] = 0xBB; bom[2] = 0xBF;
            bytes.CopyTo(bom, 3);
            var scenarios = new List<(string Name, byte[] Bytes, bool MustReject)>
            {
                ("empty output", Array.Empty<byte>(), true),
                ("only spaces", Encoding.UTF8.GetBytes("   \t\r\n  "), true),
                ("BOM before JSON", bom, false),
                ("warning line before JSON", Encoding.UTF8.GetBytes("Warning: using fallback\n"), false),
                ("HTML instead of JSON", Encoding.UTF8.GetBytes("<html><body>Error 502</body></html>\n"), true),
                ("two JSON objects", Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes) + "\n" + Encoding.UTF8.GetString(bytes)), false),
                ("Windows-1252 byte in a string", Encoding.Latin1.GetBytes(CorruptValue(bytes, kind)), false),
            };
            foreach (var (name, scenarioBytes, mustReject) in scenarios)
            {
                var label = $"{kind}: {name}";
                var acceptedBefore = report.AcceptedByParser;
                check(report, label, scenarioBytes);
                if (mustReject && report.AcceptedByParser > acceptedBefore)
                    report.Add($"{label} :: expected the parser to reject this");
            }
        }
        Finish(report);
    }

    private static object ScenarioBytes(string path, int exit, string? stderr = null)
    {
        var steps = new List<object> { new { out_file = path } };
        if (stderr is not null) steps.Add(new { err = stderr });
        return new { steps, exit };
    }

    [Fact]
    public async Task OddOutputShapes_ThroughTheRealRunner_FitPagesStayOpenAndHonest()
    {
        var report = new MutationReport("EngineFault-RunnerOddOutputs");
        var fit = File.ReadAllBytes(Real("fit-n5.json"));
        using var fake = new FakeEngine();
        using var runner = fake.Runner(TimeSpan.FromSeconds(15));

        async Task RunCase(string name, string? stdoutText, string? stderr, int exit)
        {
            var steps = new List<object>();
            if (stdoutText is not null)
            {
                var path = Path.Combine(fake.Dir, "out-" + Guid.NewGuid().ToString("N")[..6] + ".bin");
                File.WriteAllText(path, stdoutText, new UTF8Encoding(false));
                steps.Add(new { out_file = path });
            }
            if (stderr is not null) steps.Add(new { err = stderr });
            fake.Scenario(new { steps, exit });
            var r = await runner.RunAsync(LlmFitCommands.Fit(new FitOptions { Limit = 5 }), LlmFitParsers.Fit)
                .WaitAsync(TimeSpan.FromSeconds(20));
            Observe($"runner {name}: status={r.Status} exit={r.ExitCode} message=\"{r.Message}\"");
            var d = new PageDriver(report, $"Fit: {name}");
            if (r.IsOk && r.Value is not null) EngineMutationTests.DriveFit(d, r.Value);
            else DriveAllPages(d, r);
            d.Try("ModelDetailFit", () => ModelDetailViewStateBuilder.FromResult("Qwen/Qwen2.5-7B-Instruct", r));
        }

        await RunCase("empty output", "", null, 0);
        await RunCase("only spaces", "  \t\r\n ", null, 0);
        await RunCase("BOM before JSON", "\uFEFF" + Encoding.UTF8.GetString(fit), null, 0);
        await RunCase("warning line before JSON", "Warning: using fallback\n" + Encoding.UTF8.GetString(fit), null, 0);
        await RunCase("two JSON objects", Encoding.UTF8.GetString(fit) + "\n" + Encoding.UTF8.GetString(fit), null, 0);
        await RunCase("HTML instead of JSON", "<html><body>Error 502</body></html>\n", null, 0);

        var cp1252Path = Path.Combine(fake.Dir, "cp1252.json");
        var latin = CorruptValue(fit, "Fit");
        File.WriteAllBytes(cp1252Path, Encoding.Latin1.GetBytes(latin));
        fake.Scenario(ScenarioBytes(cp1252Path, 0));
        var cpResult = await runner.RunAsync(LlmFitCommands.Fit(new FitOptions()), LlmFitParsers.Fit)
            .WaitAsync(TimeSpan.FromSeconds(20));
        Observe($"runner Windows-1252 fit: status={cpResult.Status} exit={cpResult.ExitCode} message=\"{cpResult.Message}\" " +
                (cpResult.Value?.Models is { Count: > 0 } ms ? $"first name=\"{ms[0].Name}\"" : ""));
        var cpDriver = new PageDriver(report, "Fit: Windows-1252");
        if (cpResult.IsOk && cpResult.Value is not null) EngineMutationTests.DriveFit(cpDriver, cpResult.Value);
        else DriveAllPages(cpDriver, cpResult);

        await RunCase("output only on stderr, exit 0", null, "Warning: something happened\n", 0);
        await RunCase("output only on stderr, exit 1", null, "Error: model not found\n", 1);
        await RunCase("exit 1 with valid JSON", Encoding.UTF8.GetString(fit), null, 1);
        await RunCase("exit 0 with error text", "Error: something went wrong\n", null, 0);
        await RunCase("exit 0 with error JSON", "{\"error\":{\"kind\":\"model_not_found\",\"message\":\"boom\"}}\n", null, 0);
        Finish(report);
    }

    // ----- exit codes and blocked starts -----

    [Fact]
    public async Task ExitCodes_ShowTrueSentences_OnEveryPage()
    {
        var report = new MutationReport("EngineFault-ExitCodes");
        var cases = new (string Name, int ExitCode, string Stderr, string? MustContain)[]
        {
            ("3221225781 missing DLL", unchecked((int)3221225781), "", null),
            ("3221225506 access denied", unchecked((int)3221225506), "", null),
            ("1 with Access is denied", 1, "Access is denied\n", "Access is denied"),
            ("1 with Error: Access is denied", 1, "Error: Access is denied\n", "Access is denied"),
        };
        using var fake = new FakeEngine();
        using var runner = fake.Runner(TimeSpan.FromSeconds(15));
        foreach (var (name, code, stderr, mustContain) in cases)
        {
            object[] steps = stderr.Length > 0 ? new object[] { new { err = stderr } } : Array.Empty<object>();
            fake.Scenario(new { steps, exit = code });
            var r = await runner.RunAsync(LlmFitCommands.Fit(new FitOptions { Limit = 5 }), LlmFitParsers.Fit)
                .WaitAsync(TimeSpan.FromSeconds(20));
            Observe($"exit case {name}: status={r.Status} exitCode={r.ExitCode} message=\"{r.Message}\"");
            if (r.Status != LlmFitStatus.Failed) report.Add($"{name} :: expected Failed, got {r.Status}");
            if (r.ExitCode != code) report.Add($"{name} :: exit code {r.ExitCode}, expected {code}");
            if (string.IsNullOrWhiteSpace(r.Message)) report.Add($"{name} :: empty message");
            if (mustContain is not null && !r.Message.Contains(mustContain, StringComparison.OrdinalIgnoreCase))
                report.Add($"{name} :: message does not include llmfit's text: {r.Message}");
            var d = new PageDriver(report, $"exit {name}");
            DriveAllPages(d, r);
            d.Try("ModelDetail", () => ModelDetailViewStateBuilder.FromResult("m", r));

            // The same exit code when the app asks the engine for its version (About, and the gate every page uses).
            fake.Scenario(new { answers_version = true, steps, exit = code });
            var probe = await EngineProbe.CheckAsync(FakeEngine.Exe, TimeSpan.FromSeconds(10));
            Observe($"probe case {name}: state={probe.State} message=\"{probe.Message}\"");
            if (probe.State != EngineState.Broken) report.Add($"{name} :: expected Broken probe, got {probe.State}");
            d.Try("About", () => AboutState(probe));
        }
        Finish(report);
    }

    [Fact]
    public void InvalidProgramMessages_For193And216_ArePlainSentences()
    {
        foreach (var code in new[] { 193, 216 })
        {
            var message = EngineProcess.StartFailureMessage(new Win32Exception(code));
            Assert.DoesNotContain("%1", message);
            Assert.Contains("not a valid Windows program", message);
        }
    }

    [Fact]
    public async Task MissingEngine_AndInvalidProgram_EveryPageStaysOpenAndTrue()
    {
        var report = new MutationReport("EngineFault-MissingAndInvalid");

        // Missing exe.
        var missing = Path.Combine(TestPaths.Scratch, "no-engine-" + Guid.NewGuid().ToString("N")[..6], "llmfit.exe");
        var missingProbe = await EngineProbe.CheckAsync(missing, TimeSpan.FromSeconds(5));
        Observe($"missing exe probe: state={missingProbe.State} message=\"{missingProbe.Message}\"");
        if (missingProbe.State != EngineState.Missing) report.Add($"missing exe probe: state {missingProbe.State}");
        var dMissing = new PageDriver(report, "missing exe");
        dMissing.Try("About", () => AboutState(missingProbe));
        using (var host = new EngineHost(() => missing))
        {
            var status = await host.CheckEngineAsync();
            var fit = await host.Client.FitAsync(new FitOptions { Limit = 5 }).WaitAsync(TimeSpan.FromSeconds(10));
            var sys = await host.Client.SystemAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Observe($"missing host fit: status={fit.Status} message=\"{fit.Message}\"; system={sys.Status}");
            if (fit.Status != LlmFitStatus.EngineMissing) report.Add($"missing host fit: expected EngineMissing, got {fit.Status}");
            if (fit.Message != LlmFitMessages.Missing(missing)) report.Add($"missing host fit: message \"{fit.Message}\"");
            DriveAllPages(dMissing, fit);
            DriveAllPages(dMissing, sys);
            dMissing.Try("AboutHost", () => AboutState(status));
        }

        // A file that is not a program (ERROR_BAD_EXE_FORMAT, 193).
        var bad = Path.Combine(TestPaths.Scratch, "not-a-program-" + Guid.NewGuid().ToString("N")[..6] + ".exe");
        File.WriteAllText(bad, "this is not a program");
        var badProbe = await EngineProbe.CheckAsync(bad, TimeSpan.FromSeconds(5));
        Observe($"invalid program probe: state={badProbe.State} message=\"{badProbe.Message}\"");
        if (badProbe.State != EngineState.Broken) report.Add($"invalid program: expected Broken, got {badProbe.State}");
        if (string.IsNullOrWhiteSpace(badProbe.Message)) report.Add("invalid program: empty message");
        var dBad = new PageDriver(report, "invalid program");
        dBad.Try("About", () => AboutState(badProbe));
        using (var host = new EngineHost(() => bad))
        {
            var status = await host.CheckEngineAsync();
            var fit = await host.Client.FitAsync(new FitOptions { Limit = 5 }).WaitAsync(TimeSpan.FromSeconds(10));
            Observe($"invalid program host fit: status={fit.Status} kind={fit.ErrorKind} message=\"{fit.Message}\"");
            if (fit.Status != LlmFitStatus.StartFailed) report.Add($"invalid program: expected StartFailed, got {fit.Status}");
            if (string.IsNullOrWhiteSpace(fit.Message)) report.Add("invalid program: empty message");
            DriveAllPages(dBad, fit);
            dBad.Try("AboutHost", () => AboutState(status));
        }
        var direct = EngineProcess.TryStart(bad, ["--no-dashboard", "--version"], out var failure);
        Observe($"invalid program direct start: started={direct is not null} failure=\"{failure}\"");
        if (direct is not null) { direct.Dispose(); report.Add("invalid program: a text file was started as a program"); }
        if (string.IsNullOrWhiteSpace(failure)) report.Add("invalid program: direct start gave no failure text");

        // Blocked by group policy (1260) and by a virus scanner (225): Windows refuses CreateProcess with these
        // codes. They cannot be forced on this laptop without changing policy or installing a scanner, so the
        // same TryStart path as 193 is checked with the Windows message for each code, through every page.
        foreach (var code in new[] { 1260, 225 })
        {
            var message = $"llmfit could not be started: {new Win32Exception(code).Message}";
            Observe($"Win32 {code}: \"{message}\"");
            if (new Win32Exception(code).Message.Length == 0) report.Add($"Win32 {code}: empty Windows message");
            var status = new EngineStatus { State = EngineState.Broken, ExePath = @"C:\app\engine\llmfit.exe", Message = message };
            var d = new PageDriver(report, $"Win32 {code}");
            d.Try("About", () => AboutState(status));
            DriveAllPages(d, new LlmFitResult<FitDocument>
            {
                Status = LlmFitStatus.StartFailed,
                Message = message,
                ErrorKind = "engine-broken",
            });
        }
        Finish(report);
    }

    // ----- text answers (doctor, hf-search, update) -----

    private static void DriveHfSearch(PageDriver d, HfSearchResult r)
    {
        d.Try("GetModels", () =>
        {
            var state = r.NoResults
                ? new SearchState
                {
                    Phase = SearchPhase.NoResults,
                    Query = r.Query ?? "q",
                    Message = r.NoResultsMessage ?? HfSearchResult.NoResultsLine,
                }
                : new SearchState { Phase = SearchPhase.Results, Query = r.Query ?? "q", Rows = r.Rows };
            return state;
        });
    }

    [Fact]
    public void TextAnswers_DoctorAndHfSearch_OddOutput_StayOpenAndTrue()
    {
        var report = new MutationReport("EngineFault-TextAnswers");
        var doctor = File.ReadAllBytes(Real("doctor.txt"));
        var hf = File.ReadAllBytes(Real("hf-search.txt"));

        void CheckDoctor(string label, byte[] bytes) =>
            AnswerMutations.CheckOne(report, "Doctor: " + label, bytes, LlmFitParsers.Doctor,
                (d, doc) => d.Try("ThisPc", () => ThisPcViewStateBuilder.BuildDoctor(Ok(doc))));

        void CheckHf(string label, byte[] bytes) =>
            AnswerMutations.CheckOne(report, "HfSearch: " + label, bytes, LlmFitParsers.HfSearch, DriveHfSearch);

        foreach (var (name, data) in new[] { ("doctor", doctor), ("hf-search", hf) })
        {
            Action<string, byte[]> check = name == "doctor" ? CheckDoctor : CheckHf;
            check("empty output", Array.Empty<byte>());
            check("only spaces", Encoding.UTF8.GetBytes("  \n\t \n"));
            check("HTML", Encoding.UTF8.GetBytes("<html><body>Error</body></html>\n"));
            var bom = new byte[3 + data.Length];
            bom[0] = 0xEF; bom[1] = 0xBB; bom[2] = 0xBF;
            data.CopyTo(bom, 3);
            check("BOM before text", bom);
            for (var i = 1; i <= 10; i++)
                check($"cut at {i}/11", data.AsSpan(0, data.Length * i / 11).ToArray());
        }
        // Windows-1252 bytes inside a valid doctor report: the report text then holds U+FFFD replacement characters.
        var doctorCp = CorruptValueWithCp1252(doctor, "llmfit");
        CheckDoctor("Windows-1252 byte", Encoding.Latin1.GetBytes(doctorCp));
        // Windows-1252 bytes in an hf-search query and in a repository row.
        var hfQueryCp = CorruptValueWithCp1252(hf, "matching '");
        CheckHf("Windows-1252 byte in query", Encoding.Latin1.GetBytes(hfQueryCp));
        var hfRowCp = CorruptValueWithCp1252(hf, "Qwen/Qwen4");
        CheckHf("Windows-1252 byte in a row", Encoding.Latin1.GetBytes(hfRowCp));
        Observe("Windows-1252 text answers accepted where noted; replacement characters are observed, not a failed sentence.");
        Finish(report);
    }

    [Fact]
    public void Updates_OddTextAnswers_StayOpenAndTrue()
    {
        var report = new MutationReport("EngineFault-Updates");
        var dir = Path.Combine(TestPaths.ModelledFixtures, "update");
        var cases = new List<(string Name, LongCommandOutcome Outcome, bool Clearing)>();
        foreach (var name in new[] { "success", "up-to-date", "status", "clear", "network-error", "write-error" })
        {
            var outFile = Path.Combine(dir, name + ".stdout.txt");
            var errFile = Path.Combine(dir, name + ".stderr.txt");
            string[] stdout = File.Exists(outFile) ? File.ReadAllLines(outFile) : Array.Empty<string>();
            string[] stderr = File.Exists(errFile) ? File.ReadAllLines(errFile) : Array.Empty<string>();
            cases.Add(($"fixture {name} done", new LongCommandOutcome
            {
                State = LongCommandState.Done, ExitCode = 0, StdoutLines = stdout, StderrLines = stderr,
            }, name == "clear"));
            cases.Add(($"fixture {name} failed", new LongCommandOutcome
            {
                State = LongCommandState.Failed, ExitCode = 1, StdoutLines = stdout, StderrLines = stderr,
                Message = LlmFitMessages.ForExit(1, stderr.FirstOrDefault()),
            }, false));
            for (var i = 1; i <= 10; i += 3)
            {
                var cut = stdout.Take(Math.Max(0, stdout.Length * i / 11)).ToList();
                cases.Add(($"fixture {name} cut at {i}/11", new LongCommandOutcome
                {
                    State = LongCommandState.Done, ExitCode = 0, StdoutLines = cut, StderrLines = [],
                }, false));
            }
        }
        cases.Add(("empty stdout and stderr", new LongCommandOutcome { State = LongCommandState.Done, ExitCode = 0 }, false));
        cases.Add(("HTML output", new LongCommandOutcome
        {
            State = LongCommandState.Done, ExitCode = 0,
            StdoutLines = ["<html><body>502 Bad Gateway</body></html>"], StderrLines = [],
        }, false));
        cases.Add(("output only on stderr, done", new LongCommandOutcome
        {
            State = LongCommandState.Done, ExitCode = 0, StderrLines = ["Error: could not clear cache"],
        }, true));
        cases.Add(("cancelled with partial output", new LongCommandOutcome
        {
            State = LongCommandState.Cancelled, StdoutLines = ["Fetching trending models..."], StderrLines = [],
            Message = LlmFitMessages.Cancelled,
        }, false));

        var driverLabel = 0;
        foreach (var (name, outcome, clearing) in cases)
        {
            var d = new PageDriver(report, $"Updates {++driverLabel}: {name}");
            d.Try("Updates", () => new object?[]
            {
                CatalogueResult.FromOutcome(outcome, clearing),
                CatalogueStatus.FromResult(Ok(string.Join('\n', outcome.StdoutLines))),
                CatalogueStatus.FromResult(new LlmFitResult<string>
                {
                    Status = outcome.State == LongCommandState.Done ? LlmFitStatus.Ok : LlmFitStatus.Failed,
                    Value = outcome.State == LongCommandState.Done ? string.Join('\n', outcome.StdoutLines) : null,
                    Message = outcome.Message,
                    Stderr = string.Join('\n', outcome.StderrLines),
                }),
            });
        }
        Finish(report);
    }

    [Fact]
    public void SettingsAndAbout_DefaultStates_StayOpenAndTrue()
    {
        var report = new MutationReport("EngineFault-PagesSmoke");
        var d = new PageDriver(report, "default states");
        d.Try("Settings", () => SettingsViewStateBuilder.FromStateData(null));
        d.Try("About", () => AboutViewStateBuilder.FromStateData(null));
        d.Try("Updates", () => new object?[]
        {
            CatalogueStatus.FromResult(Ok("No catalogue cache yet.")),
            CatalogueStatus.FromResult(Ok("")),
            new CatalogueResult(LongCommandState.Done, "", ""),
        });
        Finish(report);
    }
}
