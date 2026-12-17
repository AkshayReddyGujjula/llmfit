using LlmFitWindows.App.Launch;
using Microsoft.Extensions.Logging;

namespace LlmFitWindows.Tests.Shell;

/// <summary>Old log files are pruned again when a new day's log starts, not only on the first write of a process.</summary>
public sealed class FileLoggerRetentionTests
{
    [Fact]
    public void Old_logs_are_deleted_when_a_new_days_log_starts_while_the_app_stays_open()
    {
        var folder = Path.Combine(Path.GetTempPath(), "llmfit-log-retention-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            var now = new DateTimeOffset(2026, 1, 10, 23, 30, 0, TimeSpan.FromHours(2));
            using var provider = new FileLoggerProvider(folder, () => now);
            var keptOnDayOne = provider.FileFor(new DateOnly(2026, 1, 4));
            File.WriteAllText(keptOnDayOne, "still inside 7 days\n");
            var alreadyOld = provider.FileFor(new DateOnly(2026, 1, 3));
            File.WriteAllText(alreadyOld, "older than 7 days\n");

            provider.Write(LogLevel.Information, "Test", "day one line", null);
            Assert.True(File.Exists(provider.FileFor(new DateOnly(2026, 1, 10))));
            Assert.False(File.Exists(alreadyOld));
            Assert.True(File.Exists(keptOnDayOne));

            now = new DateTimeOffset(2026, 1, 11, 0, 5, 0, TimeSpan.FromHours(2));
            provider.Write(LogLevel.Information, "Test", "day two line", null);

            Assert.True(File.Exists(provider.FileFor(new DateOnly(2026, 1, 11))));
            Assert.False(File.Exists(keptOnDayOne));
            Assert.True(File.Exists(provider.FileFor(new DateOnly(2026, 1, 10))));
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { }
        }
    }
}
