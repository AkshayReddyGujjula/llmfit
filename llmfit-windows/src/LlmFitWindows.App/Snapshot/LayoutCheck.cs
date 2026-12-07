using LlmFitWindows.App.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LlmFitWindows.App.Snapshots;

/// <summary>The snapshot's layout checks. Every finding is an error, so the walk fails on it:
/// <list type="bullet">
/// <item>off-centre: the page column's left and right gaps (inside the frame right of the menu) differ by more than 2 px;</item>
/// <item>overflow: an element inside the column sticks out past its left or right edge (content of an inner
/// horizontal scroll area is skipped, it scrolls on purpose);</item>
/// <item>clipped text: a TextBlock in the page, the title bar or the open menu's header is trimmed, or drawn smaller than it needs;</item>
/// <item>overlap: two pieces of text or two controls in the page are drawn over each other (by more than 1 px each
/// way). Text inside a control counts as part of that control.</item>
/// </list>
/// Elements that are collapsed, fully transparent or of zero size are skipped.</summary>
internal static class LayoutCheck
{
    private const double Tolerance = 1.0;
    public const double CentreTolerance = 2.0;

    public static void Run(MainWindow window, AppPageBase page, List<string> errors, Action<string> log)
    {
        var frame = window.Frame;
        var column = page.LayoutColumn;
        if (column is null || column.ActualWidth <= 0)
        {
            errors.Add("layout: no page column to measure (wrap the page in PageScrollViewerStyle or override LayoutColumn)");
        }
        else
        {
            var at = column.TransformToVisual(frame).TransformPoint(new Point(0, 0));
            var left = at.X;
            var right = frame.ActualWidth - at.X - column.ActualWidth;
            log($"layout: frame {frame.ActualWidth:0.#} wide, column {column.ActualWidth:0.#} wide, left gap {left:0.#}, " +
                $"right gap {right:0.#} (difference {Math.Abs(left - right):0.#}), top {at.Y:0.#}");
            if (Math.Abs(left - right) > CentreTolerance)
                errors.Add($"off-centre: left gap {left:0.#}, right gap {right:0.#} (difference {Math.Abs(left - right):0.#} px)");
            if (left < -Tolerance || right < -Tolerance)
                errors.Add($"off-centre: the column is wider than the frame (left {left:0.#}, right {right:0.#})");
            Overflow(column, errors, log);
        }

        var texts = new List<(TextBlock T, Rect R)>();
        var controls = new List<(Control C, Rect R)>();
        Collect(frame, frame, insideControl: false, texts, controls);

        var clipped = new List<string>();
        foreach (var (t, _) in texts) if (IsClipped(t) is { } why) clipped.Add($"'{Short(t.Text)}' {why}");
        if (IsClipped(window.TitleTextBlock) is { } titleWhy) clipped.Add($"title bar '{Short(window.TitleTextBlock.Text)}' {titleWhy}");
        if (!window.IsMenuCollapsed && IsClipped(window.MenuProductNameBlock) is { } menuWhy)
            clipped.Add($"menu header '{Short(window.MenuProductNameBlock.Text)}' {menuWhy}");
        log(clipped.Count == 0 ? $"clipped text: none ({texts.Count} text blocks)" : $"clipped text: {clipped.Count}");
        foreach (var c in clipped.Take(6)) errors.Add("clipped text: " + c);

        var items = texts.Select(x => (Name: $"text '{Short(x.T.Text)}'", x.R))
            .Concat(controls.Select(x => (Name: $"{x.C.GetType().Name} {Label(x.C)}", x.R))).ToList();
        var overlaps = new List<string>();
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
            {
                var a = items[i].R; var b = items[j].R;
                var w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
                var h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
                if (w > Tolerance && h > Tolerance) overlaps.Add($"{items[i].Name} and {items[j].Name}");
            }
        log(overlaps.Count == 0 ? $"overlap: none ({items.Count} items)" : $"overlap: {overlaps.Count}");
        foreach (var o in overlaps.Take(6)) errors.Add("overlap: " + o);
    }

