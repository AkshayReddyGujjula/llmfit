using System.Runtime.InteropServices;
using System.Text.Json;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.ThisPc;

[Collection(ProcessCollection.Name)]
public sealed class ThisPcViewStateTests
{
    [Fact]
    public async Task Real_system_fixture_preserves_every_llmfit_value()
    {
        var path = Path.Combine(TestPaths.RealFixtures, "system.json");
        var doc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.System, path);
        var sys = ThisPcViewStateBuilder.BuildSystem(doc);

        Assert.Equal("Intel(R) Core(TM) Ultra 7 258V", sys.CpuName);
        Assert.Equal("8", sys.CpuCoresText);
        Assert.Equal("31.55", sys.TotalRamGbText);
        Assert.Equal("13.39", sys.AvailableRamGbText);
        Assert.Equal("SYCL", sys.Backend);
        Assert.True(sys.HasGpu);
        Assert.True(sys.UnifiedMemory);
        Assert.Equal("Yes", sys.UnifiedMemoryText);
        Assert.Equal("Intel(R) Arc(TM) 140V GPU (16GB)", sys.GpuName);
        Assert.Equal("1", sys.GpuCountText);
        Assert.Equal("17.98", sys.GpuVramGbText);
        Assert.Equal("-", sys.GpuAvailableGbText);
        Assert.Equal("Intel(R) Arc(TM) 140V GPU (16GB) (unified memory, 17.98 GB shared, SYCL)", sys.GpuSummary);
        Assert.Equal(sys.GpuSummary, sys.GpuBarSummary);

        Assert.Single(sys.Gpus);
        var gpu = sys.Gpus[0];
        Assert.Equal("Intel(R) Arc(TM) 140V GPU (16GB)", gpu.Name);
        Assert.Equal("17.98", gpu.VramGbText);
        Assert.Equal("Shared memory", gpu.VramLabel); // not "VRAM (per card)": it is the PC's own memory
        Assert.Equal("-", gpu.FreeVramGbText);
        Assert.Equal("-", gpu.MemoryBandwidthGbpsText);
        Assert.Equal("Yes", gpu.UnifiedMemoryText);

