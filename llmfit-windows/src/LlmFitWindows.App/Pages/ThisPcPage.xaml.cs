namespace LlmFitWindows.App.Pages;

/// <summary>The This PC page. Stub from the shell.</summary>
public sealed partial class ThisPcPage : AppPageBase
{
    public ThisPcPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
