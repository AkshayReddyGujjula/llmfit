using Microsoft.Win32.SafeHandles;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>
/// Keeps the models that are in the target folder safe until the page knows what a download will write. llmfit puts a
/// finished file over an old one with the same name (providers.rs:1750). It names the file only a moment before it
/// starts, and a very small file could be finished before the app has stopped it. So each old file is held open in a way
/// that others can read it but Windows refuses to replace it.
/// </summary>
internal sealed class SavedModelsHold : IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<SafeFileHandle> _held = [];
    private readonly HashSet<string> _begun = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _models = new(StringComparer.OrdinalIgnoreCase);
    private string? _folder;
    private bool _over;

    /// <summary>Holds the GGUF files in the folder (<see cref="ModelFiles.OneSpelling"/>), except those that may be replaced. llmfit saves only into the folder
    /// itself. A folder that is not there, or a file that cannot be opened, is left out. May hang: see SlowFolder. After
    /// <see cref="Dispose"/> it holds nothing more.</summary>
    public void Take(string folder, IReadOnlySet<string> mayGo)
    {
        if (!Path.IsPathFullyQualified(folder)) return;
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                if (path.EndsWith(".gguf" + DownloadText.Unfinished, StringComparison.OrdinalIgnoreCase)) _begun.Add(path);
                if (!path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) continue;
                _models.Add(path);
                if (mayGo.Contains(path)) continue;
                SafeFileHandle handle;
                try { handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                lock (_gate)
                {
                    if (!_over)
                    {
                        _held.Add(handle);
                        continue;
                    }
                }
                handle.Dispose();
                return;
            }
            lock (_gate) _folder = folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    /// <summary>Whether this file was in the folder when the download started. Looks at the disk only for another folder, or
    /// one that could not be read.</summary>
    public bool WasThere(string path)
    {
        lock (_gate) if (_folder is not null && _folder.Equals(Path.GetDirectoryName(path), StringComparison.OrdinalIgnoreCase)) return _models.Contains(path);
        return File.Exists(path);
    }

    /// <summary>Deletes the unfinished file of a download that was stopped for a question. One that was there before the
    /// download stays.</summary>
    public void RemoveBegun(DownloadPlan plan)
    {
        lock (_gate)
            if (_folder is null || !_folder.Equals(plan.Folder, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var file in plan.Files)
        {
            var path = Path.Combine(_folder, file + DownloadText.Unfinished);
            if (_begun.Contains(path)) continue;
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _over = true;
            foreach (var handle in _held) handle.Dispose();
            _held.Clear();
        }
    }
}
