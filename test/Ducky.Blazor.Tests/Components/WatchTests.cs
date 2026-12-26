using Bunit;
using Ducky.Blazor.Tests.Core;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Ducky.Blazor.Tests.Components;

// SPEC §11.1 (DuckyComponent.Watch, #368); non-normative.
public sealed class WatchTests : BunitContext
{
    private const string WatchFailedMessage =
        "A component's Watch callback, its selector or comparer, or the re-render after it failed; later changes still call it back";

    private readonly FakeLogCollector _collector = new();

    public WatchTests()
    {
        // The 1 s default fails on a saturated runner before the first check runs ("Check count: 0").
        DefaultWaitTimeout = TimeSpan.FromSeconds(10);
        Services.AddDucky(d => d.AddSlice<CounterSlice>().AddSlice<ItemsSlice>());
        Services.AddSingleton<ILoggerFactory>(new LoggerFactory([new FakeLoggerProvider(_collector)]));
        Services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
    }

    private IStore Store => Services.GetRequiredService<IStore>();

    [Fact]
    public async Task Watch_ChangedValue_CallsBackOncePerChange()
    {
        // The baseline is the value at registration; each change calls back once, with the value last passed as current.
        var cut = Render<CountWatcher>();

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe([(0, 1), (1, 2)]);
        cut.Instance.Count.Value.ShouldBe(2);
        Logs().ShouldBeEmpty();
    }

    [Fact]
    public async Task Watch_EqualValue_NoCallback()
    {
        // A commit to another slice leaves the watched value equal: no callback, and no render.
        var cut = Render<CountWatcher>();
        var renders = cut.RenderCount;

        Store.Dispatch(new SetItem(0, "other slice"));
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBeEmpty();
        cut.RenderCount.ShouldBe(renders);
    }

    [Fact]
    public async Task Watch_SyncCallback_OneRenderAfterIt()
    {
        // The busy-button case on a watch-only component: a synchronous callback is followed by exactly one render, which
        // shows what it changed.
        var cut = Render<CountWatcher>();
        cut.Instance.Handler = (_, current) =>
        {
            cut.Instance.Shown = current;
            return Task.CompletedTask;
        };
        var renders = cut.RenderCount;

        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Markup.ShouldBe("1");
        cut.RenderCount.ShouldBe(renders + 1);
    }

    [Fact]
    public async Task Watch_SyncCallbackAndChangedSelection_OneRender()
    {
        // A synchronous callback shares the commit's one render with a selection that changed in the same commit.
        var cut = Render<SelectAndWatch>();
        var renders = cut.RenderCount;

        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Markup.ShouldBe("1 watched 1");
        cut.RenderCount.ShouldBe(renders + 1);
    }

    [Fact]
    public async Task Watch_EqualByCustomComparer_NoCallback()
    {
        // The comparer decides: by parity, 0 → 1 changes and 1 → 3 does not, so 3 → 4 reports 1 as the previous value.
        var cut = Render<CountWatcher>(p => p.Add(c => c.Comparer, new ParityComparer()));

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        await cut.InvokeAsync(() =>
        {
            Store.Dispatch(new Increment());
            Store.Dispatch(new Increment());
        });
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe([(0, 1), (1, 4)]);
    }

    [Fact]
    public async Task Watch_ChangeWhileCallbackRuns_NotConcurrent_ThenLatest()
    {
        // Two changes while the first callback runs: no second call until it completes, then one call with the latest value.
        var cut = Render<CountWatcher>();
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var gates = new Queue<Task>([first.Task, second.Task]);
        var running = 0;
        var maxRunning = 0;
        cut.Instance.Handler = async (_, _) =>
        {
            maxRunning = Math.Max(maxRunning, ++running);
            await gates.Dequeue();
            running--;
        };

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        cut.Instance.Calls.ShouldBe([(0, 1)]);

        await cut.InvokeAsync(first.SetResult);
        cut.WaitForAssertion(() => cut.Instance.Calls.ShouldBe([(0, 1), (1, 3)]));
        await cut.InvokeAsync(second.SetResult);
        cut.WaitForAssertion(() => running.ShouldBe(0));

        maxRunning.ShouldBe(1);
    }

    [Fact]
    public async Task Watch_AsyncCallback_NoRenderForChange_OneRenderAfterCompletion()
    {
        // A watch-only component: the change itself renders nothing, the completed async callback renders once.
        var cut = Render<CountWatcher>();
        var gate = new TaskCompletionSource();
        cut.Instance.Handler = async (_, current) =>
        {
            await gate.Task;
            cut.Instance.Shown = current;
        };
        var renders = cut.RenderCount;

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        cut.RenderCount.ShouldBe(renders);
        cut.Markup.ShouldBe("0");

        await cut.InvokeAsync(gate.SetResult);
        cut.WaitForAssertion(() => cut.Markup.ShouldBe("1"));
        await SettleAsync(cut);

        cut.RenderCount.ShouldBe(renders + 1);
    }

