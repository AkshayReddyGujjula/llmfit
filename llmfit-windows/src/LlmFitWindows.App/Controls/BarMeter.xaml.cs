using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Controls;

/// <summary>A bar from 0 to <see cref="Maximum"/>, filled to <see cref="Value"/>, with a label and the value text the
/// page formats (<see cref="ValueText"/>, for example "3.4 of 10.5 GB").</summary>
public sealed partial class BarMeter : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(BarMeter), new PropertyMetadata(0.0, (d, _) => ((BarMeter)d).Update()));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(BarMeter), new PropertyMetadata(100.0, (d, _) => ((BarMeter)d).Update()));
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(BarMeter), new PropertyMetadata("", (d, _) => ((BarMeter)d).Update()));
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(BarMeter), new PropertyMetadata("", (d, _) => ((BarMeter)d).Update()));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }

    public BarMeter()
    {
        InitializeComponent();
        TrackGrid.SizeChanged += (_, _) => Update();
        Update();
    }

    private void Update()
    {
        LabelText.Text = Label ?? "";
        ValueLabel.Text = ValueText ?? "";
        var fraction = Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) : 0;
        FillBar.Width = TrackGrid.ActualWidth * fraction;
        AutomationProperties.SetName(this, $"{Label} {ValueText}".Trim());
    }

}
