using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// Turns llmfit's terminal output into lines. llmfit's download redraws one line with <c>\r</c> and
/// <c>ESC[K</c> (llmfit-tui/src/main.rs, run_download), so a pipe sees one long line; bench prints
/// <c>\r  Run 2/3...</c> on stderr. This splitter ends a line at <c>\n</c>, <c>\r\n</c> or a lone <c>\r</c>, and
/// removes ANSI escape sequences. Text is kept otherwise unchanged. Not thread safe: one per stream.
/// </summary>
/// <param name="maxLineChars">The most characters kept of one line; the rest of a longer line is dropped.</param>
public sealed partial class TerminalLineSplitter(int maxLineChars = int.MaxValue)
{
    private readonly StringBuilder _line = new();
    private bool _pendingCr;
    private int _escape; // 0 none, 1 after ESC, 2 inside CSI

    /// <summary>Feeds decoded text; returns the lines it completed.</summary>
    public IReadOnlyList<string> Feed(ReadOnlySpan<char> text)
    {
        var done = new List<string>();
        foreach (var c in text)
        {
            if (_pendingCr)
            {
                _pendingCr = false;
                done.Add(Take());
                if (c == '\n') continue;
            }
            if (_escape == 1)
            {
                _escape = c == '[' ? 2 : 0;
                continue;
            }
            if (_escape == 2)
            {
                if (c is >= '@' and <= '~') _escape = 0; // the final byte of a CSI sequence
                continue;
            }
            switch (c)
            {
                case '\u001b': _escape = 1; break;
                case '\r': _pendingCr = true; break;
                case '\n': done.Add(Take()); break;
                default: if (_line.Length < maxLineChars) _line.Append(c); break;
            }
        }
        return done;
    }

    /// <summary>The unfinished last line when the stream ends, or null if there is none.</summary>
    public string? Flush()
    {
        if (_pendingCr)
        {
            _pendingCr = false;
            return Take();
        }
        return _line.Length > 0 ? Take() : null;
    }

    /// <summary><paramref name="text"/> without ANSI escape sequences; line breaks become spaces.</summary>
    public static string StripEscapes(string text)
    {
        var s = new TerminalLineSplitter();
        var parts = s.Feed(text).ToList();
        if (s.Flush() is { } last) parts.Add(last);
        return string.Join(" ", parts);
    }

    private string Take()
    {
        var s = _line.ToString();
        _line.Clear();
        return s;
    }
}

/// <summary>llmfit's download progress line: <c>  12.4% - Downloading 0.0/0.4 GB</c>.</summary>
/// <param name="PercentText">The percent exactly as llmfit printed it, for example "12.4".</param>
/// <param name="Percent">The same as a number, for a progress bar.</param>
/// <param name="Status">llmfit's status text after the dash.</param>
public sealed record DownloadProgress(string PercentText, double Percent, string Status);

/// <summary>Where a model started with <c>run</c> is running, from llmfit's own start line.</summary>
/// <param name="Server">True for <c>run --server</c> (llama-server), false for llama-cli chat.</param>
/// <param name="Port">The port llmfit passed to llama-server, as printed. Null for chat.</param>
/// <param name="ModelPath">The model file llmfit started.</param>
/// <param name="StartLine">llmfit's line exactly.</param>
public sealed record RunInfo(bool Server, string? Port, string ModelPath, string StartLine)
{
    /// <summary>llama-server's own "listening on" line, when it printed one.</summary>
    public string? ListeningLine { get; init; }
}

/// <summary>Reads the lines llmfit prints for long commands. Each method returns null for any other line.</summary>
public static partial class LongCommandText
{
    public static DownloadProgress? ParseProgress(string line)
    {
        var m = ProgressPattern().Match(line);
        if (!m.Success) return null;
        var text = m.Groups[1].Value;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)
            ? new DownloadProgress(text, p, m.Groups[2].Value)
            : null;
    }

    /// <summary>llmfit's <c>Starting llama-server on port N with PATH...</c> or <c>Running PATH with llama-cli...</c>.</summary>
    public static RunInfo? ParseRunStart(string line)
    {
        var s = ServerStartPattern().Match(line);
        if (s.Success) return new RunInfo(true, s.Groups[1].Value, s.Groups[2].Value, line.Trim());
        var c = CliStartPattern().Match(line);
        if (c.Success) return new RunInfo(false, null, c.Groups[1].Value, line.Trim());
        return null;
    }

    /// <summary>llama-server's own line saying where it listens (printed by llama.cpp, passed through by llmfit): any
    /// words, "listening on" and then an address or a port. llmfit's start line names the model file before the server
    /// runs, and the words can be in that path ("C:\listening on\a.gguf").</summary>
    public static bool IsListeningLine(string line) => ListeningPattern().IsMatch(line) && ParseRunStart(line) is null;

    /// <summary>The path in llmfit's <c>  Saved to: PATH</c> or <c>  Saved N shards to: DIR</c> line after a download.</summary>
    public static string? ParseSavedTo(string line)
    {
        var m = SavedToPattern().Match(line);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    [GeneratedRegex(@"^\s*(\d+(?:\.\d+)?)% - (.*)$")]
    private static partial Regex ProgressPattern();

    [GeneratedRegex(@"^Starting llama-server on port (\d+) with (.+)\.\.\.$")]
    private static partial Regex ServerStartPattern();

    [GeneratedRegex(@"^Running (.+) with llama-cli\.\.\.$")]
    private static partial Regex CliStartPattern();

    [GeneratedRegex(@"listening\s+on\s+(?:https?://[^\s/]|(?:\[[0-9a-f:]+\]|[\w.*-]+):\d|port\s+\d)", RegexOptions.IgnoreCase)]
    private static partial Regex ListeningPattern();

    [GeneratedRegex(@"^\s*Saved (?:\d+ shards )?to: (.+)$")]
    private static partial Regex SavedToPattern();
}
