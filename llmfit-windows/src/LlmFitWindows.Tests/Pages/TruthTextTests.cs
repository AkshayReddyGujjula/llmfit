using System.Xml.Linq;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.ViewState.Settings;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages;

public sealed class TruthTextTests
{
    private static string AppPage(string file) => Path.Combine(TestPaths.AppRoot, "src", "LlmFitWindows.App", "Pages", file);

    [Fact]
    public void This_pc_summary_describes_graphics_llmfit_can_use()
    {
        Assert.Contains("GPU: none that llmfit can use (", File.ReadAllText(AppPage("ThisPcPage.xaml.cs")));
    }

    [Fact]
    public void Get_models_offers_wrapping_install_instructions_and_a_folder_choice()
    {
        var page = XDocument.Load(AppPage("GetModelsPage.xaml"));
        XNamespace winUi = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var instructions = Assert.Single(page.Descendants(winUi + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "To install it, run this command in PowerShell or Terminal. Then choose Check again. If that is not possible on this PC, download llama.cpp yourself and choose its folder in Settings.");
        Assert.Equal("{StaticResource FieldLabelStyle}", (string?)instructions.Attribute("Style"));
        var style = Assert.Single(page.Descendants(winUi + "Style"), element =>
            (string?)element.Attribute(xaml + "Key") == "FieldLabelStyle");
        Assert.Contains(style.Elements(winUi + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "TextWrapping" && (string?)setter.Attribute("Value") == "Wrap");

        var settings = XDocument.Load(AppPage("SettingsPage.xaml"));
        Assert.Contains(settings.Descendants(winUi + "TextBox"), element =>
            (string?)element.Attribute(xaml + "Name") == "LlamaCppPathBox");
    }

    [Fact]
    public void Get_models_describes_the_download_destination_without_naming_a_default()
    {
        var page = File.ReadAllText(AppPage("GetModelsPage.xaml"));
        Assert.Contains("llmfit download fetches one GGUF file (and its parts) into the models folder.", page);
    }

    [Theory]
    [InlineData("For a terminal with llama-bench from llama.cpp and a downloaded model file. In this app, use Benchmark with a running server.")]
    [InlineData("For a terminal where llmfit is installed on its own. In this app, use Get models.")]
    public void Model_detail_commands_have_a_caption_pointing_to_the_in_app_action(string caption)
    {
        Assert.Contains($"Caption(\"{caption}\")", File.ReadAllText(AppPage("ModelDetailPage.xaml.cs")));
    }

    [Theory]
    [InlineData(EngineOptionMetadata.VllmHostHelp, "Address llmfit uses to find installed vLLM models (default http://localhost:8000). Enter host:port or http(s)://host:port.")]
    [InlineData(EngineOptionMetadata.VllmPortHelp, "Local port for vLLM benchmarks without a server address (default 8000). For a different address, choose vllm under Server in Benchmark and enter its address.")]
    [InlineData(EngineOptionMetadata.LlamaCppPathHelp, "Folder with llama-cli.exe and llama-server.exe. llmfit uses it instead of LLAMA_CPP_PATH. Clear it if you move or delete the folder.")]
    [InlineData(EngineOptionMetadata.CustomModelsHelp, @"Extra model catalogue JSON file loaded by llmfit. Default: %APPDATA%\llmfit\custom_models.json.")]
    [InlineData(EngineOptionMetadata.LlamaServerPortHelp, "For benchmarks, llmfit uses this local port when no llama-server URL is set (default 8080). For the hardware check, it uses this port only when it finds neither llama-cli nor llama-server.")]
    public void Settings_help_describes_the_engine_behaviour(string actual, string expected)
    {
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void What_if_profile_conflict_explains_the_rejected_combination()
    {
        var input = new WhatIfInput { Profile = "test-machine", CpuCores = 8 };
        Assert.Equal("llmfit does not take a chosen machine together with your own graphics memory, RAM or CPU cores.",
            Assert.Single(input.Conflicts()));
    }
}