    public static TheoryData<string> Throws() => ["sync", "faulted at once", "faulted later"];

    [Theory]
    [MemberData(nameof(Throws))]
    public async Task Watch_ThrowingCallback_LoggedAndLaterChangesStillCalled(string how)
    {
        var cut = Render<CountWatcher>();
        var thrown = false;
        cut.Instance.Handler = (_, _) =>
        {
            if (thrown)
            {
                return Task.CompletedTask;
            }

            thrown = true;
            return how switch
            {
                "sync" => throw new InvalidOperationException("callback"),
                "faulted at once" => Task.FromException(new InvalidOperationException("callback")),
                _ => FailLaterAsync(),
            };
        };

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        cut.WaitForAssertion(() => Logs().ShouldNotBeEmpty());
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe([(0, 1), (1, 2)]);
        var log = Logs().ShouldHaveSingleItem();
        (log.Id.Id, log.Level, log.Message, log.Exception?.Message).ShouldBe((2004, LogLevel.Warning, WatchFailedMessage, "callback"));
    }

    [Fact]
    public async Task Watch_CancelledCallback_NotLogged()
    {
        var cut = Render<CountWatcher>();
        cut.Instance.Handler = (_, _) => Task.FromCanceled(new CancellationToken(canceled: true));

        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe([(0, 1)]);
        Logs().ShouldBeEmpty();
    }

    [Fact]
    public async Task Watch_SelectorThrows_LoggedAndLaterChangesStillCalled()
    {
        // A selector (or comparer) that throws in the check is logged; the baseline stays, and the next commit compares again.
        var cut = Render<CountWatcher>();
        cut.Instance.SelectorThrows = true;

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        cut.Instance.SelectorThrows = false;
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe([(0, 2)]);
        var log = Logs().ShouldHaveSingleItem();
        (log.Id.Id, log.Level, log.Exception?.Message).ShouldBe((2004, LogLevel.Warning, "selector"));
    }

    [Fact]
    public async Task Watch_AfterDispose_NoCallback()
    {
        var cut = Render<CountWatcher>();

        cut.Instance.Dispose();
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Watch_DisposedWhileCallbackRuns_NoRenderNoCallback(bool component)
    {
        // Disposed (the component, or the watch's selection) while a callback runs: its completion neither renders nor
        // checks the change that arrived meanwhile, and later commits call nothing.
        var cut = Render<CountWatcher>();
        var gate = new TaskCompletionSource();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cut.Instance.Handler = async (_, _) =>
        {
            await gate.Task;
            completed.SetResult();
        };
        var renders = cut.RenderCount;

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        if (component)
        {
            cut.Instance.Dispose();
        }
        else
        {
            cut.Instance.Count.Dispose();
        }

        await cut.InvokeAsync(gate.SetResult);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe([(0, 1)]);
        cut.RenderCount.ShouldBe(renders);
    }

    [Fact]
    public async Task Watch_CallbackDisposesOtherWatch_OtherNotCalled()
    {
        // A one-shot pattern: the first watch's callback disposes the second, registered after it, in the same commit.
        var cut = Render<TwoWatches>();

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        Store.Dispatch(new Increment());
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe(["first 1", "first 2"]);
    }

    [Fact]
    public void Watch_AfterFirstRender_Throws()
    {
        var cut = Render<CountWatcher>();

        var thrown = Should.Throw<InvalidOperationException>(() => cut.Instance.WatchNow());

        thrown.Message.ShouldBe(BlazorErrors.Format(BlazorErrors.SelectAfterFirstRender(typeof(CountWatcher))));
        thrown.Message.ShouldStartWith("DUCKY352: ");
    }

    [Fact]
    public void Watch_SelectorThrowsAtRegistration_ThrowsFromOnInitialized() =>
        Should.Throw<InvalidOperationException>(() => Render<ThrowsAtRegistration>()).Message.ShouldBe("baseline");

    [Fact]
    public void Watch_NullArguments_Throw()
    {
        var component = Render<NullWatches>().Instance;
        var layout = Render<NullWatchesLayout>().Instance;

        Should.Throw<ArgumentNullException>(component.WatchSnapshot).ParamName.ShouldBe("selector");
        Should.Throw<ArgumentNullException>(component.WatchState).ParamName.ShouldBe("selector");
        Should.Throw<ArgumentNullException>(component.WatchNoCallback).ParamName.ShouldBe("onChange");
        Should.Throw<ArgumentNullException>(layout.WatchSnapshot).ParamName.ShouldBe("selector");
        Should.Throw<ArgumentNullException>(layout.WatchState).ParamName.ShouldBe("selector");
    }

    [Fact]
    public async Task Layout_Watch_CallsBack()
    {
        // DuckyLayout has the same Watch overloads as DuckyComponent.
        var cut = Render<WatchingLayout>(p => p.Add(c => c.Body, (RenderFragment)(_ => { })));

        Store.Dispatch(new Increment());
        await SettleAsync(cut);
        Store.Dispatch(new SetItem(0, "z"));
        await SettleAsync(cut);

        cut.Instance.Calls.ShouldBe(["count 0→1", "item a→z"]);
        Should.Throw<InvalidOperationException>(() => cut.Instance.WatchNow()).Message
            .ShouldBe(BlazorErrors.Format(BlazorErrors.SelectAfterFirstRender(typeof(WatchingLayout))));
    }

    private IReadOnlyList<FakeLogRecord> Logs() =>
        [.. _collector.GetSnapshot().Where(record => record.Category == typeof(SubscriptionCore).FullName)];

    private static async Task FailLaterAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException("callback");
    }

