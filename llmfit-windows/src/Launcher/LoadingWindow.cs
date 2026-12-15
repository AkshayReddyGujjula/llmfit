using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AppLauncher
{
    /// <summary>The content: the drawing plus the buttons. The mouse passes through it, so the window can be dragged.</summary>
    internal sealed class Surface : Control
    {
        public readonly FlatButton Primary = new FlatButton { Primary = true, Visible = false, TabIndex = 0 };
        public readonly FlatButton Second = new FlatButton { Visible = false, TabIndex = 1 };
        public readonly FlatButton Cross = new FlatButton { CloseCross = true, TabStop = false, TabIndex = 2 };
        public View View = new View();
        public bool OwnBorder;
        private Theme _theme;
        private Fonts _fonts;
        private double _scale = 1;

        public Surface(Theme theme, double scale)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            Controls.AddRange(new Control[] { Primary, Second, Cross });
            Cross.AccessibleName = Config.Text("text.close");
            Apply(theme, scale);
        }

        public Size LogicalSize => View.Full || View.Problem != null ? Painter.FullSize : Painter.CompactSize;

        public void Apply(Theme theme, double scale)
        {
            _theme = theme;
            // A button keeps its old font when the new one is equal, so fonts are only replaced (and the old ones thrown
            // away) when the scaling changes.
            Fonts old = null;
            if (_fonts == null || scale != _scale) { old = _fonts; _fonts = new Fonts(scale); }
            _scale = scale;
            BackColor = theme.Back;
            foreach (FlatButton b in Controls) { b.Theme = theme; b.DrawScale = scale; b.Font = _fonts.Regular(14); }
            old?.Dispose();
            Arrange();
        }

        /// <summary>Puts the buttons where they belong for what is shown now.</summary>
        public void Arrange()
        {
            int S(double x) => (int)Math.Round(x * _scale);
            var problem = View.Problem;
            Cross.SetBounds(Width - S(40), S(8), S(32), S(32));
            Cross.Visible = View.Full || problem != null;
            if (problem != null)
            {
                Primary.Text = Config.Text(problem.StillStarting ? "text.wait" : "text.retry");
                Second.Text = Config.Text("text.close");
                int W(FlatButton b) => Math.Max(S(96), TextRenderer.MeasureText(b.Text, b.Font).Width + S(28));
                int w1 = W(Primary), w2 = W(Second), y = Height - S(32 + 24);
                Second.SetBounds(Width - S(32) - w2, y, w2, S(32));
                Primary.SetBounds(Second.Left - S(8) - w1, y, w1, S(32));
            }
            Primary.Visible = Second.Visible = problem != null;
            AccessibleName = Config.Name + ". " + View.Status + (problem == null ? "" : ". " + problem.Text);
            AccessibleDescription = Config.Get("text.community", "");
        }

        protected override void OnPaint(PaintEventArgs e) => Painter.Paint(e.Graphics, ClientSize, View, _theme, _fonts, _scale, OwnBorder);

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (_fonts != null) Arrange();
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 /* WM_NCHITTEST */) { m.Result = new IntPtr(-1); return; } // the window below answers
            base.WndProc(ref m);
        }

        public void Announce() => AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);

        public void SavePicture(string file)
        {
            using (var b = new Bitmap(Width, Height, PixelFormat.Format24bppRgb))
            {
                DrawToBitmap(b, new Rectangle(0, 0, Width, Height));
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                b.Save(file, ImageFormat.Png);
            }
        }
    }

    /// <summary>The window around <see cref="Surface"/>: no title bar, round corners and shadow from Windows, sharp at any
    /// scaling. Small ("Opening") for a slow later start, full for a first start or a problem.</summary>
    internal sealed class LoadingWindow : Form
    {
        private readonly Flow _flow;
        private readonly Surface _surface;
        private readonly Timer _timer = new Timer { Interval = 15 };
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly bool _still;      // the user switched Windows' animations off
        private readonly string _shots = TestHooks.Get("SHOTS");
        private double _scale = 1, _last, _stepFrom, _stageAt;
        private Step _step;
        private Problem _problem;
        private string _stage = "";
        private bool _shown;

        public static void Run(Flow flow)
        {
            Application.SetCompatibleTextRenderingDefault(false);
            using (var w = new LoadingWindow(flow))
                if (!flow.Finished.WaitOne(0)) Application.Run(w); // the app may have opened while the window was made: no flash
        }

        private LoadingWindow(Flow flow)
        {
            _flow = flow;
            var on = 1;
            Native.SystemParametersInfoW(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, ref on, 0);
            _still = on == 0;
            var theme = Theme.Current();
            _surface = new Surface(theme, 1);
            ReadFlow();
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            Text = Config.Name;
            KeyPreview = true;
            BackColor = theme.Back;
            Controls.Add(_surface);
            _surface.Primary.Click += (_, __) => _flow.Retry();
            _surface.Second.Click += (_, __) => Close();
            _surface.Cross.Click += (_, __) => Close();
            // Start on the screen with the mouse: that is where the user double-clicked.
            Location = Screen.FromPoint(Cursor.Position).WorkingArea.Location;
            _timer.Tick += (_, __) => Tick();
            _timer.Start();
        }

        /// <summary>The small window only tells; it never takes the keyboard from the app that is opening.</summary>
        protected override bool ShowWithoutActivation => !_surface.View.Full && _surface.View.Problem == null;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _scale = TestHooks.Number("SCALE", 0) is var percent && percent > 0 ? percent / 100.0 : Native.Scale(Handle);
            SetIcons();
            Dress();
            _surface.Apply(Theme.Current(), _scale);
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                Native.SwpFrameChanged | Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoZOrder | Native.SwpNoActivate);
            Centre();
            OneAtATime.Mark(Handle);
        }

        private void Dress()
        {
            int dark = Theme.Current().Dark ? 1 : 0, round = 2;
            Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            _surface.OwnBorder = Native.DwmSetWindowAttribute(Handle, 33, ref round, 4) != 0; // round corners: Windows 11 only
            var m = new Native.MARGINS { Bottom = 1 }; // keeps the window's shadow without a title bar
            Native.DwmExtendFrameIntoClientArea(Handle, ref m);
        }

        private void SetIcons()
        {
            var module = GetModuleHandleW(null);
            int big = (int)(32 * _scale), small = (int)(16 * _scale);
            SendMessageW(Handle, 0x80 /* WM_SETICON */, new IntPtr(1), LoadImageW(module, new IntPtr(32512), 1, big, big, 0));
            SendMessageW(Handle, 0x80, IntPtr.Zero, LoadImageW(module, new IntPtr(32512), 1, small, small, 0));
        }

        private void Centre()
        {
            var area = Screen.FromHandle(Handle).WorkingArea;
            var size = _surface.LogicalSize;
            int w = (int)Math.Round(size.Width * _scale), h = (int)Math.Round(size.Height * _scale);
            Native.SetWindowPos(Handle, IntPtr.Zero, area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h,
                Native.SwpNoZOrder | Native.SwpNoActivate);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_surface != null && WindowState != FormWindowState.Minimized) _surface.Bounds = ClientRectangle;
        }

        // ---- Follow the job ----

        private void ReadFlow()
        {
            var v = _surface.View;
            v.Full = _flow.Full || v.Full && _shown; // never shrinks while it is open
            v.FirstTime = _flow.FirstTime;
            v.Step = _flow.Step;
            v.Done = _flow.Done;
            v.Total = _flow.Total;
            v.Problem = _flow.Problem;
        }

        private void Tick()
        {
            var now = _clock.Elapsed.TotalSeconds;
            var passed = Math.Min(0.1, now - _last);
            _last = now;
            var size = _surface.LogicalSize;
            ReadFlow();
            var v = _surface.View;
            if (v.Step != _step) { _step = v.Step; _stepFrom = now; _surface.Arrange(); _surface.Announce(); }

            // The bar moves towards the real amount of bytes; the short steps before and after have a small share.
            double part = v.Total > 0 ? Math.Min(1, (double)v.Done / v.Total) : 0, goal;
            switch (v.Step)
            {
                case Step.Checking: goal = v.FirstTime ? 0.02 : v.Full ? 0.5 * part : part; break;
                case Step.Unpacking: goal = v.FirstTime ? 0.02 + 0.93 * part : 0.5 + 0.45 * part; break;
                case Step.Testing: goal = 0.99 - 0.04 * Math.Exp(-(now - _stepFrom)); break;
                default: goal = 1; break;
            }
            v.Bar = _still ? goal : Math.Max(v.Bar, v.Bar + (goal - v.Bar) * (1 - Math.Exp(-passed * 14)));
            if (goal >= 1 && v.Bar > 0.998) v.Bar = 1;
            v.Turn = _still ? 0.12 : now / (v.Full ? 1.0 : 1.6) % 1;

            var still = v.Problem != null && ReferenceEquals(v.Problem, _problem); // a message does not move: no need to paint
            if (!ReferenceEquals(v.Problem, _problem))
            {
                _problem = v.Problem;
                TopMost = _problem?.Kind == "older"; // the other version just came to the front and would cover the message
                if (_problem == null) v.Bar = 0;
                _surface.Arrange();
                _surface.Announce();
                if (_problem != null) { AcceptButton = _surface.Primary; _surface.Primary.Select(); }
            }
            if (_surface.LogicalSize != size) Centre();
            if (WindowState != FormWindowState.Minimized && !still) _surface.Invalidate();
            TakePictures(now);
            if (_flow.Finished.WaitOne(0)) Close();
        }

        /// <summary>For tools\test-launcher.ps1: the real window draws itself to a file at each stage.</summary>
        private void TakePictures(double now)
        {
            if (_shots == null) return;
            var v = _surface.View;
            var stage = v.Problem != null ? "error-" + v.Problem.Kind
                : (v.Full ? "" : "small-") + (v.Step == Step.Unpacking && v.Total > 0 && v.Done * 2 > v.Total ? "unpacking-half" : v.Step.ToString().ToLowerInvariant());
            if (stage != _stage) { _stage = stage; _stageAt = now; }
            if (_stageAt < 0 || now - _stageAt < (v.Step == Step.Ready ? 0.35 : 0.05)) return;
            _stageAt = -1;
            _surface.SavePicture(Path.Combine(_shots, "live-" + stage + ".png"));
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _surface.Refresh();
            _shown = true;
            Log.Write("Loading window drawn " + (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds.ToString("0")
                + " ms after the start" + (_surface.View.Full ? "." : " (small)."));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && _problem != null) Close();
            base.OnKeyDown(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            OneAtATime.Unmark(Handle);
            if (!_flow.Finished.WaitOne(0)) _flow.Cancel();
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x83 when m.WParam != IntPtr.Zero: // WM_NCCALCSIZE: the content fills the whole window
                    m.Result = IntPtr.Zero;
                    return;
                case 0x84: // WM_NCHITTEST: drag anywhere
                    m.Result = new IntPtr(2);
                    return;
                case 0xA3: // WM_NCLBUTTONDBLCLK: nothing to maximise
                    return;
                case 0x2E0: // WM_DPICHANGED: moved to a screen with another scaling
                    _scale = Native.Scale(m.WParam.ToInt64() & 0xFFFF);
                    var r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                    _surface.Apply(Theme.Current(), _scale);
                    var size = _surface.LogicalSize;
                    Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, (int)Math.Round(size.Width * _scale),
                        (int)Math.Round(size.Height * _scale), Native.SwpNoZOrder | Native.SwpNoActivate);
                    return;
            }
            base.WndProc(ref m);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImageW(IntPtr module, IntPtr name, uint type, int w, int h, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    }
}