    /// <summary>Visible text blocks and controls under <paramref name="root"/>, with their bounds in the frame. Text inside
    /// a control (a button's caption) belongs to the control and is not listed on its own; nor are a control's inner
    /// controls. A FontIcon's glyph is not text.</summary>
    private static void Collect(DependencyObject node, FrameworkElement frame, bool insideControl,
        List<(TextBlock, Rect)> texts, List<(Control, Rect)> controls)
    {
        var n = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(node, i);
            if (c is UIElement { Visibility: not Visibility.Visible } || c is UIElement { Opacity: <= 0 }) continue;
            if (c is FontIcon or IconElement) continue;
            var inside = insideControl;
            if (c is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                if (!insideControl && c is TextBlock t && t.Text.Length > 0)
                    texts.Add((t, Bounds(fe, frame)));
                else if (!insideControl && c is Control ctl && IsInteractive(ctl))
                {
                    controls.Add((ctl, Bounds(fe, frame)));
                    inside = true;
                }
            }
            Collect(c, frame, inside, texts, controls);
        }
    }

    private static bool IsInteractive(Control c) =>
        c is ButtonBase or ToggleSwitch or TextBox or PasswordBox or AutoSuggestBox or ComboBox or Slider
            or NumberBox or RatingControl;

    private static Rect Bounds(FrameworkElement e, FrameworkElement frame) =>
        e.TransformToVisual(frame).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    /// <summary>Why the text is cut short, or null when all of it shows.</summary>
    private static string? IsClipped(TextBlock t)
    {
        if (t.Visibility != Visibility.Visible || t.ActualWidth <= 0 || t.Text.Length == 0) return null;
        if (t.IsTextTrimmed) return "is trimmed";
        // Measured wider or taller than it was drawn (a parent arranged it smaller than it needs).
        var desiredW = t.DesiredSize.Width - t.Margin.Left - t.Margin.Right;
        var desiredH = t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom;
        if (desiredW - t.ActualWidth > Tolerance) return $"is drawn {t.ActualWidth:0} px wide but needs {desiredW:0}";
        if (desiredH - t.ActualHeight > Tolerance) return $"is drawn {t.ActualHeight:0} px tall but needs {desiredH:0}";
        return null;
    }

    private static void Overflow(FrameworkElement column, List<string> errors, Action<string> log)
    {
        var hits = new List<string>();
        var colW = column.ActualWidth;
        void Walk(DependencyObject d)
        {
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is FrameworkElement fe)
                {
                    if (fe.Visibility != Visibility.Visible || fe.ActualWidth <= 0) continue;
                    var p = fe.TransformToVisual(column).TransformPoint(new Point(0, 0));
                    if (p.X < -Tolerance || p.X + fe.ActualWidth > colW + Tolerance)
                        hits.Add($"{fe.GetType().Name}{(string.IsNullOrEmpty(fe.Name) ? "" : " " + fe.Name)} x {p.X:0}..{p.X + fe.ActualWidth:0}");
                    if (fe is ScrollViewer sv && sv.HorizontalScrollMode != ScrollMode.Disabled &&
                        sv.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled) continue;
                }
                Walk(c);
            }
        }
        Walk(column);
        log(hits.Count == 0 ? $"overflow: none (column {colW:0.#} wide)" : $"overflow: {hits.Count}");
        foreach (var h in hits.Take(6)) errors.Add($"overflow: past the column edge ({colW:0.#} wide): {h}");
    }

    private static string Label(Control c)
    {
        var name = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c);
        if (!string.IsNullOrEmpty(name)) return $"'{Short(name)}'";
        var id = Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(c);
        return string.IsNullOrEmpty(id) ? (string.IsNullOrEmpty(c.Name) ? "" : c.Name) : id;
    }

    private static string Short(string s) => s.Length <= 40 ? s : s[..37] + "...";
}
