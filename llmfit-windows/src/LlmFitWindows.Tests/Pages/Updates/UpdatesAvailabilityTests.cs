using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Updates;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Updates;

/// <summary>The Updates page offers Update and Clear cache only while the shared long-task slot is free, whatever
/// holds it (a download, a benchmark or an hf-search), and follows the slot's BusyChanged signal.</summary>
[Collection(ProcessCollection.Name)]
public sealed class UpdatesAvailabilityTests
{
    private sealed record Network(bool IsAvailable = true) : INetworkStatus;

    private static UpdatesActions Ready(LlmFitCommandKind? busy) =>
        UpdatesAvailability.For(busy, engineReady: true, checking: false, confirmingClear: false, hasNetwork: true, cancelling: false);

    [Fact]
    public void FreeSlot_OffersBothCacheActions()
    {
        var actions = Ready(null);
        Assert.True(actions.CanUpdate);
        Assert.True(actions.CanClear);
        Assert.True(actions.CanCheckStatus);
        Assert.False(actions.ShowCancel);
        Assert.Null(actions.Reason);
    }

    [Theory]
    [InlineData(LlmFitCommandKind.HfSearch, "Another task is running (hf-search).")]
    [InlineData(LlmFitCommandKind.Download, "Another task is running (download).")]
    [InlineData(LlmFitCommandKind.Bench, "Another task is running (bench).")]
    [InlineData(LlmFitCommandKind.Run, "Another task is running (run).")]
    public void AnotherLongTask_BlocksBothCacheActions_WithThePlainReason(LlmFitCommandKind busy, string reason)
    {
        var actions = Ready(busy);
        Assert.False(actions.CanUpdate);
        Assert.False(actions.CanClear);
        Assert.True(actions.CanCheckStatus);
        Assert.False(actions.ShowCancel);
        Assert.Equal(reason, actions.Reason);
    }

    [Fact]
    public void OwnCacheCommand_ShowsCancelAndBlocksTheOthers()
    {
        var actions = Ready(LlmFitCommandKind.Update);
        Assert.False(actions.CanUpdate);
        Assert.False(actions.CanClear);
        Assert.False(actions.CanCheckStatus);
        Assert.True(actions.ShowCancel);
        Assert.True(actions.CanCancel);
        Assert.Equal(UpdatesAvailability.OwnCommandRunning, actions.Reason);

        var cancelling = UpdatesAvailability.For(LlmFitCommandKind.Update, true, false, false, true, cancelling: true);
        Assert.True(cancelling.ShowCancel);
        Assert.False(cancelling.CanCancel);
    }

    [Fact]
    public void Offline_StillOffersClearButNotUpdate()
    {
        var actions = UpdatesAvailability.For(null, true, false, false, hasNetwork: false, cancelling: false);
        Assert.False(actions.CanUpdate);
        Assert.True(actions.CanClear);
        Assert.Equal(UpdatesWorkflow.NoNetworkMessage, actions.Reason);
    }

    [Fact]
    public void NoEngineOrChecking_OffersNoCacheAction()
    {
        Assert.False(UpdatesAvailability.For(null, engineReady: false, false, false, true, false).CanClear);
        var checking = UpdatesAvailability.For(null, true, checking: true, false, true, false);
        Assert.False(checking.CanUpdate);
        Assert.False(checking.CanCheckStatus);
        Assert.Equal(UpdatesAvailability.Checking, checking.Reason);
    }

    [Fact]
    public async Task HeldHfSearch_IsSeenThroughBusyKind_AndBusyChangedFiresWhenItTakesAndFreesTheSlot()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network());
        var signals = 0;
        host.Long.BusyChanged += () => Interlocked.Increment(ref signals);

        using (var hold = host.Long.TryHold(LlmFitCommandKind.HfSearch, out var why))
        {
            Assert.NotNull(hold);
            Assert.Equal(LlmFitCommandKind.HfSearch, host.Long.BusyKind);
            Assert.True(Volatile.Read(ref signals) >= 1);

            var actions = Ready(host.Long.BusyKind);
            Assert.False(actions.CanUpdate);
            Assert.False(actions.CanClear);

            // Core refuses too, without starting llmfit.
            var update = await workflow.TryUpdateAsync(new());
            Assert.False(update.Started);
            var clear = await workflow.TryClearAsync();
            Assert.False(clear.Started);
        }

        Assert.Null(host.Long.BusyKind);
        Assert.True(Volatile.Read(ref signals) >= 2);
        Assert.True(Ready(host.Long.BusyKind).CanClear);
    }
}
