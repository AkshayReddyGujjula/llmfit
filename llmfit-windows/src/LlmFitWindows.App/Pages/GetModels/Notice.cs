using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Pages.GetModels;

/// <summary>How a <see cref="Notice"/> reads.</summary>
public enum NoticeKind { Info, Success, Warning, Error }

/// <summary>
/// A plain message bar (a bordered box) for the Get models and Benchmark pages: an icon, a bold title and a wrapped message, in the
/// theme's fill for its kind. Hidden (collapsed) until <see cref="Show"/>. Every text wraps, so nothing is cut at any
/// window size.
/// </summary>
public sealed partial class Notice : UserControl
{
    private readonly Border _box = new()
    {
        Padding = new Thickness(16, 12, 16, 12),
        CornerRadius = new CornerRadius(8),
        BorderThickness = new Thickness(1),
    };
    private readonly FontIcon _icon = new() { FontSize = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _title = new() { TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };

    public Notice()
    {
        Visibility = Visibility.Collapsed;
        IsTabStop = false;
        AutomationProperties.SetAccessibilityView(_icon, AccessibilityView.Raw);
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        _title.Style = (Style)Application.Current.Resources["AppBodySmallTextStyle"];
        _message.Style = (Style)Application.Current.Resources["AppBodySmallTextStyle"];
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(_title);
        text.Children.Add(_message);
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(_icon);
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        _box.Child = g;
        Content = _box;
    }

    public void Show(NoticeKind kind, string title, string? message)
    {
        var (fill, ink, glyph) = kind switch
        {
            NoticeKind.Success => ("PositiveFillBrush", "PositiveTextBrush", "\uE73E"),
            NoticeKind.Warning => ("CautionFillBrush", "CautionTextBrush", "\uE7BA"),
            NoticeKind.Error => ("CriticalFillBrush", "CriticalTextBrush", "\uEA39"),
            _ => ("SurfaceAltBrush", "AccentBrush", "\uE946"),
        };
        _box.Background = (Brush)Application.Current.Resources[fill];
        _box.BorderBrush = (Brush)Application.Current.Resources[ink];
        _icon.Glyph = glyph;
        _icon.Foreground = (Brush)Application.Current.Resources[ink];
        _title.Text = title;
        _message.Text = message ?? "";
        _message.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, string.IsNullOrEmpty(message) ? title : $"{title}. {message}");
        Visibility = Visibility.Visible;
    }

    public void Hide() => Visibility = Visibility.Collapsed;
}
