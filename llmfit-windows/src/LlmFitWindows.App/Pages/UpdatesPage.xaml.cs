namespace LlmFitWindows.App.Pages;

/// <summary>The Updates page. Stub from the shell.</summary>
public sealed partial class UpdatesPage : AppPageBase
{
    public UpdatesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
