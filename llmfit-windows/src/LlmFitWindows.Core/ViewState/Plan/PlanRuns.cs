namespace LlmFitWindows.Core.ViewState.Plan;

/// <summary>Tracks which result each section may publish on the UI thread.</summary>
public sealed class PlanRuns
{
    private readonly Request?[] _latest = new Request?[Enum.GetValues<PlanTab>().Length];
    private int _hardwareGeneration;

    public sealed record Request(PlanTab Tab, int HardwareGeneration, object? Options);

    public Request Begin(PlanTab tab, object? options = null)
    {
        var request = new Request(tab, _hardwareGeneration, options);
        _latest[(int)tab] = request;
        return request;
    }

    public bool IsLatest(Request request) =>
        request.HardwareGeneration == _hardwareGeneration && ReferenceEquals(request, _latest[(int)request.Tab]);

    public bool MayPublish(Request request, CancellationToken token) =>
        !token.IsCancellationRequested && IsLatest(request);

    public bool Matches(PlanTab tab, object? options = null) =>
        _latest[(int)tab] is { } request && Equals(request.Options, options);

    public void Invalidate(PlanTab tab) => _latest[(int)tab] = null;

    public void ChangeHardware()
    {
        _hardwareGeneration++;
        Array.Clear(_latest);
    }
}