    // The renderer runs work in order: a commit's check, posted before this, has run when it completes.
    private static Task SettleAsync<T>(IRenderedComponent<T> cut)
        where T : IComponent => cut.InvokeAsync(() => { });

    private sealed class ParityComparer : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x % 2 == y % 2;

        public int GetHashCode(int obj) => obj % 2;
    }
}

// Watches Counter.Value and selects nothing, so only Watch can re-render it; Shown is what it renders.
internal sealed class CountWatcher : DuckyComponent
{
    [Parameter]
    public IEqualityComparer<int>? Comparer { get; set; }

    public Selection<int> Count { get; private set; } = null!;

    public List<(int Previous, int Current)> Calls { get; } = [];

    public Func<int, int, Task> Handler { get; set; } = (_, _) => Task.CompletedTask;

    public bool SelectorThrows { get; set; }

    public int Shown { get; set; }

    public Selection<int> WatchNow() => Watch((Counter c) => c.Value, (_, _) => Task.CompletedTask);

    protected override void OnInitialized() => Count = Watch(
        state => SelectorThrows ? throw new InvalidOperationException("selector") : state.Get<Counter>().Value,
        (previous, current) =>
        {
            Calls.Add((previous, current));
            return Handler(previous, current);
        },
        Comparer);

    protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Shown);
}

// Selects and watches the same value; the callback records what it saw.
internal sealed class SelectAndWatch : DuckyComponent
{
    private Selection<int> _count = null!;
    private int _watched;

    protected override void OnInitialized()
    {
        _count = Select((Counter c) => c.Value);
        Watch((Counter c) => c.Value, (_, current) =>
        {
            _watched = current;
            return Task.CompletedTask;
        });
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, $"{_count.Value} watched {_watched}");
}

// The first watch disposes the second when it is called.
internal sealed class TwoWatches : DuckyComponent
{
    private Selection<int> _second = null!;

    public List<string> Calls { get; } = [];

    protected override void OnInitialized()
    {
        Watch((Counter c) => c.Value, (_, current) =>
        {
            Calls.Add($"first {current}");
            _second.Dispose();
            return Task.CompletedTask;
        });
        _second = Watch((Counter c) => c.Value, (_, current) =>
        {
            Calls.Add($"second {current}");
            return Task.CompletedTask;
        });
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
    }
}

internal sealed class WatchingLayout : DuckyLayout
{
    public List<string> Calls { get; } = [];

    public Selection<int> WatchNow() => Watch(state => state.Get<Counter>().Value, (_, _) => Task.CompletedTask);

    protected override void OnInitialized()
    {
        Watch(state => state.Get<Counter>().Value, (previous, current) =>
        {
            Calls.Add($"count {previous}→{current}");
            return Task.CompletedTask;
        });
        Watch((Items s) => s.Values[0], (previous, current) =>
        {
            Calls.Add($"item {previous}→{current}");
            return Task.CompletedTask;
        });
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
    }
}

internal sealed class ThrowsAtRegistration : DuckyComponent
{
    protected override void OnInitialized() =>
        Watch<int>(_ => throw new InvalidOperationException("baseline"), (_, _) => Task.CompletedTask);

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
    }
}

internal sealed class NullWatches : DuckyComponent
{
    public void WatchSnapshot() => Watch<int>(null!, (_, _) => Task.CompletedTask);

    public void WatchState() => Watch<Counter, int>(null!, (_, _) => Task.CompletedTask);

    public void WatchNoCallback() => Watch(state => state.Get<Counter>().Value, null!);

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
    }
}

internal sealed class NullWatchesLayout : DuckyLayout
{
    public void WatchSnapshot() => Watch<int>(null!, (_, _) => Task.CompletedTask);

    public void WatchState() => Watch<Counter, int>(null!, (_, _) => Task.CompletedTask);

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
    }
}