        Assert.Single(sys.Providers);
        var provider = sys.Providers[0];
        Assert.Equal("llama.cpp", provider.Name);
        Assert.False(provider.Available);
        Assert.Equal("Not detected", provider.AvailableText);
        Assert.Equal("separate", provider.BinaryStyle);
        Assert.Equal("not in PATH, set LLAMA_CPP_PATH", provider.DetectionHint);
        Assert.Equal("-", provider.LlamaCliPath);
        Assert.Equal("-", provider.LlamaServerPath);
        Assert.Equal("Not running", provider.ServerRunningText);
    }

    [Theory]
    [InlineData(false, "llama-cli.exe", null, "Not checked by llmfit")]
    [InlineData(false, null, "llama-server.exe", "Not checked by llmfit")]
    [InlineData(false, "llama-cli.exe", "llama-server.exe", "Not checked by llmfit")]
    [InlineData(false, " ", null, "Not running")]
    [InlineData(true, null, null, "Something answers on its port")]
    [InlineData(null, "llama-cli.exe", null, "-")]
    public void Llama_server_status_distinguishes_a_skipped_probe(bool? running, string? cli, string? server, string expected)
    {
        var doc = new SystemDocument
        {
            Providers = new Dictionary<string, ProviderStatus>
            {
                ["llama.cpp"] = new() { ServerRunning = running, LlamaCliPath = cli, LlamaServerPath = server },
            },
        };

        var provider = Assert.Single(ThisPcViewStateBuilder.BuildSystem(doc).Providers);
        Assert.Equal(running, provider.ServerRunning);
        Assert.Equal(expected, provider.ServerRunningText);
    }

    [Fact]
    public async Task Real_hardware_fixtures_build_profiles_detail_and_path()
    {
        var listDoc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.HardwareList, Path.Combine(TestPaths.RealFixtures, "hardware-list.json"));
        var pathDoc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.HardwarePath, Path.Combine(TestPaths.RealFixtures, "hardware-path.json"));
        var showDoc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.HardwareShow, Path.Combine(TestPaths.RealFixtures, "hardware-show.json"));

        var profiles = ThisPcViewStateBuilder.BuildProfilesFromDocuments(listDoc, pathDoc.Path, pathDoc.Exists, null, showDoc);
        Assert.Equal(ThisPcSectionState.Ready, profiles.State);
        Assert.Equal(3, profiles.Profiles.Count);
        Assert.Equal("apple-m3-max-128gb", profiles.Profiles[0].Name);
        Assert.Equal("128", profiles.Profiles[0].TotalRamGbText);
        Assert.Equal("Yes", profiles.Profiles[0].UnifiedMemoryText);
        Assert.Equal("400", profiles.Profiles[0].GpuBandwidthGbpsText);
        Assert.Equal("-", profiles.Profiles[0].GpuComputeTflopsFp16Text);
        Assert.Equal("bundled", profiles.Profiles[0].Origin);

        Assert.Equal(@"C:\Users\user\AppData\Roaming\llmfit\hardware", profiles.ProfilesPath);
        Assert.False(profiles.ProfilesPathExists);

        var detail = profiles.SelectedProfile!;
        Assert.Equal("nvidia-rtx-4090", detail.Name);
        Assert.Equal("bundled", detail.Origin);
        Assert.Equal("1", detail.SchemaVersionText);
        Assert.Equal("RTX 4090", detail.MatchGpuContains);
        Assert.False(detail.CalibrationApplied);
        Assert.Contains(detail.HardwareEntries, r => r.Label == "Total RAM" && r.Value == "64.00 GB");
        Assert.Contains(detail.HardwareEntries, r => r.Label == "GPU bandwidth" && r.Value == "1008 GB/s");
        Assert.Contains(detail.HardwareEntries, r => r.Label == "DDR bandwidth" && r.Value == "90 GB/s");
        Assert.Contains(detail.HardwareEntries, r => r.Label == "GPU fp16 throughput" && r.Value == "165.2 TFLOP/s");
        Assert.Equal("Note: profiles carry no VRAM figure, so VRAM stays as detected here.", detail.EffectiveNote);
        Assert.Equal("64.00", detail.Effective.TotalRamGbText);
        Assert.Equal("17.98", detail.Effective.GpuVramGbText);
        Assert.Equal("1008", detail.Effective.GpuBandwidthGbpsText);
        Assert.Equal("0.55", detail.Effective.EfficiencyText);
    }

    [Fact]
    public async Task Real_doctor_fixture_preserves_markdown_verbatim()
    {
        var doctorText = await File.ReadAllTextAsync(Path.Combine(TestPaths.RealFixtures, "doctor.txt"));
        var report = LlmFitParsers.ParseBytes(LlmFitParsers.Doctor, System.Text.Encoding.UTF8.GetBytes(doctorText));
        var view = ThisPcViewStateBuilder.BuildDoctor(new LlmFitResult<DoctorReport>
        {
            Status = LlmFitStatus.Ok,
            Value = report,
        });

        Assert.Equal(ThisPcSectionState.Ready, view.State);
        Assert.Equal(doctorText, view.Markdown);
    }

    /// <summary>llmfit's report asks for a post on llmfit's GitHub; what Copy report copies says where it really goes,
    /// which Windows and processor it came from, and keeps llmfit's text.</summary>
    [Fact]
    public void Copied_report_says_where_to_send_it_and_keeps_llmfits_text()
    {
        const string report = "# llmfit doctor report\n\nPaste this whole report into a GitHub issue\r\n  raw\ttext \n";
        var info = new DoctorReportInfo("Windows 11, version 25H2, build 26200",
            "Processor: x64 PC, x64 app, plain app folder");
        Assert.Equal("LLMfit For Windows 1.0.3\nWindows 11, version 25H2, build 26200\n"
            + "Processor: x64 PC, x64 app, plain app folder\nEmail this report to " + ProductInfo.SupportEmail
            + "\nPlease do not post it on the llmfit project.\nRead it before you send it.\n\n" + report,
            DoctorView.EmailText(report, "1.0.3", info));
        Assert.Contains(ProductInfo.SupportEmail + ".", DoctorView.EmailHint);
        // The other button reads "Run doctor" before and "Refresh doctor" after the report: name the one that stays.
        Assert.Contains("Copy report", DoctorView.EmailHint);
        Assert.DoesNotContain("Run doctor", DoctorView.EmailHint);
        // llmfit's report right below it asks for a post on GitHub: the hint says who that is meant for.
        Assert.Contains("meant for users of the llmfit program itself", DoctorView.EmailHint);
    }

    [Fact]
    public void Windows_line_uses_the_build_number_to_tell_windows_11_from_10()
    {
        Assert.Equal("Windows 11, version 25H2, build 26200",
            DoctorReportInfo.DescribeWindows("Windows 10 Home", "25H2", "26200"));
        Assert.Equal("Windows 11, version 23H2, build 22631",
            DoctorReportInfo.DescribeWindows("Windows 10 Pro", "23H2", "22631"));
        Assert.Equal("Windows 10, version 22H2, build 19045",
            DoctorReportInfo.DescribeWindows("Windows 10 Pro", "22H2", "19045"));
        Assert.Equal("Windows 11, build 26100",
            DoctorReportInfo.DescribeWindows("Windows 10 Pro", null, "26100"));
        Assert.Equal("Windows Server 2025 Standard, version 24H2, build 26100",
            DoctorReportInfo.DescribeWindows("Windows Server 2025 Standard", "24H2", "26100"));
    }

    [Fact]
    public void Processor_line_tells_the_pc_and_app_types_and_whether_it_is_the_store_package()
    {
        Assert.Equal("Processor: x64 PC, x64 app, plain app folder",
            DoctorReportInfo.DescribeProcessor(DoctorReportInfo.ImageFileMachineAmd64, Architecture.X64, false));
        Assert.Equal("Processor: ARM64 PC, x64 app, from the Microsoft Store package",
            DoctorReportInfo.DescribeProcessor(DoctorReportInfo.ImageFileMachineArm64, Architecture.X64, true));
        Assert.Equal("Processor: ARM64 PC, ARM64 app, plain app folder",
            DoctorReportInfo.DescribeProcessor(DoctorReportInfo.ImageFileMachineArm64, Architecture.Arm64, false));
    }

    [Fact]
    public void Live_doctor_info_has_plain_windows_and_processor_lines_without_private_names()
    {
        var info = DoctorReportInfo.Capture();
        Assert.StartsWith("Windows ", info.WindowsLine);
        Assert.Contains("build ", info.WindowsLine);
        Assert.StartsWith("Processor: ", info.ProcessorLine);
        Assert.Contains(" PC, ", info.ProcessorLine);
        Assert.Contains(" app, ", info.ProcessorLine);
        Assert.Equal("plain app folder", info.ProcessorLine[^"plain app folder".Length..]);
        if (!string.IsNullOrEmpty(Environment.UserName))
        {
            Assert.DoesNotContain(Environment.UserName, info.WindowsLine, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Environment.UserName, info.ProcessorLine, StringComparison.OrdinalIgnoreCase);
        }
        if (!string.IsNullOrEmpty(Environment.MachineName))
        {
            Assert.DoesNotContain(Environment.MachineName, info.WindowsLine, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Environment.MachineName, info.ProcessorLine, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Error_message_names_the_log_folder_without_the_user_name_and_is_always_true()
    {
        var local = @"C:\Users\user\AppData\Local";
        var profile = @"C:\Users\user";
        Assert.Equal(@"%LOCALAPPDATA%\LlmFitWindows\logs",
            ReportText.DisplayFolder(local + @"\LlmFitWindows\logs", local, profile));
        Assert.Equal(@"%LOCALAPPDATA%\Packages\LLMFitWindows.StoreTest_bktcaf2969mft\LocalState\logs",
            ReportText.DisplayFolder(local + @"\Packages\LLMFitWindows.StoreTest_bktcaf2969mft\LocalState\logs", local, profile));
        Assert.Equal(@"%USERPROFILE%\Desktop\portable\logs",
            ReportText.DisplayFolder(profile + @"\Desktop\portable\logs", local, profile));
        Assert.Equal(@"D:\Tools\LlmFitWindows\logs",
            ReportText.DisplayFolder(@"D:\Tools\LlmFitWindows\logs", local, profile));

        var message = ReportText.ErrorMessage(local + @"\LlmFitWindows\logs", local, profile);
        Assert.Equal(@"Something went wrong. The app's log is at %LOCALAPPDATA%\LlmFitWindows\logs.", message);
        Assert.DoesNotContain("Nothing on this PC was changed", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(profile, message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void No_gpu_and_pcie_links_and_calibration_entries_format_cleanly()
    {
        var noGpuDoc = new SystemDocument
        {
            System = new SystemSpecs
            {
                CpuName = "Test CPU",
                CpuCores = new LlmNumber("4"),
                TotalRamGb = new LlmNumber("16.00"),
                AvailableRamGb = new LlmNumber("9.50"),
                HasGpu = false,
                UnifiedMemory = false,
                Backend = "CPU (x86)",
                Gpus = [],
            },
        };
        var noGpu = ThisPcViewStateBuilder.BuildSystem(noGpuDoc);
        Assert.Equal("None that llmfit can use", noGpu.GpuName);
        Assert.Equal("-", noGpu.GpuVramGbText);
        Assert.Empty(noGpu.Gpus);

        var pcieDoc = new SystemDocument
        {
            System = new SystemSpecs
            {
                HasGpu = true,
                Gpus =
                [
                    new GpuGroup
                    {
                        Name = "Test Discrete GPU",
                        Backend = "CUDA",
                        Count = new LlmNumber("2"),
                        VramGb = new LlmNumber("24.00"),
                        FreeVramGb = new LlmNumber("22.10"),
                        MemoryBandwidthGbps = new LlmNumber("1008.0"),
                        UnifiedMemory = false,
                        PcieLinks =
                        [
                            new PcieLink
                            {
                                Index = new LlmNumber("0"),
                                Generation = new LlmNumber("4"),
                                Width = new LlmNumber("16"),
                                MaxGeneration = new LlmNumber("4"),
                                MaxWidth = new LlmNumber("16"),
                            },
                        ],
                    },
                ],
            },
        };
        var pcie = ThisPcViewStateBuilder.BuildSystem(pcieDoc);
        Assert.Equal("#0: Gen 4 x16 (max Gen 4 x16)", pcie.Gpus[0].PcieLinks[0]);
        Assert.Equal("22.10", pcie.Gpus[0].FreeVramGbText);
        Assert.Equal("1008.0", pcie.Gpus[0].MemoryBandwidthGbpsText);
        Assert.Equal("Test Discrete GPU x2 (24.00 GB VRAM each = 48 GB total, 22.10 GB free, CUDA)", pcie.GpuSummary);
        Assert.Equal(pcie.GpuSummary, pcie.GpuBarSummary);

        // More GPU groups than the bar shows: llmfit's TUI bar appends " +N more" (tui_ui.rs, draw_system_bar).
        var twoGroupsDoc = pcieDoc with
        {
            System = pcieDoc.System! with
            {
                Gpus =
                [
                    pcieDoc.System.Gpus![0],
                    new GpuGroup
                    {
                        Name = "Second GPU",
                        Backend = "CUDA",
                        Count = new LlmNumber("1"),
                        VramGb = new LlmNumber("12.00"),
                        UnifiedMemory = false,
                    },
                ],
            },
        };
        var twoGroups = ThisPcViewStateBuilder.BuildSystem(twoGroupsDoc);
        Assert.Equal("Test Discrete GPU x2 (24.00 GB VRAM each = 48 GB total, 22.10 GB free, CUDA) +1 more", twoGroups.GpuBarSummary);
        Assert.Equal("Test Discrete GPU x2 (24.00 GB VRAM each = 48 GB total, 22.10 GB free, CUDA)", twoGroups.GpuSummary);

        var calJson = """
        {
          "origin": "bundled",
          "calibration_applied": false,
          "profile": {
            "schema_version": 1,
            "name": "ryzen-ai-max-plus-395",
            "hardware": { "total_ram_gb": 128.0, "unified_memory": true },
            "estimation": { "efficiency": 0.72, "run_mode_factors": { "gpu": 1.0 } },
            "calibration": [
              { "model": "Qwen/Qwen2.5-7B-Instruct", "quant": "Q4_K_M", "run_mode": "gpu", "measured_tps": 55.2, "source": "bench" }
            ]
          },
          "effective": { "total_ram_gb": 128.0, "unified_memory": true, "gpu_vram_gb": 96.0, "gpu_bandwidth_gbps": 256.0, "efficiency": 0.72 }
        }
        """;
        var showDoc = JsonSerializer.Deserialize<HardwareShowDocument>(calJson, LlmFitParsers.Options)!;
        var detail = ThisPcViewStateBuilder.BuildProfileDetailFromDocument(showDoc);
        Assert.Contains(detail.EstimationEntries, e => e.Label == "Bandwidth efficiency" && e.Value == "0.72");
        Assert.Contains(detail.EstimationEntries, e => e.Label == "Run mode gpu" && e.Value == "x1.00");
        Assert.Single(detail.CalibrationEntries);
        Assert.Equal("55.2", detail.CalibrationEntries[0].MeasuredTpsText);
        Assert.Equal("gpu", detail.CalibrationEntries[0].RunMode);
        Assert.Null(detail.EffectiveNote);

        // A profile that leaves fp16 out still shows llmfit's own "not set" row; a non-unified profile gets
        // llmfit's VRAM note under "On this machine".
        const string notSetJson = """
        {
          "origin": "bundled",
          "calibration_applied": false,
          "profile": {
            "schema_version": 1,
            "name": "not-set-profile",
            "hardware": { "total_ram_gb": 64.0, "unified_memory": false, "gpu_memory_bandwidth_gbps": 1008.0, "ddr_bandwidth_gbps": 90.0 }
          },
          "effective": { "total_ram_gb": 64.0, "unified_memory": false, "gpu_vram_gb": 24.0, "gpu_bandwidth_gbps": 1008.0, "efficiency": 0.55 }
        }
        """;
        var notSetDoc = JsonSerializer.Deserialize<HardwareShowDocument>(notSetJson, LlmFitParsers.Options)!;
        var notSet = ThisPcViewStateBuilder.BuildProfileDetailFromDocument(notSetDoc);
        Assert.Contains(notSet.HardwareEntries,
            r => r.Label == "GPU fp16 throughput" && r.Value == "not set (prefill and TTFT report null)");
        Assert.Equal("Note: profiles carry no VRAM figure, so VRAM stays as detected here.", notSet.EffectiveNote);
    }

    [Fact]
    public async Task Fake_engine_handles_error_states_and_hardware_validate()
    {
        // Engine missing
        using var missingRunner = new LlmFitRunner(Path.Combine(TestPaths.Scratch, "no-engine", "llmfit.exe"));
        var missing = await ThisPcLoader.LoadSystemAsync(new LlmFitClient(missingRunner));
        Assert.Equal(ThisPcStateKind.EngineMissing, missing.Kind);

        using var fake = new FakeEngine();
        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);

        // Crashed
        fake.Scenario(new
        {
            steps = new object[] { new { err = "fatal panic\n" } },
            exit = 101,
        });
        var crashed = await ThisPcLoader.LoadSystemAsync(client);
        Assert.Equal(ThisPcStateKind.EngineCrashed, crashed.Kind);
        Assert.Contains("fatal panic", crashed.ErrorDetail);

        // Bad JSON
        fake.Scenario(new
        {
            steps = new object[] { new { @out = "{broken json" } },
            exit = 0,
        });
        var badJson = await ThisPcLoader.LoadSystemAsync(client);
        Assert.Equal(ThisPcStateKind.BadOutput, badJson.Kind);
        Assert.Equal(LlmFitMessages.BadJson, badJson.ErrorBody);

        // Hardware validate valid (exit 0)
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { @out = """{"ok":true,"results":[{"path":"custom.json","ok":true,"name":"custom-box"}]}""" },
            },
            exit = 0,
        });
        var valid = await ThisPcLoader.ValidateProfileAsync(client, "custom.json");
        Assert.True(valid.Ok);
        Assert.Single(valid.Results);
        Assert.Equal("custom-box", valid.Results[0].Name);

        // Hardware validate invalid (stdout JSON + exit 1 + stderr summary)
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { @out = """{"ok":false,"results":[{"path":"bad.json","ok":false,"error":"unknown field 'foo'"}]}""" },
                new { err = "Error: 1 of 1 profile file(s) failed validation\n" },
            },
            exit = 1,
        });
        var invalid = await ThisPcLoader.ValidateProfileAsync(client, "bad.json");
        Assert.False(invalid.Ok);
        Assert.Single(invalid.Results);
        Assert.False(invalid.Results[0].Ok);
        Assert.Equal("unknown field 'foo'", invalid.Results[0].Error);
    }

    [Fact]
    public void State_data_builder_handles_stub_errors_and_filled_state()
    {
        var stub = ThisPcViewStateBuilder.FromStateData(null);
        Assert.Equal(ThisPcStateKind.Error, stub.Kind);

        using var loadingDoc = JsonDocument.Parse("""{"state":"loading"}""");
        Assert.Equal(ThisPcStateKind.Loading, ThisPcViewStateBuilder.FromStateData(loadingDoc.RootElement).Kind);

        using var badDoc = JsonDocument.Parse("""{"state":"bad-json","message":"bad json"}""");
        Assert.Equal(ThisPcStateKind.BadOutput, ThisPcViewStateBuilder.FromStateData(badDoc.RootElement).Kind);

        var sysJson = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "system.json"));
        var listJson = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hardware-list.json"));
        var pathJson = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hardware-path.json"));
        var showJson = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hardware-show.json"));
        using var filledDoc = JsonDocument.Parse(
            $"{{\"system\":{sysJson},\"hardwareList\":{listJson},\"hardwarePath\":{pathJson},\"hardwareShow\":{showJson},\"doctor\":\"# llmfit doctor report\\n- OS: windows\"}}");
        var filled = ThisPcViewStateBuilder.FromStateData(filledDoc.RootElement);
        Assert.Equal(ThisPcStateKind.Ready, filled.Kind);
        Assert.Equal("Intel(R) Core(TM) Ultra 7 258V", filled.System!.CpuName);
        Assert.Equal(3, filled.Profiles.Profiles.Count);
        Assert.Equal("nvidia-rtx-4090", filled.Profiles.SelectedProfile!.Name);
        Assert.Equal(ThisPcSectionState.Ready, filled.Doctor.State);
    }
}
