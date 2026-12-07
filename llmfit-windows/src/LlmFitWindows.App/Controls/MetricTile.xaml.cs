using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Controls;

/// <summary>One number with its label, unit and an optional note. The page formats <see cref="Value"/> exactly as llmfit
/// printed it (units and rounding are llmfit's; a missing value is "-"). The tile never works a number out.</summary>
public sealed partial class MetricTile : UserControl
{
    public static readonly DependencyProperty LabelProperty = Reg(nameof(Label), "");
    public static readonly DependencyProperty ValueProperty = Reg(nameof(Value), "-");
    public static readonly DependencyProperty UnitProperty = Reg(nameof(Unit), "");
    public static readonly DependencyProperty NoteProperty = Reg(nameof(Note), "");

    private static DependencyProperty Reg(string name, string def) => DependencyProperty.Register(
        name, typeof(string), typeof(MetricTile), new PropertyMetadata(def, (d, _) => ((MetricTile)d).Update()));

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public string Note { get => (string)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }

    public MetricTile()
    {
        InitializeComponent();
        Update();
    }

    private void Update()
    {
        LabelText.Text = Label ?? "";
        ValueText.Text = string.IsNullOrEmpty(Value) ? "-" : Value;
        UnitText.Text = Unit ?? "";
        NoteText.Text = Note ?? "";
        NoteText.Visibility = string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, $"{Label}: {ValueText.Text} {Unit}".Trim());
    }
}
