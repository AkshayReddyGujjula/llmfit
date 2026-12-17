using System.Runtime.InteropServices;
using LlmFitWindows.App.Launch;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;

namespace LlmFitWindows.App;

/// <summary>Unexpected errors: logged with the full details, shown as a plain message with a Close button, never a
/// stack trace on screen. During --snapshot and --walk no dialog is shown: the error is logged and the exit code
/// becomes 2. Before the main window exists, <see cref="ReportFatal"/> shows the same words in a plain Windows task
/// dialog that needs no XAML, so a failed start never leaves a windowless process behind.</summary>
public static partial class ErrorReporter
{
    private static ILogger? _log;
    private static LaunchOptions _options = LaunchOptions.Empty;
    private static MainWindow? _window;
    private static Microsoft.UI.Dispatching.DispatcherQueue? _queue;
    private static int _dialogOpen;
    private static volatile bool _windowClosed;

    /// <summary>The plain error message: always true, and it names the log folder without the user name.</summary>
    public static string Message
    {
        get
        {
            var logsFolder = (App.Data ?? Program.Data)?.LogsFolder;
            return string.IsNullOrWhiteSpace(logsFolder)
                ? "Something went wrong. The app could not write its log this time."
                : ReportText.ErrorMessage(logsFolder, LauncherLink.LocalAppData,
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
    }

    /// <summary>Optional hook for the snapshot tool: called with every reported error.</summary>
    public static event Action<Exception, string>? Reported;

    /// <summary>Test stand-ins for the two plain dialogs: null calls Windows itself.</summary>
    internal static Func<int>? TaskDialogForTests = null;
    internal static Func<int>? MessageBoxForTests = null;

    /// <summary>Called first thing in Main, before XAML starts.</summary>
    internal static void Initialise(ILogger log, LaunchOptions options)
    {
        _log = log;
        _options = options;
    }

    /// <summary>After the window closed an error is only logged: a page that still waits for llmfit then often fails,
    /// and touching the closed window (<c>Window.Content</c>) ends the process with an access violation.</summary>
    internal static void AttachWindow(MainWindow window)
    {
        _window = window;
        _queue = window.DispatcherQueue; // another thread must not ask a closed window for it
        window.Closed += (_, _) => _windowClosed = true;
    }

    internal static bool IsHeadless => _options.IsSnapshot || _options.IsWalk || _options.AskedForTool;

    public static void Report(Exception ex, string where)
    {
        try { _log?.LogError(ex, "Unexpected error ({Where}).", where); } catch (Exception) { /* never throw from here */ }
        try { Reported?.Invoke(ex, where); } catch (Exception) { }

        if (IsHeadless)
        {
            App.ExitCode = 2;
            return;
        }
        if (_windowClosed) return;

        var (window, queue) = (_window, _queue);
        if (window is null || queue is null)
        {
            ShowPlainDialog();
            return;
        }
        queue.TryEnqueue(async () =>
        {
            if (_windowClosed) return;
            if (Interlocked.Exchange(ref _dialogOpen, 1) == 1) return; // one dialog at a time
            try
            {
                if (window.Content?.XamlRoot is null) return;
                var dialog = new ContentDialog
                {
                    XamlRoot = window.Content.XamlRoot,
                    Content = Message,
                    CloseButtonText = "Close",
                    DefaultButton = ContentDialogButton.Close,
                };
                await dialog.ShowAsync();
            }
            catch (Exception inner)
            {
                try { _log?.LogError(inner, "Could not show the error dialog."); } catch (Exception) { }
            }
            finally
            {
                Interlocked.Exchange(ref _dialogOpen, 0);
            }
        });
    }

    /// <summary>A failure that stops the app starting: logged, the plain message with Close (not in --snapshot or
    /// --walk), and exit code 2. The caller then ends the process.</summary>
    public static void ReportFatal(Exception ex, string where)
    {
        try { _log?.LogCritical(ex, "The app could not start or must stop ({Where}).", where); } catch (Exception) { }
        try { Reported?.Invoke(ex, where); } catch (Exception) { }
        App.ExitCode = 2;
        if (!IsHeadless) ShowPlainDialog();
    }

    /// <summary>Windows task dialog with a Close button; falls back to a message box when the task dialog fails or
    /// throws, and only to the log when the message box fails too. Blocks until closed and never throws.</summary>
    private static void ShowPlainDialog()
    {
        if (Interlocked.Exchange(ref _dialogOpen, 1) == 1) return;
        try
        {
            var shown = false;
            try
            {
                var hr = TaskDialogForTests is { } taskDialog
                    ? taskDialog()
                    : TaskDialog(0, 0, ProductInfo.ProductName, Message, null, TdcbfCloseButton, TdErrorIcon, out _);
                shown = hr >= 0;
            }
            catch (Exception ex)
            {
                LogPlainDialogError(ex);
            }
            if (shown) return;
            try
            {
                var result = MessageBoxForTests is { } messageBox
                    ? messageBox()
                    : MessageBoxW(0, Message, ProductInfo.ProductName, MbOk | MbIconError);
                if (result == 0) LogPlainDialogError(null);
            }
            catch (Exception ex)
            {
                LogPlainDialogError(ex);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _dialogOpen, 0);
        }
    }

    private static void LogPlainDialogError(Exception? ex)
    {
        try
        {
            if (ex is null) _log?.LogError("Could not show the plain error dialog.");
            else _log?.LogError(ex, "Could not show the plain error dialog.");
        }
        catch (Exception) { /* never throw from here */ }
    }

    /// <summary>A plain message before any window exists, for a start that ends on purpose. A message box and not the task
    /// dialog: after a wait of some seconds only this one can be told to open in front of the other windows. Blocks
    /// until closed.</summary>
    internal static void ShowStartMessage(string main, string more)
    {
        if (IsHeadless || _options.Quiet) return;
        _ = MessageBoxW(0, main + "\n\n" + more, ProductInfo.ProductName, MbOk | MbIconWarning | MbSetForeground | MbTopmost);
    }

    private const int TdcbfCloseButton = 0x0020;
    private static readonly nint TdErrorIcon = unchecked((nint)(ushort)0xFFFE); // MAKEINTRESOURCE(-2)
    private const uint MbOk = 0x0, MbIconError = 0x10, MbIconWarning = 0x30, MbSetForeground = 0x10000, MbTopmost = 0x40000;

    [LibraryImport("comctl32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int TaskDialog(nint hwndOwner, nint hInstance, string title, string mainInstruction,
        string? content, int buttons, nint icon, out int pressed);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string text, string caption, uint type);
}
