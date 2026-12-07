namespace LlmFitWindows.App.Pages;

/// <summary>The Get models page. Stub from the shell.</summary>
public sealed partial class GetModelsPage : AppPageBase
{
    public GetModelsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
