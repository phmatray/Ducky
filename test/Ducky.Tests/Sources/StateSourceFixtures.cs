// Fixtures of StateSourceTests (SPEC §5.11).
namespace Ducky.Tests.StateSourceFixtures;

internal sealed record Projection(int N);

// No reducer for SourcePublished<Projection>: the built-in one replaces the state.
internal sealed class ProjectionSlice : Slice<Projection>
{
    protected override Projection Initial => new(-1);
}

internal sealed record Mirror(Projection? Value, bool Poisoned);

internal sealed record Poison(bool On);

// Maps the published value into its own state; throws while this store's state is poisoned.
internal sealed class MirrorSlice : Slice<Mirror>
{
    public MirrorSlice()
    {
        On<Poison>((state, action) => state with { Poisoned = action.On });
        On<SourcePublished<Projection>>((state, action) =>
            state.Poisoned ? throw new InvalidOperationException("poisoned") : state with { Value = action.Value });
    }

    protected override Mirror Initial => new(null, false);
}

internal sealed class DerivedSource : StateSource<Projection>;

// Shared by every store of a container: counts the SourcePublished reductions and can hold one in BeforeReduce.
internal sealed class Probe
{
    private int _reduced;

    public int Reduced => Volatile.Read(ref _reduced);

    public int? HoldOn { get; set; }

    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ManualResetEventSlim Release { get; } = new();

    public TaskCompletionSource InitRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<Type> Failures { get; } = [];

    public TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void CountReduced() => Interlocked.Increment(ref _reduced);
}

internal sealed class ProbeMiddleware(Probe probe) : Middleware
{
    public override void BeforeReduce(ActionContext context)
    {
        if (context.Action is SourcePublished<Projection> published && published.Value.N == probe.HoldOn)
        {
            probe.Entered.TrySetResult();
            probe.Release.Wait(TimeSpan.FromSeconds(30));
        }
    }

    public override void AfterReduce(ActionContext context)
    {
        if (context.Action is SourcePublished<Projection> && context.State != context.PreviousState)
        {
            probe.CountReduced();
        }

        if (context.Action is ReducerFailed failed)
        {
            lock (probe.Failures)
            {
                probe.Failures.Add(failed.Exception.GetType());
            }

            probe.Failed.TrySetResult();
        }
    }
}

// Holds the store's init until the probe releases it.
internal sealed class HoldInit(Probe probe) : Middleware
{
    public override ValueTask InitializeAsync(CancellationToken cancellationToken) => new(probe.InitRelease.Task);
}
