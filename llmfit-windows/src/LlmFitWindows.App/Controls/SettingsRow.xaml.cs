using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Controls;

/// <summary>One row on the Settings page (and similar label and control rows): <see cref="Glyph"/>, <see cref="Header"/>,
/// <see cref="Description"/>, and <see cref="Action"/> (a ToggleSwitch, Button, TextBox... with its own
/// AutomationId <c>Settings_&lt;Control&gt;</c>).</summary>
public sealed partial class SettingsRow : UserControl
{
    public static readonly DependencyProperty HeaderProperty = Reg(nameof(Header));
    public static readonly DependencyProperty DescriptionProperty = Reg(nameof(Description));
    public static readonly DependencyProperty GlyphProperty = Reg(nameof(Glyph));
    public static readonly DependencyProperty ActionProperty = DependencyProperty.Register(
        nameof(Action), typeof(object), typeof(SettingsRow), new PropertyMetadata(null, (d, _) => ((SettingsRow)d).Update()));

    private static DependencyProperty Reg(string name) => DependencyProperty.Register(
        name, typeof(string), typeof(SettingsRow), new PropertyMetadata("", (d, _) => ((SettingsRow)d).Update()));

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public object? Action { get => GetValue(ActionProperty); set => SetValue(ActionProperty, value); }

    public SettingsRow()
    {
        InitializeComponent();
        Update();
    }

    private void Update()
    {
        HeaderText.Text = Header ?? "";
        DescriptionText.Text = Description ?? "";
        DescriptionText.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        RowIcon.Glyph = Glyph ?? "";
        RowIcon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        ActionPresenter.Content = Action;
        AutomationProperties.SetName(this, Header ?? "");
    }
}
