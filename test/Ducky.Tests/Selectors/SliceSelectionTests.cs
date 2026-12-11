using Ducky.Tests.EffectFixtures;
using Ducky.Tests.SelectorFixtures;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ducky.Tests;

// SPEC §5.2 (StoreExtensions.Select counts as a selection of its slice), §5.5 (EffectContext.IsSelected), §5.7
// (SliceSelected<TState>); Ducky#366.
public sealed class SliceSelectionTests
{
    [Fact]
    public async Task TypedSelect_FirstOpens_DispatchesSliceSelectedOnce()
    {
        var opened = 0;
        var effect = new Handler<SliceSelected<A>>((_, _, _) =>
        {
            opened++;
            return Task.CompletedTask;
        });
        await using var store = new DuckyStore([new ASlice(), new ESlice()], NullLogger.Instance, effects: () => [(effect, false)]);
        var token = TestContext.Current.CancellationToken;

        var first = store.Select((A a) => a.Value);
        var second = store.Select((A a) => a.Value, _ => { });
        await store.WhenIdleAsync(token);
        opened.ShouldBe(1, "only the first open selection of A dispatches it");

        first.Dispose();
        second.Dispose();
        second.Dispose(); // idempotent: the count can't go below zero, or the next open would not dispatch
        using var third = store.Select((A a) => a.Value);
        await store.WhenIdleAsync(token);
        opened.ShouldBe(2, "the last close and the next open dispatch again");
        third.Value.ShouldBe(0);
    }

    [Fact]
    public async Task EffectContext_IsSelected_TrueOnlyWhileTypedSelectionOpen()
    {
        List<bool> seen = [];
        var effect = new Handler<SetE>((_, context, _) =>
        {
            seen.Add(context.IsSelected<A>());
            return Task.CompletedTask;
        });
        await using var store = new DuckyStore([new ASlice(), new ESlice()], NullLogger.Instance, effects: () => [(effect, false)]);
        var token = TestContext.Current.CancellationToken;

        store.Dispatch(new SetE(1));
        using (store.Select(s => s.Get<A>().Value))
        {
            // A snapshot selector names no slice, so it is not a selection of A.
            store.Dispatch(new SetE(2));
        }

        var selection = store.Select((A a) => a.Value);
        store.Dispatch(new SetE(3));
        selection.Dispose();
        store.Dispatch(new SetE(4));
        await store.WhenIdleAsync(token);

        seen.ShouldBe([false, false, true, false]);
    }

    [Fact]
    public async Task EffectContext_IsSelected_UnregisteredState_ThrowsDucky350()
    {
        Exception? thrown = null;
        var effect = new Handler<SetE>((_, context, _) =>
        {
            thrown = Should.Throw<DuckyConfigurationException>(() => context.IsSelected<B>());
            return Task.CompletedTask;
        });
        await using var store = new DuckyStore([new ESlice()], NullLogger.Instance, effects: () => [(effect, false)]);

        store.Dispatch(new SetE(1));
        await store.WhenIdleAsync(TestContext.Current.CancellationToken);

        thrown.ShouldBeOfType<DuckyConfigurationException>().Errors.Single().Code.ShouldBe("DUCKY350");
    }

    // Non-normative: with no slice to count, the selection is only a selection; reading it throws DUCKY350, as before.
    [Fact]
    public async Task TypedSelect_UnregisteredState_SelectsWithoutCounting()
    {
        await using var store = new DuckyStore([new ESlice()], NullLogger.Instance);

        var selection = store.Select((B b) => b.Value);

        Should.Throw<DuckyConfigurationException>(() => selection.Value).Errors.Single().Code.ShouldBe("DUCKY350");
        selection.Dispose();
    }

    // Additive: a store where no effect or slice handles SliceSelected<A> processes no new action.
    [Fact]
    public async Task TypedSelect_NobodyHandlesIt_DispatchesNothing()
    {
        await using var store = new DuckyStore([new ASlice()], NullLogger.Instance);
        List<object> processed = [];
        store.Dispatcher.BeforeProcessHook = processed.Add;

        using var selection = store.Select((A a) => a.Value);
        await store.WhenIdleAsync(TestContext.Current.CancellationToken);

        processed.ShouldHaveSingleItem().ShouldBeOfType<StoreInitialized>();
    }

    [Fact]
    public async Task TypedSelect_SliceHandlesIt_Dispatches()
    {
        await using var store = new DuckyStore([new ASlice(), new OpensSlice()], NullLogger.Instance);

        using var selection = store.Select((A a) => a.Value);
        await store.WhenIdleAsync(TestContext.Current.CancellationToken);

        store.State.Get<Opens>().Count.ShouldBe(1);
    }

    // Non-normative: a store disposed before its first use never built its effects, so it dispatches nothing.
    [Fact]
    public async Task TypedSelect_DisposedStore_DispatchesNothing()
    {
        var store = new DuckyStore([new ASlice(), new OpensSlice()], NullLogger.Instance);
        await store.DisposeAsync();

        using var selection = store.Select((A a) => a.Value);

        selection.Value.ShouldBe(0);
        store.State.Get<Opens>().Count.ShouldBe(0);
    }

    private sealed record Opens(int Count);

    private sealed class OpensSlice : Slice<Opens>
    {
        public OpensSlice() => On<SliceSelected<A>>(opens => opens with { Count = opens.Count + 1 });

        protected override Opens Initial => new(0);
    }
}
