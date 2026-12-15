using LlmFitWindows.App.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace LlmFitWindows.App.Snapshots;

/// <summary>The snapshot's layout checks. Every finding is an error, so the walk fails on it:
/// <list type="bullet">
/// <item>off-centre: the page column's left and right gaps (inside the frame right of the menu) differ by more than 2 px;</item>
/// <item>overflow: an element inside the column sticks out past any of its edges (content of an inner horizontal
/// scroll area is skipped, it scrolls on purpose);</item>
/// <item>clipped text: text in the page, inside a control (a button or toggle caption, a combo box's selection, a
/// header), in the title bar, in the open menu's header or in the open menu's items is trimmed, or needs more room
/// than it was drawn in (measured at its natural size, Inlines and Runs included);</item>
/// <item>cut by a parent: a text, control or picture in the page reaches past a parent element in either direction, so
/// part of it is cut off (stops at scroll areas, which scroll on purpose);</item>
/// <item>overlap: two pieces of text or two controls in the page are drawn over each other, or a picture, shape or
/// filled border is drawn on top of text or a control (by more than 1 px each way). Text inside a control counts as
/// part of that control; a background drawn before the text it sits under is not an overlap.</item>
/// </list>
/// Elements that are collapsed, fully transparent or of zero size are skipped.</summary>
internal static class LayoutCheck
{
    private const double Tolerance = 1.0;
    public const double CentreTolerance = 2.0;
    private const int MaxReported = 6;


    private enum Kind { Text, Control, Visual }

    private sealed record Item(FrameworkElement E, Rect R, Kind Kind, int Order, string Name);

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

        var items = new List<Item>();
        var captions = new List<TextBlock>();
        var order = 0;
        Collect(frame, frame, insideControl: false, items, captions, ref order);

        // Clipped text: the page, the captions inside controls, the title bar, the menu header and the open menu.
        var clipped = new List<string>();
        foreach (var t in items.Where(i => i.Kind == Kind.Text).Select(i => (TextBlock)i.E))
            if (IsClipped(t) is { } why) clipped.Add($"'{Short(TextOf(t))}' {why}");
        foreach (var t in captions)
        {
            // A caption is often drawn at its full width and cut by its own control's edge, so check both. Only the sides
            // count: a control's template often makes its text box taller than its own grid without cutting anything.
            if ((IsClipped(t) ?? CutByParent(t, Bounds(t, frame), frame, stopAt: null, sidesOnly: true)) is { } why)
                clipped.Add($"caption '{Short(TextOf(t))}' in {OwnerName(t)} {why}");
        }
        foreach (var t in new[] { window.TitleTextBlock, window.TitleNoticeBlock })
            if (IsClipped(t) is { } titleWhy) clipped.Add($"title bar '{Short(t.Text)}' {titleWhy}");
        var menuTexts = 0;
        if (!window.IsMenuCollapsed)
        {
            if (IsClipped(window.MenuProductNameBlock) is { } menuWhy)
                clipped.Add($"menu header '{Short(window.MenuProductNameBlock.Text)}' {menuWhy}");
            foreach (var t in MenuItemTexts(window.Menu, frame))
            {
                menuTexts++;
                if ((IsClipped(t) ?? CutByParent(t, Bounds(t, window.Menu), window.Menu, stopAt: window.Menu, sidesOnly: true)) is { } why)
                    clipped.Add($"menu item '{Short(TextOf(t))}' {why}");
            }
        }
        log(clipped.Count == 0
            ? $"clipped text: none ({items.Count(i => i.Kind == Kind.Text)} text blocks, {captions.Count} captions, {menuTexts} menu labels)"
            : $"clipped text: {clipped.Count}");
        foreach (var c in clipped.Take(MaxReported)) errors.Add("clipped text: " + c);

        // Cut by a parent, in either direction.
        var cut = new List<string>();
        foreach (var item in items)
            if (CutByParent(item.E, item.R, frame, stopAt: null) is { } why) cut.Add($"{item.Name} {why}");
        log(cut.Count == 0 ? $"cut by a parent: none ({items.Count} items)" : $"cut by a parent: {cut.Count}");
        foreach (var c in cut.Take(MaxReported)) errors.Add("cut off: " + c);

