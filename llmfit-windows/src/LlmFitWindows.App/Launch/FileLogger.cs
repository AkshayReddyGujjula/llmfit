using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace LlmFitWindows.App.Launch;

/// <summary>Writes logs\app-YYYYMMDD.log in the data folder and keeps 7 days. The folder is made on the first line,
/// not before. Several processes may share one data folder (the walk), so lines are appended with shared access under
/// a named mutex. A failed write is dropped: logging never stops the app.</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    public const int KeepDays = 7;
    private const string Prefix = "app-";

    private readonly string _folder;
    private readonly object _lock = new();
    private readonly Mutex? _crossProcess;
    private readonly Func<DateTimeOffset> _now;
    private bool _disposed;
    private DateOnly? _prunedDay;

    public FileLoggerProvider(string logsFolder)
        : this(logsFolder, null)
    {
    }

    internal FileLoggerProvider(string logsFolder, Func<DateTimeOffset>? now)
    {
        _folder = Path.GetFullPath(logsFolder);
        _now = now ?? (() => DateTimeOffset.Now);
        try
        {
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(_folder.ToUpperInvariant())))[..16];
            _crossProcess = new Mutex(false, $@"Local\LlmFitWindows.Log.{key}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            _crossProcess = null;
        }
    }

    public string FileFor(DateOnly day) =>
        Path.Combine(_folder, Prefix + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

    public ILogger CreateLogger(string categoryName)
    {
        var i = categoryName.LastIndexOf('.');
        return new FileLogger(this, i >= 0 ? categoryName[(i + 1)..] : categoryName);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _crossProcess?.Dispose();
        }
    }

    private void DeleteOldLogs(DateOnly today)
    {
        try
        {
            var oldest = today.AddDays(-(KeepDays - 1));
            foreach (var f in Directory.EnumerateFiles(_folder, Prefix + "*.log"))
            {
                var stem = Path.GetFileNameWithoutExtension(f)[Prefix.Length..];
                if (DateOnly.TryParseExact(stem, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day < oldest)
                    File.Delete(f);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal void Write(LogLevel level, string category, string message, Exception? ex)
    {
        if (level < LogLevel.Information || level == LogLevel.None) return;
        var now = _now();
        var sb = new StringBuilder()
            .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(" [").Append(level switch
            {
                LogLevel.Information => "INF", LogLevel.Warning => "WRN", LogLevel.Error => "ERR", _ => "CRT",
            }).Append("] ").Append(category).Append(": ").Append(message);
        if (ex is not null) sb.AppendLine().Append(ex); // the stack trace goes to the log only, never on screen
        sb.AppendLine();
        lock (_lock)
        {
            var locked = false;
            try
            {
                try { locked = !_disposed && (_crossProcess?.WaitOne(TimeSpan.FromSeconds(2)) ?? false); }
                catch (AbandonedMutexException) { locked = true; }
                catch (ObjectDisposedException) { locked = false; }
                Directory.CreateDirectory(_folder);
                var today = DateOnly.FromDateTime(now.Date);
                if (_prunedDay != today) { _prunedDay = today; DeleteOldLogs(today); }
                using var fs = new FileStream(FileFor(today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                var bytes = Encoding.UTF8.GetBytes(sb.ToString());
                fs.Write(bytes, 0, bytes.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally
            {
                if (locked) try { _crossProcess!.ReleaseMutex(); } catch (Exception e) when (e is ApplicationException or ObjectDisposedException) { }
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            provider.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
