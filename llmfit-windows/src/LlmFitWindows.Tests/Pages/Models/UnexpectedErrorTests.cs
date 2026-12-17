using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.ViewState.Models;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>An error nobody expected in a call of Models or of a model's page ends in a state with a way to try again,
/// never in "checking" for good.</summary>
public sealed class UnexpectedErrorTests
{
    /// <summary>What a page keeps of one kind of call: a generation, a running flag and what it shows.</summary>
    private sealed class Calls
    {
        private int _gen;
        public bool Running;
        public string Shown = "";
        public int Logged;

        public Task Start(Task<string> answer, Action? draw = null)
        {
            var gen = ++_gen;
            Running = true;
            return GuardedCall.RunAsync(() => answer, () => gen == _gen, ended: () => Running = false,
                take: a => { draw?.Invoke(); Shown = a; }, failed: () => Shown = "failed", log: _ => Logged++);
        }
    }

    [Fact]
    public async Task An_error_ends_the_call_and_the_next_one_works()
    {
        var c = new Calls();
        await c.Start(Task.FromException<string>(new OverflowException("x")));
        Assert.Equal((false, "failed", 1), (c.Running, c.Shown, c.Logged));
        await c.Start(Task.FromResult("rows"));
        Assert.Equal((false, "rows", 1), (c.Running, c.Shown, c.Logged));
        await c.Start(Task.FromResult("more"), draw: () => throw new IndexOutOfRangeException());
        Assert.Equal((false, "failed", 2), (c.Running, c.Shown, c.Logged));
    }

    [Fact]
    public async Task An_older_call_never_ends_a_newer_one()
    {
        var c = new Calls();
        var old = new TaskCompletionSource<string>();
        var oldToo = new TaskCompletionSource<string>();
        var now = new TaskCompletionSource<string>();
        var first = c.Start(old.Task);
        var second = c.Start(oldToo.Task);
        var third = c.Start(now.Task);
        old.SetException(new OverflowException("x"));
        oldToo.SetResult("old rows");
        await first;
        await second;
        Assert.Equal((true, "", 1), (c.Running, c.Shown, c.Logged));
        now.SetResult("rows");
        await third;
        Assert.Equal((false, "rows"), (c.Running, c.Shown));
    }

    [Fact]
    public void Each_error_state_is_finished_and_says_how_to_try_again()
    {
        foreach (var load in new[] { ModelsLoad.UnexpectedSearch, ModelsLoad.UnexpectedPicks })
        {
            Assert.Equal(ModelsOutcome.Unexpected, load.Outcome);
            Assert.Contains("Refresh (F5)", load.Message, StringComparison.Ordinal);
        }
        Assert.True(PicksLoad.ShowsSection(new PicksLoad { Load = ModelsLoad.UnexpectedPicks }));

        var page = ModelDetailViewStateBuilder.Unexpected("m/x");
        Assert.Equal((ModelDetailStateKind.Error, "m/x", false), (page.Kind, page.RequestedModel, page.HasModel));
        Assert.EndsWith("Try again.", page.ErrorBody, StringComparison.Ordinal);
    }
}
