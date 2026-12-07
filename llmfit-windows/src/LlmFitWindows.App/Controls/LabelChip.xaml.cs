using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Controls;

/// <summary>A small neutral label ("Installed", "MoE", ...). <see cref="Reason"/> is the
/// tooltip; the detail page shows the reason as text too.</summary>
public sealed partial class LabelChip : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(LabelChip), new PropertyMetadata("", (d, _) => ((LabelChip)d).Update()));
    public static readonly DependencyProperty ReasonProperty = DependencyProperty.Register(
        nameof(Reason), typeof(string), typeof(LabelChip), new PropertyMetadata(null, (d, _) => ((LabelChip)d).Update()));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Reason { get => (string?)GetValue(ReasonProperty); set => SetValue(ReasonProperty, value); }

    public LabelChip()
    {
        InitializeComponent();
        Update();
    }

    private void Update()
    {
        ChipText.Text = Text ?? "";
        ToolTipService.SetToolTip(Chip, string.IsNullOrEmpty(Reason) ? null : Reason);
        AutomationProperties.SetName(this, Text ?? "");
        AutomationProperties.SetHelpText(this, Reason ?? "");
    }
}
