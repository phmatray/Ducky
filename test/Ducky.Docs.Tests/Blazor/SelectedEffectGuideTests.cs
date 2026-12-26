using Bunit;
using Ducky.Blazor;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Ducky.Docs.Tests.Blazor;

// The "Reading only while a page shows the slice" snippets of docs/guides/core/effects.md (Ducky#366).
public sealed class SelectedEffectGuideTests : BunitContext
{
    // The 1 s default fails on a saturated runner before the first check runs ("Check count: 0").
    public SelectedEffectGuideTests() => DefaultWaitTimeout = TimeSpan.FromSeconds(10);

    // The quick start's generated registration also registers JobsSlice, so DocsJson covers JobsState.
    public sealed record JobsState(bool Known, string? View);

    public sealed record Changed;

    public sealed record Read(string View);

    public sealed class JobsSlice : Slice<JobsState>
    {
        public JobsSlice() => On<Read>((_, read) => new JobsState(true, read.View));

        public override string Key => "jobs";

        protected override JobsState Initial => new(false, null);
    }

    // Non-normative: no read while nothing selects JobsState, a fresh read when a page starts selecting it, one read per
    // change while it does, and none again once it is gone.
    [Fact]
    public async Task ReadEffect_RunsOnlyWhileJobsPageSelectsTheSlice()
    {
        var view = new CountingView();
        Services.AddSingleton<App.IJobsView>(view);
        Services.AddDucky(d => d.AddSlice<JobsSlice>().AddEffect<App.JobsReadEffect>());
        var store = Services.GetRequiredService<IStore>();

        for (var i = 0; i < 100; i++)
        {
            store.Dispatch(new Changed());
        }

        await store.WhenIdleAsync(Xunit.TestContext.Current.CancellationToken);
        view.Reads.ShouldBe(0, "no component selects JobsState");

        var page = Render<App.JobsPage>();
        page.WaitForAssertion(() => page.Markup.ShouldBe("view 1"));

        store.Dispatch(new Changed());
        page.WaitForAssertion(() => page.Markup.ShouldBe("view 2"));

        await page.InvokeAsync(page.Instance.Dispose);
        store.Dispatch(new Changed());
        await store.WhenIdleAsync(Xunit.TestContext.Current.CancellationToken);
        view.Reads.ShouldBe(2);
    }

    private sealed class CountingView : App.IJobsView
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public async Task<string> ReadAsync(CancellationToken cancellationToken)
        {
            await Task.Yield(); // a real read answers later
            return $"view {Interlocked.Increment(ref _reads)}";
        }
    }

    private static class App
    {
        public interface IJobsView
        {
            Task<string> ReadAsync(CancellationToken cancellationToken);
        }

        #region selected-effect
        public sealed class JobsReadEffect : EffectGroup
        {
            public JobsReadEffect(IJobsView view)
            {
                // A change while no component selects JobsState is skipped: nothing on screen shows it.
                On<Changed>(
                    (_, context, ct) => context.IsSelected<JobsState>() ? ReadAsync(view, context, ct) : Task.CompletedTask,
                    Concurrency.Switch);

                // The first selection of JobsState opened: the slice may be stale, so read it again.
                On<SliceSelected<JobsState>>((_, context, ct) => ReadAsync(view, context, ct), Concurrency.Switch);
            }

            private static async Task ReadAsync(IJobsView view, EffectContext context, CancellationToken ct) =>
                await context.DispatchAsync(new Read(await view.ReadAsync(ct)));
        }
        #endregion

        #region selected-page
        // DuckyComponent<JobsState> selects the slice from its first render until it is disposed.
        public sealed class JobsPage : DuckyComponent<JobsState>
        {
            protected override void BuildRenderTree(RenderTreeBuilder builder) =>
                builder.AddContent(0, State.Known ? State.View : "loading");
        }
        #endregion
    }
}