        // Overlap.
        var overlaps = new List<string>();
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
            {
                var a = items[i]; var b = items[j];
                if (!Overlaps(a.R, b.R)) continue;
                if (a.Kind == Kind.Visual && b.Kind == Kind.Visual) continue;
                if (a.Kind == Kind.Visual || b.Kind == Kind.Visual)
                {
                    // A picture, shape or filled border counts only when drawn after (on top of) the text or control,
                    // and is not the box the text sits in.
                    var (visual, other) = a.Kind == Kind.Visual ? (a, b) : (b, a);
                    if (visual.Order < other.Order || IsAncestor(visual.E, other.E) || IsAncestor(other.E, visual.E)) continue;
                    overlaps.Add($"{visual.Name} is drawn over {other.Name}");
                    continue;
                }
                if (IsAncestor(a.E, b.E) || IsAncestor(b.E, a.E)) continue;
                overlaps.Add($"{a.Name} and {b.Name}");
            }
        log(overlaps.Count == 0 ? $"overlap: none ({items.Count} items)" : $"overlap: {overlaps.Count}");
        foreach (var o in overlaps.Take(MaxReported)) errors.Add("overlap: " + o);
    }

    /// <summary>Visible text blocks, controls and pictures under <paramref name="root"/>, with their bounds in the frame
    /// and their drawing order. Text inside a control (a button's caption) belongs to the control: it goes to
    /// <paramref name="captions"/> for the clipping check only. A control's inner controls are not listed. A FontIcon's
    /// glyph is not text.</summary>
    private static void Collect(DependencyObject node, FrameworkElement frame, bool insideControl,
        List<Item> items, List<TextBlock> captions, ref int order)
    {
        var n = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(node, i);
            if (c is UIElement { Visibility: not Visibility.Visible } || c is UIElement { Opacity: <= 0 }) continue;
            if (c is FontIcon or IconElement) continue;
            // A scroll bar's track, thumb and arrows are drawn over the content on purpose (overlay scroll bars).
            if (c is ScrollBar) continue;
            var inside = insideControl;
            if (c is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                order++;
                if (c is TextBlock t && TextOf(t).Length > 0)
                {
                    if (insideControl) captions.Add(t);
                    else items.Add(new Item(fe, Bounds(fe, frame), Kind.Text, order, $"text '{Short(TextOf(t))}'"));
                }
                else if (!insideControl && c is Control ctl && IsInteractive(ctl))
                {
                    items.Add(new Item(fe, Bounds(fe, frame), Kind.Control, order, $"{ctl.GetType().Name} {Label(ctl)}"));
                    inside = true;
                }
                else if (!insideControl && IsVisual(fe))
                {
                    items.Add(new Item(fe, Bounds(fe, frame), Kind.Visual, order,
                        $"{fe.GetType().Name}{(string.IsNullOrEmpty(fe.Name) ? "" : " " + fe.Name)}"));
                }
            }
            Collect(c, frame, inside, items, captions, ref order);
        }
    }

    private static bool IsInteractive(Control c) =>
        c is ButtonBase or ToggleSwitch or TextBox or PasswordBox or AutoSuggestBox or ComboBox or Slider
            or NumberBox or RatingControl;

    /// <summary>Something drawn that can hide text: a picture, a filled shape, or a border with a visible background.</summary>
    private static bool IsVisual(FrameworkElement e) => e switch
    {
        Image => true,
        Shape s => IsVisible(s.Fill),
        Border b => IsVisible(b.Background),
        _ => false,
    };

    private static bool IsVisible(Brush? b) => b switch
    {
        null => false,
        SolidColorBrush s => s.Color.A > 0 && s.Opacity > 0,
        _ => b.Opacity > 0,
    };

    private static Rect Bounds(FrameworkElement e, FrameworkElement frame) =>
        e.TransformToVisual(frame).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private static bool Overlaps(Rect a, Rect b)
    {
        var w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        var h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        return w > Tolerance && h > Tolerance;
    }

    private static bool IsAncestor(DependencyObject ancestor, DependencyObject node)
    {
        for (var p = VisualTreeHelper.GetParent(node); p is not null; p = VisualTreeHelper.GetParent(p))
            if (ReferenceEquals(p, ancestor)) return true;
        return false;
    }

    /// <summary>Why <paramref name="element"/> (bounds <paramref name="r0"/> in <paramref name="reference"/>) is partly
    /// cut off by a parent, or null. Walks up to the nearest scroll area (whose content scrolls on purpose), the frame
    /// or <paramref name="stopAt"/>. Canvases and zero-size parents do not clip by layout. With
    /// <paramref name="sidesOnly"/> only the left and right edges count.</summary>
    private static string? CutByParent(FrameworkElement element, Rect r0, FrameworkElement reference, FrameworkElement? stopAt,
        bool sidesOnly = false)
    {
        for (var p = VisualTreeHelper.GetParent(element); p is not null && !ReferenceEquals(p, reference) && !ReferenceEquals(p, stopAt); p = VisualTreeHelper.GetParent(p))
        {
            if (p is ScrollViewer or ScrollContentPresenter or ScrollPresenter or Popup) return null;
            if (p is not FrameworkElement pe || pe is Canvas || pe.ActualWidth <= 0 || pe.ActualHeight <= 0) continue;
            if (pe.Clip is RectangleGeometry clipGeo)
            {
                var cr = pe.TransformToVisual(reference).TransformBounds(clipGeo.Rect);
                var cLeft = cr.X - r0.X;
                var cRight = r0.X + r0.Width - (cr.X + cr.Width);
                var cTop = cr.Y - r0.Y;
                var cBottom = r0.Y + r0.Height - (cr.Y + cr.Height);
                if (cLeft > Tolerance || cRight > Tolerance || cTop > Tolerance || cBottom > Tolerance)
                {
                    var sides = new List<string>();
                    if (cTop > Tolerance) sides.Add($"{cTop:0} px above");
                    if (cBottom > Tolerance) sides.Add($"{cBottom:0} px below");
                    if (cLeft > Tolerance) sides.Add($"{cLeft:0} px left of");
                    if (cRight > Tolerance) sides.Add($"{cRight:0} px right of");
                    return $"is clipped {string.Join(", ", sides)} {pe.GetType().Name}{(string.IsNullOrEmpty(pe.Name) ? "" : " " + pe.Name)}'s clip";
                }
            }
            var r = Bounds(pe, reference);
            var outLeft = r.X - r0.X;
            var outRight = r0.X + r0.Width - (r.X + r.Width);
            var outTop = sidesOnly ? 0 : r.Y - r0.Y;
            var outBottom = sidesOnly ? 0 : r0.Y + r0.Height - (r.Y + r.Height);
            if (outLeft > Tolerance || outRight > Tolerance || outTop > Tolerance || outBottom > Tolerance)
            {
                var sides = new List<string>();
                if (outTop > Tolerance) sides.Add($"{outTop:0} px above");
                if (outBottom > Tolerance) sides.Add($"{outBottom:0} px below");
                if (outLeft > Tolerance) sides.Add($"{outLeft:0} px left of");
                if (outRight > Tolerance) sides.Add($"{outRight:0} px right of");
                return $"reaches {string.Join(", ", sides)} its parent {pe.GetType().Name}{(string.IsNullOrEmpty(pe.Name) ? "" : " " + pe.Name)}";
            }
        }
        return null;
    }

    /// <summary>The text of a TextBlock: <see cref="TextBlock.Text"/>, or its Runs when the text is set through Inlines.</summary>
    internal static string TextOf(TextBlock t)
    {
        if (!string.IsNullOrEmpty(t.Text)) return t.Text;
        var sb = new System.Text.StringBuilder();
        void Add(InlineCollection inlines)
        {
            foreach (var i in inlines)
            {
                if (i is Run r) sb.Append(r.Text);
                else if (i is LineBreak) sb.Append('\n');
                else if (i is Span s) Add(s.Inlines);
            }
        }
        Add(t.Inlines);
        return sb.ToString();
    }

    /// <summary>Why the text is cut short, or null when all of it shows: trimmed, bigger than its own box (Width,
    /// MaxWidth, Height, MaxHeight or layout slot), or bigger at its natural size (a copy measured with no width limit, or at its drawn width when it wraps) than the
    /// room it has. The natural size catches text that a parent cut silently (no trimming set).</summary>
    private static string? IsClipped(TextBlock t)
    {
        var text = TextOf(t);
        if (t.Visibility != Visibility.Visible || t.ActualWidth <= 0 || text.Length == 0) return null;
        if (t.IsTextTrimmed) return "is trimmed";
        // WinUI reports the text's full size as ActualWidth even when the block's own Width, MaxWidth or layout slot is
        // smaller, and cuts the text to that box when it draws.
        var limitW = Math.Min(double.IsNaN(t.Width) ? double.PositiveInfinity : t.Width, t.MaxWidth);
        var limitH = Math.Min(double.IsNaN(t.Height) ? double.PositiveInfinity : t.Height, t.MaxHeight);
        var slot = LayoutInformation.GetLayoutSlot(t);
        if (slot.Width > 0) limitW = Math.Min(limitW, slot.Width - t.Margin.Left - t.Margin.Right);
        if (slot.Height > 0) limitH = Math.Min(limitH, slot.Height - t.Margin.Top - t.Margin.Bottom);
        if (t.ActualWidth - limitW > Tolerance) return $"is cut: the text is {t.ActualWidth:0} px wide, its box {limitW:0}";
        if (t.ActualHeight - limitH > Tolerance) return $"is cut: the text is {t.ActualHeight:0} px tall, its box {limitH:0}";
        // DesiredSize is not used: a recycled list row keeps the size it was last measured at (often twice the height
        // at a narrower width), so the live measure below decides. Wrapping text is measured at its drawn width plus 1 px: layout rounding (at 175 % a 78.86 px word is drawn
        // 78.8 px wide) must not wrap one more line.
        var natural = Natural(t, t.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : t.ActualWidth + Tolerance);
        if (t.TextWrapping == TextWrapping.NoWrap && natural.Width - t.ActualWidth > Tolerance)
            return $"is cut: drawn {t.ActualWidth:0} px wide, the text needs {natural.Width:0}";
        if (natural.Height - t.ActualHeight > Tolerance)
            return $"is cut: drawn {t.ActualHeight:0} px tall, the text needs {natural.Height:0}";
        return null;
    }

    /// <summary>The size <paramref name="t"/> itself needs at <paramref name="width"/> with nothing limiting it: its
    /// Width, MaxWidth, Height, MaxHeight and MaxLines are lifted for one measure and put back at once (the snapshot lays
    /// the page out again before its picture). The live element is measured, not a copy, so its fonts, Runs and text
    /// scale are exactly the ones drawn.</summary>
    private static Size Natural(TextBlock t, double width)
    {
        var (w, maxW, h, maxH, lines) = (t.Width, t.MaxWidth, t.Height, t.MaxHeight, t.MaxLines);
        try
        {
            t.Width = double.NaN; t.MaxWidth = double.PositiveInfinity;
            t.Height = double.NaN; t.MaxHeight = double.PositiveInfinity;
            t.MaxLines = 0;
            t.Measure(new Size(width + t.Margin.Left + t.Margin.Right, double.PositiveInfinity));
            var d = t.DesiredSize;
            return new Size(Math.Max(0, d.Width - t.Margin.Left - t.Margin.Right), Math.Max(0, d.Height - t.Margin.Top - t.Margin.Bottom));
        }
        finally
        {
            t.Width = w; t.MaxWidth = maxW; t.Height = h; t.MaxHeight = maxH; t.MaxLines = lines;
            t.InvalidateMeasure();
        }
    }

    /// <summary>The text of the open menu's items (not the page, not the pane header).</summary>
    private static IEnumerable<TextBlock> MenuItemTexts(NavigationView menu, FrameworkElement frame)
    {
        var found = new List<TextBlock>();
        void Walk(DependencyObject d, bool inItem)
        {
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (ReferenceEquals(c, frame)) continue;
                if (c is UIElement { Visibility: not Visibility.Visible } || c is UIElement { Opacity: <= 0 }) continue;
                var item = inItem || c is NavigationViewItem;
                if (item && c is TextBlock t && t.ActualWidth > 0 && TextOf(t).Length > 0) found.Add(t);
                Walk(c, item);
            }
        }
        Walk(menu, false);
        return found;
    }

    private static void Overflow(FrameworkElement column, List<string> errors, Action<string> log)
    {
        var hits = new List<string>();
        var colW = column.ActualWidth;
        var colH = column.ActualHeight;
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
                    else if (p.Y < -Tolerance || p.Y + fe.ActualHeight > colH + Tolerance)
                        hits.Add($"{fe.GetType().Name}{(string.IsNullOrEmpty(fe.Name) ? "" : " " + fe.Name)} y {p.Y:0}..{p.Y + fe.ActualHeight:0} (column {colH:0} tall)");
                    if (fe is ScrollViewer) continue; // its content scrolls on purpose (an inner scroll area)
                }
                Walk(c);
            }
        }
        Walk(column);
        log(hits.Count == 0 ? $"overflow: none (column {colW:0.#} wide)" : $"overflow: {hits.Count}");
        foreach (var h in hits.Take(MaxReported)) errors.Add($"overflow: past the column edge ({colW:0.#} x {colH:0.#}): {h}");
    }

    private static string OwnerName(DependencyObject t)
    {
        for (var p = VisualTreeHelper.GetParent(t); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is Control c && IsInteractive(c)) return $"{c.GetType().Name} {Label(c)}".TrimEnd();
        return "a control";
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
