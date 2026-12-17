using LlmFitWindows.App;
using LlmFitWindows.App.Launch;
using Microsoft.Extensions.Logging;

namespace Microsoft.UI.Xaml.Controls
{
    public enum ContentDialogButton { None, Primary, Secondary, Close }
    public enum ContentDialogResult { None, Primary, Secondary }

    public sealed class ContentDialog
    {
        public object? XamlRoot { get; set; }
        public object? Content { get; set; }
        public string? CloseButtonText { get; set; }
        public ContentDialogButton DefaultButton { get; set; }
        public Task<ContentDialogResult> ShowAsync() => Task.FromResult(ContentDialogResult.None);
    }
}

namespace Microsoft.UI.Dispatching
{
    public sealed class DispatcherQueue
    {
        public bool TryEnqueue(Action callback) => false;
    }
}

namespace LlmFitWindows.App.Launch
{
    internal sealed record LaunchOptions
    {
        public static LaunchOptions Empty { get; } = new();
        public bool IsSnapshot { get; init; }
        public bool IsWalk { get; init; }
        public bool AskedForTool { get; init; }
        public bool Quiet { get; init; }
    }
}

namespace LlmFitWindows.App
{
    using LlmFitWindows.App.Launch;
    using LlmFitWindows.Core.Settings;
    using Microsoft.UI.Dispatching;

    internal static class App
    {
        public static DataFolder? Data { get; set; }
        public static int ExitCode { get; set; }
    }

    internal static class Program
    {
        public static DataFolder? Data { get; set; }
    }

    internal sealed class WindowContent
    {
        public object? XamlRoot { get; set; }
    }

    internal sealed class MainWindow
    {
        public DispatcherQueue DispatcherQueue { get; } = new();
        public WindowContent? Content { get; set; }
        public event Action<object?, object?>? Closed;
        public void RaiseClosed() => Closed?.Invoke(this, new object());
    }
}

namespace LlmFitWindows.Tests.Shell
{
    /// <summary>The plain startup error dialog falls back to a message box when the task dialog fails, and never
    /// throws when both fail.</summary>
    public sealed class ErrorReporterTests
    {
        [Fact]
        public void Failed_task_dialog_falls_back_to_a_message_box()
        {
            var log = new RecordingLogger();
            ErrorReporter.Initialise(log, LaunchOptions.Empty);
            ErrorReporter.TaskDialogForTests = () => unchecked((int)0x80004005);
            var boxes = 0;
            ErrorReporter.MessageBoxForTests = () => { boxes++; return 1; };
            try
            {
                ErrorReporter.ReportFatal(new InvalidOperationException("boom"), "test");
            }
            finally
            {
                ErrorReporter.TaskDialogForTests = null;
                ErrorReporter.MessageBoxForTests = null;
            }

            Assert.Equal(1, boxes);
            Assert.DoesNotContain(log.Messages, m => m.Contains("Could not show the plain error dialog.", StringComparison.Ordinal));
        }

        [Fact]
        public void Throwing_task_dialog_falls_back_and_failing_message_box_only_logs()
        {
            var log = new RecordingLogger();
            ErrorReporter.Initialise(log, LaunchOptions.Empty);
            ErrorReporter.TaskDialogForTests = () => throw new InvalidOperationException("no task dialog");
            var boxes = 0;
            ErrorReporter.MessageBoxForTests = () => { boxes++; throw new InvalidOperationException("no message box"); };
            Exception? thrown;
            try
            {
                thrown = Record.Exception(() => ErrorReporter.ReportFatal(new InvalidOperationException("boom"), "test"));
            }
            finally
            {
                ErrorReporter.TaskDialogForTests = null;
                ErrorReporter.MessageBoxForTests = null;
            }

            Assert.Null(thrown);
            Assert.Equal(1, boxes);
            Assert.Contains(log.Messages, m => m.Contains("Could not show the plain error dialog.", StringComparison.Ordinal));
        }

        [Fact]
        public void Message_box_failure_return_only_logs()
        {
            var log = new RecordingLogger();
            ErrorReporter.Initialise(log, LaunchOptions.Empty);
            ErrorReporter.TaskDialogForTests = () => unchecked((int)0x80004005);
            ErrorReporter.MessageBoxForTests = () => 0;
            Exception? thrown;
            try
            {
                thrown = Record.Exception(() => ErrorReporter.ReportFatal(new InvalidOperationException("boom"), "test"));
            }
            finally
            {
                ErrorReporter.TaskDialogForTests = null;
                ErrorReporter.MessageBoxForTests = null;
            }

            Assert.Null(thrown);
            Assert.Contains(log.Messages, m => m.Contains("Could not show the plain error dialog.", StringComparison.Ordinal));
        }

        private sealed class RecordingLogger : ILogger
        {
            public List<string> Messages { get; } = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (Messages) Messages.Add(formatter(state, exception));
            }
        }
    }
}
