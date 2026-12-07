namespace LlmFitWindows.App.Pages;

/// <summary>The Settings page. Stub from the shell.</summary>
public sealed partial class SettingsPage : AppPageBase
{
    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }
}
