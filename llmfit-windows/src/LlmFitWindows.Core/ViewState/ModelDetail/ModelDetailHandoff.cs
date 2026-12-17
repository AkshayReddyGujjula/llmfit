namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>Action requested from Model detail when navigating to Get models.</summary>
public enum ModelHandoffAction
{
    Download,
    Run,
    /// <summary>Search Hugging Face for a GGUF version of the model. Fills no other box.</summary>
    FindGguf,
}

/// <summary>Pending request passed from Model detail to Get models.</summary>
public sealed record ModelHandoffRequest(
    string ModelName,
    ModelHandoffAction Action,
    string? Repo = null,
    string? Quant = null);

/// <summary>Holds the latest Model detail to Get models handoff until Get models consumes it.</summary>
public static class ModelDetailHandoff
{
    private static readonly Lock Gate = new();
    private static ModelHandoffRequest? _pending;

    public static void Set(ModelHandoffRequest request)
    {
        lock (Gate) _pending = request;
    }

    public static ModelHandoffRequest? Peek()
    {
        lock (Gate) return _pending;
    }

    public static ModelHandoffRequest? Take()
    {
        lock (Gate)
        {
            var r = _pending;
            _pending = null;
            return r;
        }
    }
}
