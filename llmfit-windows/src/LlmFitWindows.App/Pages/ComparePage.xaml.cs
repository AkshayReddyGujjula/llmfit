namespace LlmFitWindows.App.Pages;

/// <summary>The Compare page. Stub from the shell.</summary>
public sealed partial class ComparePage : AppPageBase
{
    public ComparePage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
