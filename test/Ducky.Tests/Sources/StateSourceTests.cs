using Ducky.Tests.StateSourceFixtures;
using Microsoft.Extensions.DependencyInjection;

namespace Ducky.Tests;

// SPEC §5.11: a singleton StateSource feeds every store, each scope standing for one Blazor Server circuit.
public sealed class StateSourceTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    private static ServiceProvider Provider(Action<DuckyBuilder>? configure = null) =>
        new ServiceCollection()
            .AddSingleton<Probe>()
            .AddDucky(d =>
            {
                d.AddSlice<ProjectionSlice>().AddSlice<MirrorSlice>().Use<ProbeMiddleware>().AddStateSource<Projection>();
                configure?.Invoke(d);
            })
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    // Completes once the store's ProjectionSlice holds expected (by reference); a commit racing the subscription is not missed.
    private static async Task Reaches(IStore store, Projection expected)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var selection = store.Select(s => s.Get<Projection>(), value =>
        {
            if (ReferenceEquals(value, expected))
            {
                reached.TrySetResult();
            }
        });
        if (ReferenceEquals(selection.Value, expected))
        {
            return;
        }

        await reached.Task.WaitAsync(_timeout, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StateSource_ValuePublishedBeforeInit_ReducedBeforeStoreInitializedCompletes()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var before = new Projection(1);
        source.Publish(before);
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();

        await store.InitializeAsync(TestContext.Current.CancellationToken);

        // Pushed inline by the feed's init: no thread hop, nothing lost between the subscription and the first read.
        store.State.Get<Projection>().ShouldBeSameAs(before);
        store.State.Get<Mirror>().Value.ShouldBeSameAs(before);
    }

    [Fact]
    public async Task StateSource_ValuePublishedDuringInit_Reaches()
    {
        await using var provider = Provider(d => d.Use<HoldInit>());
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var probe = provider.GetRequiredService<Probe>();
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        var initialized = store.InitializeAsync(TestContext.Current.CancellationToken);
        var during = new Projection(2);

        source.Publish(during);
        await Reaches(store, during);

        // A system action is reduced while the init is still held: the value is there before StoreInitialized.
        initialized.IsCompleted.ShouldBeFalse();
        probe.InitRelease.SetResult();
        await initialized;
        store.State.Get<Projection>().ShouldBeSameAs(during);
    }

    [Fact]
    public async Task StateSource_ValuePublishedAfterInit_Reaches()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        store.State.Get<Projection>().N.ShouldBe(-1); // nothing published yet: the slice keeps its initial state

        var after = new Projection(3);
        source.Publish(after);

        await Reaches(store, after);
        store.State.Get<Mirror>().Value.ShouldBeSameAs(after);
    }

    [Fact]
    public async Task StateSource_ManyStores_AllReceiveTheSameReference()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var scopes = Enumerable.Range(0, 8).Select(_ => provider.CreateAsyncScope()).ToList();
        var stores = scopes.Select(scope => scope.ServiceProvider.GetRequiredService<IStore>()).ToList();
        foreach (var store in stores)
        {
            await store.InitializeAsync(TestContext.Current.CancellationToken);
        }

        var value = new Projection(4);
        source.Publish(value);

        foreach (var store in stores)
        {
            await Reaches(store, value);
        }

        source.SubscriberCount.ShouldBe(8);
        foreach (var scope in scopes)
        {
            await scope.DisposeAsync();
        }
    }

    [Fact]
    public async Task StateSource_DisposedStore_ReceivesNothingAndHoldsNoSubscription()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var probe = provider.GetRequiredService<Probe>();
        var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        source.SubscriberCount.ShouldBe(1);

        await scope.DisposeAsync();
        source.SubscriberCount.ShouldBe(0);
        source.Publish(new Projection(5)); // no subscriber left: nothing is scheduled for the disposed store

        store.State.Get<Projection>().N.ShouldBe(-1);
        probe.Reduced.ShouldBe(0);
    }

    // A value published while a push is held in the store is never dispatched once its disposal began.
    [Fact]
    public async Task StateSource_PublishedWhileDisposing_NeverDispatched()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var probe = provider.GetRequiredService<Probe>();
        probe.HoldOn = 1;
        var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        source.Publish(new Projection(1));
        await probe.Entered.Task.WaitAsync(_timeout, TestContext.Current.CancellationToken);
        source.Publish(new Projection(2));

        var disposal = scope.DisposeAsync().AsTask();
        source.SubscriberCount.ShouldBe(0); // released when disposal begins, before the held drain ends
        probe.Release.Set();
        await disposal.WaitAsync(_timeout, TestContext.Current.CancellationToken);

        probe.Reduced.ShouldBe(1);
        store.State.Get<Projection>().N.ShouldBe(1);
    }

    [Fact]
    public async Task StateSource_BurstOfPublishes_CoalescesToTheLastValue()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var probe = provider.GetRequiredService<Probe>();
        probe.HoldOn = 1;
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync(TestContext.Current.CancellationToken);

        source.Publish(new Projection(1));
        await probe.Entered.Task.WaitAsync(_timeout, TestContext.Current.CancellationToken);
        var last = new Projection(1000);
        for (var n = 2; n < 1000; n++)
        {
            source.Publish(new Projection(n)); // the publisher never waits for the held store
        }

        source.Publish(last);
        probe.Release.Set();
        await Reaches(store, last);
        await store.WhenIdleAsync(TestContext.Current.CancellationToken);

        // The held value, then the latest: the 998 in between are skipped.
        probe.Reduced.ShouldBe(2);
    }

    [Fact]
    public async Task StateSource_SameReferenceTwice_DispatchedOnce()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var probe = provider.GetRequiredService<Probe>();
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        var value = new Projection(6);

        source.Publish(value);
        await Reaches(store, value);
        source.Publish(value);
        var next = new Projection(7);
        source.Publish(next);
        await Reaches(store, next);

        probe.Reduced.ShouldBe(2);
    }

    [Fact]
    public async Task StateSource_ThrowingReducerInOneStore_PublisherAndOtherStoresUnaffected()
    {
        await using var provider = Provider();
        var source = provider.GetRequiredService<StateSource<Projection>>();
        var probe = provider.GetRequiredService<Probe>();
        await using var faulty = provider.CreateAsyncScope();
        await using var healthy = provider.CreateAsyncScope();
        var bad = faulty.ServiceProvider.GetRequiredService<IStore>();
        var good = healthy.ServiceProvider.GetRequiredService<IStore>();
        await good.InitializeAsync(TestContext.Current.CancellationToken);
        (await bad.DispatchAsync(new Poison(true))).ShouldBe(DispatchResult.Reduced);

        var first = new Projection(8);
        source.Publish(first); // never throws, whatever a store's reducer does
        await Reaches(good, first);
        await bad.WhenIdleAsync(TestContext.Current.CancellationToken);
        await probe.Failed.Task.WaitAsync(_timeout, TestContext.Current.CancellationToken);

        // The failed action commits nothing in the faulty store: neither slice moved.
        bad.State.Get<Projection>().N.ShouldBe(-1);
        bad.State.Get<Mirror>().Value.ShouldBeNull();
        probe.Failures.ShouldBe([typeof(InvalidOperationException)]);
        good.State.Get<Mirror>().Value.ShouldBeSameAs(first);

        // The faulty store keeps its subscription and takes the next value once it recovers.
        await bad.DispatchAsync(new Poison(false));
        var second = new Projection(9);
        source.Publish(second);
        await Reaches(bad, second);
        await Reaches(good, second);
        bad.State.Get<Mirror>().Value.ShouldBeSameAs(second);
    }

    [Fact]
    public async Task AddStateSource_DerivedSource_IsTheSingletonBehindStateSource()
    {
        await using var provider = new ServiceCollection()
            .AddDucky(d => d.AddSlice<ProjectionSlice>().AddStateSource<Projection, DerivedSource>().AddStateSource<Projection, DerivedSource>())
            .BuildServiceProvider();
        var derived = provider.GetRequiredService<DerivedSource>();
        provider.GetRequiredService<StateSource<Projection>>().ShouldBeSameAs(derived);
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync(TestContext.Current.CancellationToken);

        var value = new Projection(10);
        derived.Publish(value);

        await Reaches(store, value);
        derived.SubscriberCount.ShouldBe(1); // a second AddStateSource adds no second feed
    }

    [Fact]
    public async Task AddStateSource_SourceRegisteredByTheApp_IsKept()
    {
        var mine = new StateSource<Projection>();
        await using var provider = new ServiceCollection()
            .AddSingleton(mine)
            .AddDucky(d => d.AddSlice<ProjectionSlice>().AddStateSource<Projection>())
            .BuildServiceProvider();

        provider.GetRequiredService<StateSource<Projection>>().ShouldBeSameAs(mine);
    }

    [Fact]
    public void Publish_Null_Throws()
    {
        var source = new StateSource<Projection>();

        Should.Throw<ArgumentNullException>(() => source.Publish(null!));
        source.Current.ShouldBeNull();
    }
}
