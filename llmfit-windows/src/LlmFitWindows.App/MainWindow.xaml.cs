using System.Runtime.InteropServices;
using LlmFitWindows.App.Launch;
using LlmFitWindows.App.Navigation;
using LlmFitWindows.App.Pages;
using LlmFitWindows.App.Themes;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.Shell;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using Windows.UI.ViewManagement;

namespace LlmFitWindows.App;

/// <summary>The shell: a plain solid title bar, the side menu, the page frame and the keyboard shortcuts.</summary>
public sealed partial class MainWindow : Window
{
    public const int StartWidth = WindowSizes.StartWidth, StartHeight = WindowSizes.StartHeight,
        MinWidth = WindowSizes.MinWidth, MinHeight = WindowSizes.MinHeight;

    private readonly LaunchOptions _options;

    public MainWindow(LaunchOptions options)
    {
        _options = options;
        InitializeComponent();
        Title = ProductInfo.ProductName;
        TitleText.Text = ProductInfo.ProductName;
        TitleNotice.Text = ProductInfo.CommunityNotice;

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icon))
        {
            AppWindow.SetIcon(icon);
            TitleIcon.Source = new BitmapImage(new Uri(icon));
        }

        MenuProductName.Text = ProductInfo.ProductName;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarRow);
        HookAppearance();
        RootGrid.ActualThemeChanged += (_, _) => { Tint.WindowTheme = RootGrid.ActualTheme; ColourCaptionButtons(); ShowLogo(); };
        ShowLogo();
        WatchContrastTheme();
        ColourCaptionButtons();

        SetSizes(options.Size);
        WatchScreenChanges();
        BuildMenu();
        AddShortcuts();
        // Start-up focus is left to WinUI: when the window starts narrow, the menu button gets the first keyboard focus
        // and shows its focus ring, so a keyboard user can see where they are before the first key press.
        RootGrid.Loaded += (_, _) => ThrowIfTestAsked();
    }

    public Frame Frame => ContentFrame;
    public FrameworkElement Root => RootGrid;

    /// <summary>The title bar's product name, checked by the snapshot tool for clipping.</summary>
    internal TextBlock TitleTextBlock => TitleText;

    /// <summary>The community notice beside it, checked the same way.</summary>
    internal TextBlock TitleNoticeBlock => TitleNotice;

    /// <summary>The product name in the side menu's header, checked for clipping while the menu is open.</summary>
    internal TextBlock MenuProductNameBlock => MenuProductName;

    /// <summary>The side menu, for the snapshot's checks of the open menu's labels.</summary>
    internal NavigationView Menu => NavView;

    /// <summary>The route the current page was opened with.</summary>
    public RouteArgs? CurrentRoute => (ContentFrame.Content as AppPageBase)?.Route;

    public AppPageBase? CurrentPage => ContentFrame.Content as AppPageBase;

    public void NavigateToStart() => Navigate(Routes.Start);

    /// <summary>Opens a page. <paramref name="parameter"/> is a model name: required for <see cref="AppPage.ModelDetail"/>,
    /// optional for Get models, Compare, Plan and Benchmark, and refused by every other page (see
    /// <see cref="RouteParameter"/>). Help opens the app's own page in the browser. False when it does not fit.</summary>
    public bool Navigate(AppPage page, string? parameter = null)
    {
        if (page == AppPage.Help) { _ = OpenHelpAsync(); return true; }
        if (Routes.For(page, parameter) is not { } args) return false;
        Navigate(args);
        return true;
    }

    /// <summary>Opens a route ("thispc", "getmodels:&lt;model name&gt;", "modeldetail:&lt;model name&gt;"). False for an
    /// unknown route or a parameter the route does not accept.</summary>
    public bool Navigate(string route)
    {
        if (!Routes.TryParse(route, out var args) || args is null) return false;
        Navigate(args);
        return true;
    }

    public void Navigate(RouteArgs args)
    {
        // Also the menu item of a page that was opened with a model: it would only empty the boxes.
        if (CurrentRoute is { } cur && (cur.Route == args.Route || (cur.Def.Page == args.Def.Page && args.Parameter is null))) return;
        ContentFrame.Navigate(args.Def.PageType, args);
    }

    /// <summary>Goes one step back when that is <paramref name="page"/>, so it opens where the user left it; else opens it.</summary>
    public void BackTo(AppPage page)
    {
        if (ContentFrame.CanGoBack && ContentFrame.BackStack[^1].Parameter is RouteArgs last && last.Def.Page == page) ContentFrame.GoBack();
        else Navigate(page);
    }

    // ---- Menu ----

    private void BuildMenu()
    {
        foreach (var r in Routes.InGroup(RouteGroup.Top)) NavView.MenuItems.Add(MenuItem(r));
        foreach (var r in Routes.InGroup(RouteGroup.Footer)) NavView.FooterMenuItems.Add(MenuItem(r));
    }

    private static NavigationViewItem MenuItem(RouteDef r)
    {
        var item = new NavigationViewItem
        {
            Content = r.Title,
            Tag = r.Page,
            Icon = new FontIcon { Glyph = r.Glyph ?? "", FontSize = 16 },
            // Help opens the browser; the current page stays selected.
            SelectsOnInvoked = r.PageType is not null,
        };
        AutomationProperties.SetName(item, r.Title);
        AutomationProperties.SetAutomationId(item, "Shell_Nav_" + r.Key);
        ToolTipService.SetToolTip(item, r.PageType is null ? $"{r.Title} (opens this app's website in your browser)" : r.Title);
        return item;
    }

    /// <summary>A menu item starts a fresh trail: Back then goes back through in-page steps (Models to Model detail), not
    /// through every menu item visited this session.</summary>
    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is not AppPage page) return;
        if (Navigate(page) && page != AppPage.Help) ContentFrame.BackStack.Clear();
    }

    /// <summary>Help: the app's website (<see cref="ProductInfo.HelpUrl"/>) in the default browser. Never in
    /// snapshot, walk or --state runs.</summary>
    public async Task<bool> OpenHelpAsync()
    {
        if (_options.IsToolRun)
        {
            Program.Log.LogInformation("Help: not opened in a tool run.");
            return false;
        }
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri(ProductInfo.HelpUrl, UriKind.Absolute))) return true;
            Program.Log.LogWarning("Windows could not open the Help page.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Windows could not open the Help page.");
        }
        return false;
    }

    private void NavView_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        var menuPage = (e.Parameter as RouteArgs)?.Def.MenuPage;
        NavView.SelectedItem = NavView.MenuItems.Concat(NavView.FooterMenuItems).OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag is AppPage p && p == menuPage);
    }

    private void ContentFrame_NavigationFailed(object sender, NavigationFailedEventArgs e)
    {
        e.Handled = true;
        ErrorReporter.Report(e.Exception, $"opening page {e.SourcePageType?.Name}");
    }

    /// <summary>True when the menu shows only its icons: the window is under 1008 logical px, or the menu button closed
    /// the pane on a wide window.</summary>
    public bool IsMenuCollapsed => NavView.DisplayMode != NavigationViewDisplayMode.Expanded || !NavView.IsPaneOpen;

    /// <summary>Opens or closes the menu pane, as the menu button does (snapshot --pane). Returns false when the window
    /// is too narrow to keep the pane open.</summary>
    public bool SetMenuPaneOpen(bool open)
    {
        if (open && NavView.DisplayMode != NavigationViewDisplayMode.Expanded) return false;
        NavView.IsPaneOpen = open;
        return true;
    }

    // ---- Keyboard shortcuts: offered to the current page; handled only if the page takes them. ----

    private void AddShortcuts()
    {
        Add(VirtualKey.E, VirtualKeyModifiers.Control, AppShortcut.Search);
        Add(VirtualKey.F, VirtualKeyModifiers.Control, AppShortcut.Search);
        Add(VirtualKey.F5, VirtualKeyModifiers.None, AppShortcut.Refresh);
        Add(VirtualKey.Escape, VirtualKeyModifiers.None, AppShortcut.Cancel);
        RootGrid.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        void Add(VirtualKey key, VirtualKeyModifiers mods, AppShortcut shortcut)
        {
            var acc = new KeyboardAccelerator { Key = key, Modifiers = mods };
            acc.Invoked += (_, e) => e.Handled = CurrentPage?.HandleShortcut(shortcut) ?? false;
            RootGrid.KeyboardAccelerators.Add(acc);
        }
    }

    // ---- Window size, theme and the window's own buttons ----

    public nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(this);

    public double Scale
    {
        get
        {
            var s = GetDpiForWindow(Hwnd) / 96.0;
            return s <= 0 ? 1 : s;
        }
    }

    /// <summary>Start size 1280x800 logical capped to the work area, minimum the smaller of 960x540 logical and the
    /// work area. AppWindow takes physical pixels, so multiply by the DPI
    /// scale. --size sets the client area in logical pixels, uncapped so a snapshot gets exactly the size asked for.</summary>
    private void SetSizes(LogicalSize? size)
    {
        var scale = Scale;
        var work = WorkArea(DisplayAreaFallback.Primary);
        var fit = WindowSizes.Fit(work.X, work.Y, work.Width, work.Height, scale);
        if ((!_options.IsSnapshot || size is null) && AppWindow.Presenter is OverlappedPresenter op)
        {
            op.PreferredMinimumWidth = fit.MinWidth;
            op.PreferredMinimumHeight = fit.MinHeight;
        }
        if (size is { } s)
        {
            AppWindow.ResizeClient(new Windows.Graphics.SizeInt32((int)Math.Round(s.Width * scale), (int)Math.Round(s.Height * scale)));
            return;
        }
        AppWindow.Resize(new Windows.Graphics.SizeInt32(fit.StartWidth, fit.StartHeight));
        // Windows chooses the place. Only when the window would stick out of the work area, it goes to the middle.
        var (at, now) = (AppWindow.Position, AppWindow.Size);
        if (work.Width > 0 && (at.X < work.X || at.Y < work.Y || at.X + now.Width > work.X + work.Width || at.Y + now.Height > work.Y + work.Height))
            AppWindow.Move(new Windows.Graphics.PointInt32(fit.X, fit.Y));
    }

    /// <summary>The smallest size follows the screen: another scaling, or a move to another screen. The window itself stays
    /// where and as large as the person made it. Snapshots and --size keep their exact size.</summary>
    private void WatchScreenChanges()
    {
        if (_options.IsSnapshot || _options.Size is not null) return;
        AppWindow.Changed += (_, e) => { if (e.DidPositionChange) FitSmallestSize(); };
        RootGrid.Loaded += (_, _) => { if (RootGrid.XamlRoot is { } root) { root.Changed -= OnXamlRootChanged; root.Changed += OnXamlRootChanged; } };
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => FitSmallestSize();

    /// <summary>The screen without the task bar, or an empty area when Windows cannot name the screen, for example while
    /// a monitor or a dock is unplugged.</summary>
    private Windows.Graphics.RectInt32 WorkArea(DisplayAreaFallback fallback)
    {
        try { return DisplayArea.GetFromWindowId(AppWindow.Id, fallback)?.WorkArea ?? default; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return default; }
    }

    private void FitSmallestSize()
    {
        if (AppWindow?.Presenter is not OverlappedPresenter op) return;
        if (op.State == OverlappedPresenterState.Minimized) return; // minimized, it stands far outside every screen
        var work = WorkArea(DisplayAreaFallback.Nearest);
        if (work.Width <= 0 || work.Height <= 0) return;
        var fit = WindowSizes.Fit(work.X, work.Y, work.Width, work.Height, Scale);
        if (op.PreferredMinimumWidth == fit.MinWidth && op.PreferredMinimumHeight == fit.MinHeight) return;
        op.PreferredMinimumWidth = fit.MinWidth;
        op.PreferredMinimumHeight = fit.MinHeight;
    }

    private Microsoft.UI.System.ThemeSettings? _themeSettings;

    private void HookAppearance()
    {
        try
        {
            App.Settings.Changed += OnSettingsChanged;
            Closed += (_, _) => App.Settings.Changed -= OnSettingsChanged;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Appearance settings are unavailable.");
        }
        ApplyAppearance();
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => DispatcherQueue.TryEnqueue(ApplyAppearance);

    /// <summary>--theme wins (snapshots), else the saved choice; a Windows contrast theme always wins.</summary>
    private void ApplyAppearance()
    {
        try { ColourBlindColors.Use(Appearance.ColourBlindFriendly); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Program.Log.LogWarning(ex, "Could not change the colours."); }
        var requested = _options.Theme switch
        {
            _ when TokenColors.IsHighContrast => ElementTheme.Default,
            ThemeOverride.Light => ElementTheme.Light,
            ThemeOverride.Dark => ElementTheme.Dark,
            _ => Appearance.Current switch
            {
                ThemeChoice.Light => ElementTheme.Light,
                ThemeChoice.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            },
        };
        if (RootGrid.RequestedTheme != requested) RootGrid.RequestedTheme = requested;
        Tint.WindowTheme = RootGrid.ActualTheme;
        ColourCaptionButtons();
    }

    private ElementTheme? _logoTheme;

    /// <summary>The side menu's logo: the dark-theme file on a dark theme, else the light one (both from
    /// llmfit-windows\assets\icon\, copied beside the exe as Assets\logo-*.png).</summary>
    private void ShowLogo()
    {
        var theme = RootGrid.ActualTheme == ElementTheme.Dark ? ElementTheme.Dark : ElementTheme.Light;
        if (_logoTheme == theme) return;
        var file = Path.Combine(AppContext.BaseDirectory, "Assets", theme == ElementTheme.Dark ? "logo-dark.png" : "logo-light.png");
        if (!File.Exists(file))
        {
            Program.Log.LogWarning("Logo file missing: {File}", file);
            return;
        }
        _logoTheme = theme;
        MenuLogo.Source = new BitmapImage(new Uri(file));
    }

    /// <summary>ActualThemeChanged does not always fire when Windows turns a contrast theme on or off, so also listen
    /// to the window's ThemeSettings (kept in a field so it is not collected).</summary>
    private void WatchContrastTheme()
    {
        try
        {
            _themeSettings = Microsoft.UI.System.ThemeSettings.CreateForWindowId(AppWindow.Id);
            _themeSettings.Changed += (_, _) => DispatcherQueue.TryEnqueue(ApplyAppearance);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Could not watch for contrast theme changes.");
        }
    }

    /// <summary>The window's own buttons do not follow RequestedTheme: colour them from the tokens, or from the system
    /// colours in a contrast theme.</summary>
    private void ColourCaptionButtons()
    {
        try
        {
            var theme = RootGrid.ActualTheme;
            var tb = AppWindow.TitleBar;
            tb.ButtonBackgroundColor = TokenColors.GetForShell("ContentLayerColor", theme, UIElementType.Window);
            tb.ButtonInactiveBackgroundColor = TokenColors.GetForShell("ContentLayerColor", theme, UIElementType.Window);
            tb.ButtonForegroundColor = TokenColors.GetForShell("TextPrimaryColor", theme, UIElementType.WindowText);
            tb.ButtonInactiveForegroundColor = TokenColors.GetForShell("TextSecondaryColor", theme, UIElementType.GrayText);
            tb.ButtonHoverBackgroundColor = TokenColors.GetForShell("SelectedFillColor", theme, UIElementType.Highlight);
            tb.ButtonHoverForegroundColor = TokenColors.GetForShell("TextPrimaryColor", theme, UIElementType.HighlightText);
            tb.ButtonPressedBackgroundColor = TokenColors.GetForShell("CardStrokeColor", theme, UIElementType.Highlight);
            tb.ButtonPressedForegroundColor = TokenColors.GetForShell("TextPrimaryColor", theme, UIElementType.HighlightText);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log.LogWarning(ex, "Could not colour the window buttons.");
        }
    }

    // ---- Quiet showing (snapshots, the walk, test launches) ----

    /// <summary>Shows the window without taking focus and puts it behind other windows, so a test run never pops over
    /// whatever the user is doing. If it is activated anyway it drops behind again and, only while it really is the
    /// foreground window, hands the foreground back to the window that was in front just before it (tracked live with a
    /// foreground-change hook).
    /// <para>With <paramref name="offScreen"/> (snapshots) it is also placed just right of every screen, so it is never
    /// seen at all (RenderTargetBitmap draws the XAML tree and PrintWindow reads the window's own surface, neither needs
    /// it on a screen), and marked never-activate (WS_EX_NOACTIVATE, which also keeps it off the taskbar) for good.</para>
    /// <para>On screen (--quiet) the guard is only for the start: it ends at the user's first key or click in the window,
    /// after <see cref="QuietGuard"/>, or when <see cref="BringToFront"/> is called, so the user can then use the window
    /// like any other.</para></summary>
    public void ShowQuietly(bool offScreen)
    {
        var hwnd = Hwnd;
        _quietOffScreen = offScreen;
        _quietUntil = offScreen ? DateTime.MaxValue : DateTime.UtcNow + QuietGuard;
        if (offScreen)
        {
            SetWindowLongPtr(hwnd, GwlExStyle, GetWindowLongPtr(hwnd, GwlExStyle) | WsExNoActivate);
            var right = GetSystemMetrics(SmXVirtualScreen) + GetSystemMetrics(SmCxVirtualScreen);
            var top = GetSystemMetrics(SmYVirtualScreen);
            AppWindow.Move(new Windows.Graphics.PointInt32(right + 64, top));
        }
        var now = GetForegroundWindow();
        _quietPrevious = IsOtherProcessWindow(now) ? now : 0;
        try
        {
            _quietHookProc = OnForegroundChanged;
            _quietHook = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, _quietHookProc, 0, 0,
                WinEventOutOfContext | WinEventSkipOwnProcess);
            if (_quietHook == 0) _quietPrevious = 0; // not tracked, so never handed the foreground
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _quietHook = 0;
            _quietPrevious = 0;
        }
        Closed += (_, _) => { if (_quietHook != 0) UnhookWinEvent(_quietHook); _quietHook = 0; };
        Activated += OnQuietActivated;
        if (!offScreen)
        {
            RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => EndQuiet()), true);
            RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => EndQuiet()), true);
        }
        AppWindow.Show(false);
        SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }

    /// <summary>How long a --quiet window keeps handing the foreground back after it opens.</summary>
    public static readonly TimeSpan QuietGuard = TimeSpan.FromSeconds(15);

    private nint _quietPrevious;
    private nint _quietHook;
    private WinEventProc? _quietHookProc; // kept alive while the hook is set
    private bool _quietOffScreen;
    private DateTime _quietUntil = DateTime.MinValue;

    /// <summary>True while the window still refuses the foreground.</summary>
    internal bool IsQuiet => DateTime.UtcNow < _quietUntil;

    /// <summary>Ends the quiet guard: the window takes focus like any other from now on (never for off-screen snapshots).</summary>
    private void EndQuiet()
    {
        if (_quietOffScreen || _quietUntil == DateTime.MinValue) return;
        _quietUntil = DateTime.MinValue;
        Activated -= OnQuietActivated;
        if (_quietHook != 0) UnhookWinEvent(_quietHook);
        _quietHook = 0;
        var hwnd = Hwnd;
        SetWindowLongPtr(hwnd, GwlExStyle, GetWindowLongPtr(hwnd, GwlExStyle) & ~WsExNoActivate);
    }

    private void OnForegroundChanged(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject == 0 && IsOtherProcessWindow(hwnd)) _quietPrevious = hwnd;
    }

    private void OnQuietActivated(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated) return;
        if (!IsQuiet) { EndQuiet(); return; }
        var previous = _quietPrevious;
        if (GetForegroundWindow() == Hwnd && previous != 0 && IsWindow(previous) && IsWindowVisible(previous))
            SetForegroundWindow(previous);
        SetWindowPos(Hwnd, HwndBottom, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }

    private static bool IsOtherProcessWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != 0 && pid != (uint)Environment.ProcessId;
    }

    /// <summary>Called when a second copy starts (a normal launch; a --quiet launch never hands off): restore and bring
    /// this window to the front, ending any quiet guard. If Windows refuses the foreground, flash the taskbar button
    /// instead.</summary>
    public void BringToFront()
    {
        if (_quietOffScreen) return; // a snapshot window is never shown to the user
        EndQuiet();
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        AppWindow.Show();
        Activate();
        if (!SetForegroundWindow(Hwnd))
        {
            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = Hwnd,
                dwFlags = FlashwAll | FlashwTimerNoFg,
            };
            FlashWindowEx(ref info);
        }
    }

    /// <summary>Test switch for the error dialog: LLMFITWINDOWS_TEST_THROW=ui throws in a XAML event handler, =async
    /// throws from an async void method. Both must show the plain dialog and keep the app running.</summary>
    private static void ThrowIfTestAsked()
    {
        switch (Environment.GetEnvironmentVariable("LLMFITWINDOWS_TEST_THROW"))
        {
            case "ui":
                throw new InvalidOperationException("Test error from a XAML handler (LLMFITWINDOWS_TEST_THROW=ui).");
            case "async":
                ThrowLaterAsync();
                break;
        }
    }

    private static async void ThrowLaterAsync()
    {
        await Task.Delay(300);
        throw new InvalidOperationException("Test error from an async void method (LLMFITWINDOWS_TEST_THROW=async).");
    }

    private delegate void WinEventProc(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time);
    private const uint EventSystemForeground = 0x0003, WinEventOutOfContext = 0x0000, WinEventSkipOwnProcess = 0x0002;
    private static readonly nint HwndBottom = 1;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010;
    private const int GwlExStyle = -20;
    private const nint WsExNoActivate = 0x08000000;
    private const int SmXVirtualScreen = 76, SmYVirtualScreen = 77, SmCxVirtualScreen = 78;
    private const uint FlashwAll = 3, FlashwTimerNoFg = 12;

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public nint hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool FlashWindowEx(ref FLASHWINFO info);
}
