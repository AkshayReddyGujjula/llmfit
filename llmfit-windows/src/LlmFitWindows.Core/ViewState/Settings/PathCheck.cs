using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>
/// Checks the path in one box of the Settings page without holding the window. Only the newest check of the box counts,
/// and only while its text is still there. Used from the UI thread.
/// </summary>
public sealed class PathCheck(SlowFolder folders, Func<string?, ValidationOutcome> validate, string noAnswer)
{
    public const string FolderNoAnswer = "This folder does not answer. Check the connection and save again.";
    public const string FileNoAnswer = "The folder of this file does not answer. Check the connection and save again.";

    private int _latest;

    /// <summary>A check that still waits no longer counts.</summary>
    public void Forget() => Interlocked.Increment(ref _latest);

    /// <summary>The outcome for the text in the box, or null when it no longer counts: then nothing may change. A blank
    /// text needs no check and is answered at once.</summary>
    public async Task<ValidationOutcome?> RunAsync(Func<string> textNow)
    {
        var mine = Interlocked.Increment(ref _latest);
        var text = textNow();
        if (string.IsNullOrWhiteSpace(text)) return ValidationOutcome.Ok(null);
        ValidationOutcome outcome;
        try { outcome = await folders.RunAsync(() => validate(text), noAnswer); } // back on the UI thread, to read the box
        catch (FolderNoAnswerException ex) { outcome = ValidationOutcome.Fail(ex.Message); }
        return mine == Volatile.Read(ref _latest) && textNow() == text ? outcome : null;
    }
}
