using Bunit;
using Ducky.Blazor.Tests.Core;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Ducky.Blazor.Tests.Components;

// SPEC §11.1: a component's slice-typed Select or Watch, and DuckyComponent<TState>, are selections of the slice until the
// component or the selection is disposed (EffectContext.IsSelected, SliceSelected<TState>); Ducky#366.
public sealed class SliceSelectionTests : BunitContext
{
    private readonly SelectionProbe _probe = new();

    public SliceSelectionTests() =>
        Services.AddDucky(d => d.AddSlice<CounterSlice>().AddSlice<ItemsSlice>().AddEffect(_probe));

    private IStore Store => Services.GetRequiredService<IStore>();

    [Fact]
    public async Task SliceComponent_RenderThenDispose_SelectsThenReleases()
    {
        var first = Render<CounterView>();
        var second = Render<CounterView>();
        (await ProbeAsync()).ShouldBe((true, false));
        _probe.Opened.ShouldBe(1, "a second component selecting the slice does not dispatch again");

        await first.InvokeAsync(first.Instance.Dispose);
        (await ProbeAsync()).ShouldBe((true, false), "another component still selects it");
        await second.InvokeAsync(second.Instance.Dispose);
        (await ProbeAsync()).ShouldBe((false, false));

        Render<CounterView>();
        await ProbeAsync();
        _probe.Opened.ShouldBe(2);
    }

    [Fact]
    public async Task TypedSelectAndWatch_CountUntilEachIsDisposed()
    {
        var cut = Render<TypedSelections>();
        (await ProbeAsync()).ShouldBe((true, true));

        await cut.InvokeAsync(cut.Instance.Count.Dispose);
        (await ProbeAsync()).ShouldBe((false, true));
        cut.Instance.Count.Value.ShouldBe(0, "a disposed selection still reads");

        await cut.InvokeAsync(cut.Instance.Item.Dispose);
        (await ProbeAsync()).ShouldBe((false, false));
    }

    [Fact]
    public async Task LayoutTypedSelect_CountsUntilDisposed()
    {
        // CounterLayout selects Items through a slice-typed selector and Counter through a snapshot one.
        var cut = Render<CounterLayout>();
        (await ProbeAsync()).ShouldBe((false, true));

        await cut.InvokeAsync(cut.Instance.Dispose);
        (await ProbeAsync()).ShouldBe((false, false));
    }

    private async Task<(bool Counter, bool Items)> ProbeAsync()
    {
        Store.Dispatch(new Probe());
        await Store.WhenIdleAsync(Xunit.TestContext.Current.CancellationToken);
        return _probe.Last;
    }

    private sealed record Probe;

    private sealed class SelectionProbe : EffectGroup
    {
        public SelectionProbe()
        {
            On<SliceSelected<Counter>>((_, _, _) =>
            {
                Opened++;
                return Task.CompletedTask;
            });
            On<Probe>((_, context, _) =>
            {
                Last = (context.IsSelected<Counter>(), context.IsSelected<Items>());
                return Task.CompletedTask;
            });
        }

        public int Opened { get; private set; }

        public (bool Counter, bool Items) Last { get; private set; }
    }

    private sealed class TypedSelections : DuckyComponent
    {
        public Selection<int> Count { get; private set; } = null!;

        public Selection<string> Item { get; private set; } = null!;

        protected override void OnInitialized()
        {
            Count = Select((Counter counter) => counter.Value);
            Item = Watch((Items items) => items.Values[0], (_, _) => Task.CompletedTask);
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "typed");
    }
}
