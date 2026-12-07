namespace LlmFitWindows.App.Pages;

/// <summary>The Plan page. Stub from the shell.</summary>
public sealed partial class PlanPage : AppPageBase
{
    public PlanPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
