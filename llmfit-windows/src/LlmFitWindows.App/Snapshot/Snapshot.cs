using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using LlmFitWindows.App.Launch;
using LlmFitWindows.App.Navigation;
using LlmFitWindows.App.Themes;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace LlmFitWindows.App.Snapshots;

/// <summary>The snapshot tool:
/// <code>LlmFitWindows.exe --snapshot &lt;route&gt; "&lt;file.png&gt;" [--theme Light|Dark] [--state &lt;name&gt;] [--size &lt;w&gt;x&lt;h&gt;] [--pane compact|expanded]</code>
/// Opens the route off-screen without taking focus, waits for the page's IsReady (up to 20 s) then 0.5 s, checks the
/// layout and writes &lt;file&gt;.png (the app's content, RenderTargetBitmap), &lt;file&gt;.window.png (the window with
/// its own buttons, PrintWindow of our own window only) and &lt;file&gt;.log.
/// <para>Layout checks (each one is an error): the page column off-centre by more than 2 px; an element sticking out
/// past the column's left or right edge; text cut short (trimmed) in the page or the title bar; two pieces of text or
/// two controls drawn over each other; the window not at the size asked for.</para>
/// Exit codes: 0 fine, 2 error (unknown route, broken state file, a page error, a layout problem, a capture failure),
/// 3 timeout.</summary>
internal static class Snapshot
{
    public const int ReadyTimeoutMs = 20_000;
    public const int SettleMs = 500;

    /// <summary>A stuck snapshot exits with 3 after this long: a little under the walk's own limit per case, so the log
    /// says why before the walk would kill the process.</summary>
    public const int HardTimeoutMs = (Walker.CaseTimeoutSeconds - 5) * 1000;

    /// <summary>The picture's mean brightness (0 to 255) must be at least this in Light and at most
    /// 255 minus this in Dark; anything else means the theme asked for was not drawn.</summary>
    public const double ThemeLumaMargin = 128;

