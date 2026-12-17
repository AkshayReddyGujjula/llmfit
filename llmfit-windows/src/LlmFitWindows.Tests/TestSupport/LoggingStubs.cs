// Minimal logging shapes for App source files linked into the test assembly, which has no logging package.
namespace Microsoft.Extensions.Logging;

public enum LogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5,
    None = 6,
}

public readonly record struct EventId(int Id, string? Name = null);

public interface ILogger
{
    IDisposable? BeginScope<TState>(TState state) where TState : notnull;
    bool IsEnabled(LogLevel logLevel);
    void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter);
}

public interface ILoggerProvider : IDisposable
{
    ILogger CreateLogger(string categoryName);
}

public static class LoggerExtensions
{
    public static void LogError(this ILogger logger, Exception? exception, string? message, params object?[] args) =>
        logger.Log(LogLevel.Error, default, message, exception, (m, _) => m ?? "");

    public static void LogError(this ILogger logger, string? message, params object?[] args) =>
        logger.LogError(null, message, args);

    public static void LogCritical(this ILogger logger, Exception? exception, string? message, params object?[] args) =>
        logger.Log(LogLevel.Critical, default, message, exception, (m, _) => m ?? "");
}
