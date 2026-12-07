using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Controls;

/// <summary>Empty, loading-failed or nothing-fits block: <see cref="Glyph"/>, <see cref="Title"/>, <see cref="Body"/>
/// and an optional button (<see cref="ActionText"/> + <see cref="ActionClicked"/>). The button only shows when
/// ActionText is set, so there is never a dead button. Set <see cref="ActionAutomationId"/> to
/// <c>&lt;Page&gt;_&lt;Control&gt;</c>, for example "Models_ClearFilters".</summary>
public sealed partial class EmptyState : UserControl
{
    public static readonly DependencyProperty GlyphProperty = Reg(nameof(Glyph), "");
    public static readonly DependencyProperty TitleProperty = Reg(nameof(Title), "");
    public static readonly DependencyProperty BodyProperty = Reg(nameof(Body), "");
    public static readonly DependencyProperty ActionTextProperty = Reg(nameof(ActionText), "");
    public static readonly DependencyProperty ActionAutomationIdProperty = Reg(nameof(ActionAutomationId), "");
    public static readonly DependencyProperty ActionToolTipProperty = Reg(nameof(ActionToolTip), "");

    private static DependencyProperty Reg(string name, string def) => DependencyProperty.Register(
        name, typeof(string), typeof(EmptyState), new PropertyMetadata(def, (d, _) => ((EmptyState)d).Update()));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Body { get => (string)GetValue(BodyProperty); set => SetValue(BodyProperty, value); }
    public string ActionText { get => (string)GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public string ActionAutomationId { get => (string)GetValue(ActionAutomationIdProperty); set => SetValue(ActionAutomationIdProperty, value); }
    /// <summary>The button's tooltip; when empty the button's own text is used, so the action always has one.</summary>
    public string ActionToolTip { get => (string)GetValue(ActionToolTipProperty); set => SetValue(ActionToolTipProperty, value); }

    public event EventHandler? ActionClicked;

    public EmptyState()
    {
        InitializeComponent();
        Update();
    }

    private void Update()
    {
        StateIcon.Glyph = Glyph ?? "";
        TitleText.Text = Title ?? "";
        BodyText.Text = Body ?? "";
        BodyText.Visibility = string.IsNullOrEmpty(Body) ? Visibility.Collapsed : Visibility.Visible;
        ActionButton.Content = ActionText;
        ActionButton.Visibility = string.IsNullOrEmpty(ActionText) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(ActionButton, ActionText ?? "");
        ToolTipService.SetToolTip(ActionButton, string.IsNullOrEmpty(ActionText) ? null
            : string.IsNullOrEmpty(ActionToolTip) ? ActionText : ActionToolTip);
        if (!string.IsNullOrEmpty(ActionAutomationId)) AutomationProperties.SetAutomationId(ActionButton, ActionAutomationId);
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e) => ActionClicked?.Invoke(this, EventArgs.Empty);
}
