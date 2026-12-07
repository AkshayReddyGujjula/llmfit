namespace LlmFitWindows.App.Pages;

/// <summary>The Models page. Stub from the shell.</summary>
public sealed partial class ModelsPage : AppPageBase
{
    public ModelsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
