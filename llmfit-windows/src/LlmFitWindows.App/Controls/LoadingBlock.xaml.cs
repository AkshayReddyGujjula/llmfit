using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App.Controls;

/// <summary>A loading state: a 20 px ProgressRing and <see cref="Text"/> (what is happening, e.g. "Reading this PC…"),
/// or, with <see cref="ShowSkeleton"/>, three static skeleton bars (full, 80%, 60% wide) where content will appear.
/// Screen readers hear <see cref="Text"/> either way. The ring spins only while the block is loaded and
/// <see cref="Motion.Enabled"/>; otherwise a still clock icon stands in its place.</summary>
public sealed partial class LoadingBlock : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(LoadingBlock), new PropertyMetadata("", (d, _) => ((LoadingBlock)d).Update()));
    public static readonly DependencyProperty ShowSkeletonProperty = DependencyProperty.Register(
        nameof(ShowSkeleton), typeof(bool), typeof(LoadingBlock), new PropertyMetadata(false, (d, _) => ((LoadingBlock)d).Update()));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool ShowSkeleton { get => (bool)GetValue(ShowSkeletonProperty); set => SetValue(ShowSkeletonProperty, value); }

    private bool _loaded;

    public LoadingBlock()
    {
        InitializeComponent();
        SkeletonPanel.SizeChanged += (_, e) =>
        {
            Skeleton2.Width = e.NewSize.Width * 0.8;
            Skeleton3.Width = e.NewSize.Width * 0.6;
        };
        Loaded += (_, _) => { _loaded = true; Update(); };
        Unloaded += (_, _) => { _loaded = false; Ring.IsActive = false; };
        Update();
    }

    private void Update()
    {
        RingText.Text = Text ?? "";
        RingPanel.Visibility = ShowSkeleton ? Visibility.Collapsed : Visibility.Visible;
        var spin = !ShowSkeleton && Motion.Enabled;
        Ring.IsActive = spin && _loaded;
        Ring.Visibility = spin ? Visibility.Visible : Visibility.Collapsed;
        StillCue.Visibility = !ShowSkeleton && !spin ? Visibility.Visible : Visibility.Collapsed;
        SkeletonPanel.Visibility = ShowSkeleton ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, Text ?? "");
        AutomationProperties.SetLiveSetting(this, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
    }
}
