namespace LlmFitWindows.App.Pages;

/// <summary>The About page. Stub from the shell.</summary>
public sealed partial class AboutPage : AppPageBase
{
    public AboutPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