    public static async Task<int> RunAsync(MainWindow window, LaunchOptions o, ILogger appLog)
    {
        var outPath = Path.GetFullPath(o.SnapshotFile!);
        var logPath = Path.ChangeExtension(outPath, ".log");
        var lines = new List<string>();
        var errors = new List<string>();
        var logLock = new object();
        void Log(string s)
        {
            lock (logLock)
            {
                lines.Add($"{DateTime.Now:HH:mm:ss.fff} {s}");
                try { File.WriteAllLines(logPath, lines); } catch (Exception) { }
            }
            appLog.LogInformation("Snapshot: {Line}", s);
        }

        // Hard limit so a stuck snapshot never leaves a window behind. Cancelled when the run ends.
        using var hardLimit = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(HardTimeoutMs, hardLimit.Token); }
            catch (OperationCanceledException) { return; }
            Log("TIMEOUT (hard limit)");
            Environment.Exit(3);
        });
        try { return await RunCoreAsync(window, o, appLog, outPath, errors, Log); }
        finally { hardLimit.Cancel(); }
    }

    private static async Task<int> RunCoreAsync(MainWindow window, LaunchOptions o, ILogger appLog, string outPath,
        List<string> errors, Action<string> Log)
    {
        ErrorReporter.Reported += (ex, where) => { lock (errors) errors.Add($"{where}: {ex.GetType().Name}: {ex.Message}"); };

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            Log($"route={o.SnapshotRoute} theme={o.Theme?.ToString() ?? "settings"} state={o.State ?? "-"} size={o.Size?.ToString() ?? "default"} pane={o.Pane?.ToString() ?? "default"}");

            if (App.StateProblem is { } stateProblem) errors.Add("state: " + stateProblem);
            if (!Routes.TryParse(o.SnapshotRoute, out var route) || route is null)
            {
                Log($"ERROR unknown route '{o.SnapshotRoute}'");
                return 2;
            }
            if (App.State is { } state && state.Page != route.Def.Page)
                errors.Add($"state: '{state.Name}' is for {state.Page}, not {route.Def.Page}");
            window.Navigate(route);

            var page = window.CurrentPage;
            if (page is null)
            {
                Log("ERROR the page did not open");
                return 2;
            }
            if (!page.IsLoaded) await WaitAsync(h => page.Loaded += (_, _) => h(), ReadyTimeoutMs);
            var ready = page.IsReady || await WaitAsync(h => page.ReadyChanged += (_, _) => { if (page.IsReady) h(); }, ReadyTimeoutMs);
            if (!ready)
            {
                Log($"TIMEOUT page {page.GetType().Name} not ready after {ReadyTimeoutMs / 1000} s");
                await CaptureAsync(window, outPath, null, [], Log);
                return 3;
            }
            var root = window.Root;
            if (o.Size is { } want) await FitClientAsync(window, want, errors, Log);
            if (o.Pane is { } pane && !window.SetMenuPaneOpen(pane == PaneOverride.Expanded))
                errors.Add("pane: the menu cannot stay open below 1008 logical px wide");
            await Task.Delay(SettleMs);

            // The probe goes in after the page is ready and has built its content, so the page cannot drop it.
            FrameworkElement? probe = null;
            var probeKind = LayoutProbe.Requested();
            if (probeKind is not null) probe = LayoutProbe.Inject(window, page, probeKind, errors, Log);

            root.UpdateLayout();
            for (var f = 0; f < 2; f++) await NextFrame();

            Log($"page={page.GetType().Name} theme={root.ActualTheme} scale={root.XamlRoot.RasterizationScale} " +
                $"client={root.ActualWidth:0}x{root.ActualHeight:0} logical menu={(window.IsMenuCollapsed ? "collapsed" : "expanded")}");
            var expectedTheme = ExpectedTheme(o);
            CheckTheme(window, page, expectedTheme, errors, Log);
            LayoutCheck.Run(window, page, errors, Log);
            // The text checks measure live text blocks without their limits; lay the page out again before the picture.
            root.UpdateLayout();
            for (var f = 0; f < 2; f++) await NextFrame();
            if (probe is not null && !LayoutProbe.IsInTree(probe, window.Root))
                errors.Add($"probe: '{probeKind}' was added but is gone from the page by the time the checks ran (the page rebuilt its content)");
            await CaptureAsync(window, outPath, expectedTheme, errors, Log);
        }
        catch (Exception ex)
        {
            errors.Add($"snapshot: {ex.GetType().Name}: {ex.Message}");
            appLog.LogError(ex, "Snapshot failed.");
        }

        if (errors.Count > 0 || App.ExitCode == 2)
        {
            foreach (var e in errors) Log("ERROR " + e);
            if (errors.Count == 0) Log("ERROR an error was reported (see the app log)");
            return 2;
        }
        Log("OK");
        return 0;
    }

    /// <summary>--size is the logical size of the app's content. ResizeClient leaves the content one title-bar height
    /// taller (content extends into the title bar), so measure and correct, then check: size within 1 px, and the menu
    /// collapsed below 1008 logical px and expanded from 1008. A mismatch is an error: a check at the wrong size proves
    /// nothing.</summary>
    private static async Task FitClientAsync(MainWindow window, LogicalSize want, List<string> errors, Action<string> log)
    {
        var root = window.Root;
        var s0 = root.XamlRoot.RasterizationScale;
        Native.AllowSize(window.Hwnd, (int)Math.Ceiling((want.Width + 200) * s0), (int)Math.Ceiling((want.Height + 200) * s0));
        for (var attempt = 0; attempt < 4; attempt++)
        {
            root.UpdateLayout();
            for (var f = 0; f < 2; f++) await NextFrame();
            var dw = want.Width - root.ActualWidth;
            var dh = want.Height - root.ActualHeight;
            if (Math.Abs(dw) <= 1 && Math.Abs(dh) <= 1) break;
            var scale = root.XamlRoot.RasterizationScale;
            var size = window.AppWindow.Size;
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(
                size.Width + (int)Math.Round(dw * scale), size.Height + (int)Math.Round(dh * scale)));
            await Task.Delay(150);
        }
        root.UpdateLayout();
        for (var f = 0; f < 2; f++) await NextFrame();
        var w = root.ActualWidth; var h = root.ActualHeight;
        if (Math.Abs(w - want.Width) > 1 || Math.Abs(h - want.Height) > 1)
            errors.Add($"size: asked for {want}, got {w:0}x{h:0} logical");
        var shouldCollapse = want.Width < 1008;
        if (window.IsMenuCollapsed != shouldCollapse)
            errors.Add($"menu: expected {(shouldCollapse ? "collapsed" : "expanded")} at {want.Width} logical px wide");
        log($"size check: asked {want}, content {w:0}x{h:0}, menu {(window.IsMenuCollapsed ? "collapsed" : "expanded")}");
    }

    /// <summary>The theme the window must be drawn in: --theme, else the saved choice, else Windows' app theme. Null in a
    /// Windows contrast theme (the contrast colours win and are not light or dark).</summary>
    private static ElementTheme? ExpectedTheme(LaunchOptions o)
    {
        if (TokenColors.IsHighContrast) return null;
        return o.Theme switch
        {
            ThemeOverride.Light => ElementTheme.Light,
            ThemeOverride.Dark => ElementTheme.Dark,
            _ => Appearance.Current switch
            {
                Core.Settings.ThemeChoice.Light => ElementTheme.Light,
                Core.Settings.ThemeChoice.Dark => ElementTheme.Dark,
                _ => Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light,
            },
        };
    }

    /// <summary>The window, the page and the menu must all be in the expected theme.</summary>
    private static void CheckTheme(MainWindow window, FrameworkElement page, ElementTheme? expected, List<string> errors, Action<string> log)
    {
        if (expected is not { } want) { log("theme check: skipped (Windows contrast theme)"); return; }
        foreach (var (what, e) in new (string, FrameworkElement)[] { ("window", window.Root), ("page", page), ("menu", window.Menu) })
            if (e.ActualTheme != want) errors.Add($"theme: the {what} is drawn {e.ActualTheme}, but {want} was asked for");
        log($"theme check: expected {want}");
    }

    private static async Task CaptureAsync(MainWindow window, string outPath, ElementTheme? expected, List<string> errors, Action<string> log)
    {
        var root = window.Root;
        var scale = root.XamlRoot.RasterizationScale;

        // 1) RenderTargetBitmap of the XAML root (no window buttons).
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(root);
        var px = (await rtb.GetPixelsAsync()).ToArray();
        var bg = TokenColors.Get("ContentLayerColor", root.ActualTheme);
        FlattenPremultiplied(px, bg.B, bg.G, bg.R);
        CheckBrightness("picture", px, expected, errors, log);
        await WritePngAsync(outPath, px, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96 * scale);
        log($"png {outPath} {rtb.PixelWidth}x{rtb.PixelHeight}");
        px = null;

        // 2) PrintWindow of OUR window only (never the desktop), with the window's own buttons.
        var winPath = Path.ChangeExtension(outPath, ".window.png");
        var (wpx, w, h) = Native.CaptureWindow(window.Hwnd);
        // The window's caption-button strip (top right, title bar height) must be in the theme too.
        var captionH = Math.Min(h, (int)Math.Round(32 * scale));
        var captionW = Math.Min(w, (int)Math.Round(140 * scale));
        var strip = new byte[captionW * captionH * 4];
        for (var y = 0; y < captionH; y++)
            System.Buffer.BlockCopy(wpx, (y * w + (w - captionW)) * 4, strip, y * captionW * 4, captionW * 4);
        CheckBrightness("window title bar", strip, expected, errors, log);
        await WritePngAsync(winPath, wpx, (uint)w, (uint)h, 96 * scale);
        log($"window.png {winPath} {w}x{h}");
    }

    /// <summary>Mean brightness of BGRA pixels: a Light picture is mostly light, a Dark one mostly dark.</summary>
    private static void CheckBrightness(string what, byte[] bgra, ElementTheme? expected, List<string> errors, Action<string> log)
    {
        if (bgra.Length == 0) return;
        double sum = 0;
        var n = 0;
        for (var i = 0; i < bgra.Length; i += 16, n++) // every fourth pixel is plenty
            sum += 0.0722 * bgra[i] + 0.7152 * bgra[i + 1] + 0.2126 * bgra[i + 2];
        var mean = sum / n;
        log($"brightness: {what} mean {mean:0} of 255");
        if (expected == ElementTheme.Light && mean < ThemeLumaMargin)
            errors.Add($"theme: the {what} is dark (mean brightness {mean:0}) but Light was asked for");
        if (expected == ElementTheme.Dark && mean > 255 - ThemeLumaMargin)
            errors.Add($"theme: the {what} is light (mean brightness {mean:0}) but Dark was asked for");
    }

    private static async Task<bool> WaitAsync(Action<Action> subscribe, int timeoutMs)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        subscribe(() => tcs.TrySetResult());
        var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
        return done == tcs.Task;
    }

    /// <summary>Composite premultiplied BGRA over an opaque background (in place).</summary>
    private static void FlattenPremultiplied(byte[] p, byte b, byte g, byte r)
    {
        for (var i = 0; i < p.Length; i += 4)
        {
            var inv = 255 - p[i + 3];
            p[i] = (byte)(p[i] + b * inv / 255);
            p[i + 1] = (byte)(p[i + 1] + g * inv / 255);
            p[i + 2] = (byte)(p[i + 2] + r * inv / 255);
            p[i + 3] = 255;
        }
    }

    internal static Task NextFrame()
    {
        var tcs = new TaskCompletionSource();
        EventHandler<object>? h = null;
        h = (_, _) => { CompositionTarget.Rendering -= h; tcs.TrySetResult(); };
        CompositionTarget.Rendering += h;
        return tcs.Task;
    }

    private static async Task WritePngAsync(string path, byte[] bgra, uint w, uint h, double dpi)
    {
        using var ms = new InMemoryRandomAccessStream();
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ms);
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, w, h, dpi, dpi, bgra);
        await enc.FlushAsync();
        var bytes = new byte[ms.Size];
        using (var reader = new DataReader(ms.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)ms.Size);
            reader.ReadBytes(bytes);
        }
        await File.WriteAllBytesAsync(path, bytes);
    }

    private static class Native
    {
        // Windows caps a window at the screen size (WM_GETMINMAXINFO's max track size), so a --size bigger than this
        // screen (3840x2160) could not be checked. The snapshot window lifts that cap; the real app never calls this.
        private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp, UIntPtr id, UIntPtr data);
        [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);
        [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        private static SubclassProc? _maxProc;
        private static int _maxW, _maxH;

        public static void AllowSize(IntPtr hwnd, int w, int h)
        {
            _maxW = w; _maxH = h;
            if (_maxProc is not null) return;
            _maxProc = (hw, msg, wp, lp, _, _) =>
            {
                var r = DefSubclassProc(hw, msg, wp, lp);
                if (msg == 0x0024 && lp != IntPtr.Zero) // WM_GETMINMAXINFO: ptMaxTrackSize is at byte 32
                {
                    Marshal.WriteInt32(lp, 32, Math.Max(Marshal.ReadInt32(lp, 32), _maxW));
                    Marshal.WriteInt32(lp, 36, Math.Max(Marshal.ReadInt32(lp, 36), _maxH));
                }
                return r;
            };
            SetWindowSubclass(hwnd, _maxProc, (UIntPtr)0x4C46, UIntPtr.Zero);
        }

        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth; public int biHeight; public ushort biPlanes; public ushort biBitCount;
            public uint biCompression; public uint biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter;
            public uint biClrUsed; public uint biClrImportant;
        }

        private const uint PwClientOnly = 0x1, PwRenderFullContent = 0x2;

        public static (byte[] bgra, int w, int h) CaptureWindow(IntPtr hwnd)
        {
            GetClientRect(hwnd, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            var screen = GetDC(IntPtr.Zero);
            var mem = CreateCompatibleDC(screen);
            var bmp = CreateCompatibleBitmap(screen, w, h);
            var old = SelectObject(mem, bmp);
            try
            {
                if (!PrintWindow(hwnd, mem, PwClientOnly | PwRenderFullContent)) throw new InvalidOperationException("PrintWindow failed");
                var bmi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                var buf = new byte[w * h * 4];
                GetDIBits(mem, bmp, 0, (uint)h, buf, ref bmi, 0);
                for (var i = 3; i < buf.Length; i += 4) buf[i] = 255; // GDI leaves alpha undefined
                return (buf, w, h);
            }
            finally
            {
                SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }
}
