using Microsoft.UI.Xaml.Navigation;

namespace LlmFitWindows.App.Pages;

/// <summary>One model: llmfit info. Opened with <see cref="AppPageBase.OpenModel"/>; the model name is
/// <c>Route.Parameter</c>. Stub from the shell.</summary>
public sealed partial class ModelDetailPage : AppPageBase
{
    public ModelDetailPage()
    {
        InitializeComponent();
        Loaded += (_, _) => IsReady = true;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ModelNameText.Text = Route?.Parameter ?? "-";
    }
}
