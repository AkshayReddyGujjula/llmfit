using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AppLauncher
{
    /// <summary>Colours from launcher.ini for the light or dark theme of Windows, or the system's own in a contrast theme.</summary>
    internal sealed class Theme
    {
        public bool Dark, Contrast;
        public Color Back, Text, Text2, Accent, Accent2, OnAccent, Track, Stroke, Button;

        public static Theme Current()
        {
            if (TestHooks.Get("THEME") is string t) return Make(t == "dark");
            if (SystemInformation.HighContrast)
                return new Theme
                {
                    Contrast = true, Back = SystemColors.Window, Text = SystemColors.WindowText, Text2 = SystemColors.WindowText,
                    Accent = SystemColors.Highlight, Accent2 = SystemColors.Highlight, OnAccent = SystemColors.HighlightText,
                    Track = SystemColors.Window, Stroke = SystemColors.WindowText, Button = SystemColors.Window,
                };
            var dark = false;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    dark = k?.GetValue("AppsUseLightTheme") is int light && light == 0;
            }
            catch (Exception e) when (e is System.Security.SecurityException || e is UnauthorizedAccessException) { }
            return Make(dark);
        }

        public static Theme Make(bool dark)
        {
            Color C(string name) => ColorTranslator.FromHtml(Config.Get((dark ? "dark." : "light.") + name));
            return new Theme
            {
                Dark = dark, Back = C("back"), Text = C("text"), Text2 = C("text2"), Accent = C("accent"), Accent2 = C("accent2"),
                OnAccent = C("onaccent"), Track = C("track"), Stroke = C("stroke"), Button = C("button"),
            };
        }
    }

    /// <summary>The fonts for one scale. Sizes are in pixels at 100%.</summary>
    internal sealed class Fonts : IDisposable
    {
        private readonly Dictionary<string, Font> _made = new Dictionary<string, Font>();
        private readonly double _scale;

        public Fonts(double scale) { _scale = scale; }

        public Font Regular(double px) => Make(px, px >= 20 ? "Segoe UI Variable Display" : "Segoe UI Variable Text", "Segoe UI");
        public Font Strong(double px) => Make(px, px >= 20 ? "Segoe UI Variable Display Semib" : "Segoe UI Variable Text Semibold", "Segoe UI Semibold");

        private Font Make(double px, string wanted, string fallback)
        {
            var key = wanted + px.ToString(CultureInfo.InvariantCulture);
            if (_made.TryGetValue(key, out var f)) return f;
            f = new Font(wanted, (float)(px * _scale), FontStyle.Regular, GraphicsUnit.Pixel);
            if (!string.Equals(f.Name, wanted, StringComparison.OrdinalIgnoreCase))
            {
                f.Dispose();
                f = new Font(fallback, (float)(px * _scale), FontStyle.Regular, GraphicsUnit.Pixel);
            }
            return _made[key] = f;
        }

        public void Dispose() { foreach (var f in _made.Values) f.Dispose(); _made.Clear(); }
    }

    /// <summary>What the window shows now. Filled from the running job, or by hand for the test pictures.</summary>
    internal sealed class View
    {
        public bool Full = true, FirstTime = true;
        public Step Step;
        public long Done, Total;
        public double Bar;          // 0 to 1
        public double Turn;         // 0 to 1, for the moving parts
        public Problem Problem;

        public string Status =>
            Problem != null ? Problem.Title
            : Step == Step.Ready ? Config.Text(Full ? "text.ready" : "text.opening")
            : Config.Text("text.step" + ((int)Step + 1));
    }

    /// <summary>Draws the window. One routine for the real window and for the test pictures, at any scale.</summary>
    internal static class Painter
    {
        public static readonly Size FullSize = new Size(520, 284), CompactSize = new Size(400, 112);
        private static Image _logo;

        private static Image Logo
        {
            get
            {
                if (_logo == null) using (var s = Config.Resource("logo.png")) _logo = s == null ? new Bitmap(1, 1) : new Bitmap(s);
                return _logo;
            }
        }

        public static void Paint(Graphics g, Size client, View v, Theme t, Fonts fonts, double scale, bool ownBorder)
        {
            int S(double x) => (int)Math.Round(x * scale);
            g.Clear(t.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            void Write(string text, Font font, Color color, double x, double y, double w, double h, TextFormatFlags flags = 0) =>
                TextRenderer.DrawText(g, text, font, new Rectangle(S(x), S(y), S(w), S(h)), color, t.Back,
                    flags | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            if (!v.Full && v.Problem == null)
            {
                g.DrawImage(Logo, S(28), S(24), S(40), S(40));
                Write(Config.Name, fonts.Strong(16), t.Text, 82, 23, 290, 22);
                Write(v.Status, fonts.Regular(13), t.Text2, 82, 46, 290, 20);
                Bar(g, t, S(28), S(84), client.Width - S(56), S(4), v.Step == Step.Ready ? -1 : v.Bar, v.Turn);
            }
            else
            {
                g.DrawImage(Logo, S(32), S(32), S(56), S(56));
                if (v.Problem != null) PaintProblem(g, v.Problem, t, fonts, scale, Write);
                else
                {
                    var ready = v.Step == Step.Ready;
                    Write(ready ? v.Status : Config.Name, fonts.Strong(22), t.Text, 108, 33, 360, 30);
                    Write(ready ? Config.Text("text.opening") + " " + Config.Name : Config.Text(v.FirstTime ? "text.first" : "text.repair"),
                        fonts.Regular(14), t.Text2, 108, 64, 380, 22);
                    for (var i = 0; i < 3; i++)
                    {
                        double y = 122 + i * 30;
                        var now = !ready && (int)v.Step == i;
                        var done = ready || (int)v.Step > i;
                        StepSign(g, t, S(33), S(y), S(18), done, now, v.Turn, scale);
                        Write(Config.Text("text.step" + (i + 1)), now ? fonts.Strong(14) : fonts.Regular(14), now || done ? t.Text : t.Text2,
                            64, y - 2, 240, 22, TextFormatFlags.VerticalCenter);
                        if (now && v.Total > 0)
                            Write(Config.Text("text.amount", "done", Config.Size(v.Done), "total", Config.Size(v.Total)), fonts.Regular(13), t.Text2,
                                288, y - 2, 200, 22, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                    }
                    Bar(g, t, S(32), S(234), client.Width - S(64), S(6), v.Bar, v.Turn);
                    Write(Config.Get("text.community", ""), fonts.Regular(12), t.Text2, 32, 252, 456, 18);
                }
            }
            if (!ownBorder && !t.Contrast) return;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            using (var p = new Pen(t.Stroke)) g.DrawRectangle(p, 0, 0, client.Width - 1, client.Height - 1);
        }

        private delegate void WriteText(string text, Font font, Color color, double x, double y, double w, double h, TextFormatFlags flags = 0);

        private static void PaintProblem(Graphics g, Problem problem, Theme t, Fonts fonts, double scale, WriteText write)
        {
            write(problem.Title, fonts.Strong(20), t.Text, 108, 30, 356, 28);
            var font = fonts.Regular(14);
            const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            var height = TextRenderer.MeasureText(g, problem.Text, font, new Size((int)(380 * scale), 10000), wrap).Height / scale;
            height = Math.Min(height, 130); // a very long folder name must not reach the buttons
            write(problem.Text, font, t.Text2, 108, 64, 380, height + 2, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            var y = 64 + height + 10;
            write(Config.Text("text.details", "details", problem.Details), fonts.Regular(12), t.Text2, 108, y, 380,
                Math.Max(14, Math.Min(48, 218 - y)), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        }

        /// <summary>The progress bar. A value below 0 means "working, no amount known".</summary>
        private static void Bar(Graphics g, Theme t, int x, int y, int w, int h, double value, double turn)
        {
            using (var track = Round(new RectangleF(x, y, w, h), h / 2f))
            {
                using (var b = new SolidBrush(t.Track)) g.FillPath(b, track);
                if (t.Contrast) using (var p = new Pen(t.Stroke)) g.DrawPath(p, track);
            }
            float from = 0, to = (float)(w * Math.Min(1, value));
            if (value < 0)
            {
                var piece = w * 0.32f;
                from = (float)((w + piece) * turn) - piece;
                to = Math.Min(w, from + piece);
                from = Math.Max(0, from);
                if (to - from < h) return;
            }
            else if (to <= 0) return;
            else to = Math.Max(to, h);
            using (var fill = Round(new RectangleF(x + from, y, to - from, h), h / 2f))
            using (var b = new LinearGradientBrush(new RectangleF(x - 1, y, w + 2, h), t.Accent2, t.Accent, 0f)) g.FillPath(b, fill);
        }

        private static void StepSign(Graphics g, Theme t, int x, int y, int d, bool done, bool now, double turn, double scale)
        {
            var line = (float)(2 * scale);
            var ring = new RectangleF(x + line / 2, y + line / 2, d - line, d - line);
            if (done)
            {
                using (var b = new SolidBrush(t.Accent)) g.FillEllipse(b, x, y, d, d);
                using (var p = new Pen(t.OnAccent, (float)(1.8 * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(x + d * 0.29f, y + d * 0.52f), new PointF(x + d * 0.44f, y + d * 0.67f), new PointF(x + d * 0.72f, y + d * 0.36f) });
                return;
            }
            using (var p = new Pen(t.Contrast ? t.Stroke : t.Track, line)) g.DrawEllipse(p, ring);
            if (now)
                using (var p = new Pen(t.Accent, line) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, ring, (float)(turn * 360 - 90), 100);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>A button in the app's style. A real Windows button underneath, so the keyboard and screen readers work.</summary>
    internal sealed class FlatButton : Button
    {
        public Theme Theme;
        public double DrawScale = 1;
        public bool Primary, CloseCross;
        private bool _over, _down;

        public FlatButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }

        protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            if (CloseCross) { PaintCross(g, r); return; }
            var back = Primary ? Theme.Accent : Theme.Button;
            if (_over || _down) back = Mix(back, Primary ? Theme.Back : Theme.Text, _down ? 0.18 : 0.08);
            using (var p = Painter.Round(r, (float)(4 * DrawScale)))
            {
                using (var b = new SolidBrush(back)) g.FillPath(b, p);
                if (!Primary || Theme.Contrast) using (var pen = new Pen(Theme.Stroke)) g.DrawPath(pen, p);
            }
            if (Focused && ShowFocusCues)
                using (var inner = Painter.Round(new RectangleF(2.5f, 2.5f, Width - 5, Height - 5), (float)(3 * DrawScale)))
                using (var pen = new Pen(Primary ? Theme.OnAccent : Theme.Text)) g.DrawPath(pen, inner);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? Theme.OnAccent : Theme.Text, back,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        private void PaintCross(Graphics g, RectangleF r)
        {
            if (_over)
                using (var p = Painter.Round(r, (float)(4 * DrawScale)))
                using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, p);
            float c = (float)(4.5 * DrawScale), x = Width / 2f, y = Height / 2f;
            using (var p = new Pen(_over ? Theme.Text : Theme.Text2, (float)(1.2 * DrawScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(p, x - c, y - c, x + c, y + c);
                g.DrawLine(p, x - c, y + c, x + c, y - c);
            }
        }

        private static Color Mix(Color a, Color b, double part) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * part), (int)(a.G + (b.G - a.G) * part), (int)(a.B + (b.B - a.B) * part));
    }
}
