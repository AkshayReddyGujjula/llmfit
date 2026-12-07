namespace LlmFitWindows.App.Pages;

/// <summary>The Benchmark page. Stub from the shell.</summary>
public sealed partial class BenchmarkPage : AppPageBase
{
    public BenchmarkPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
