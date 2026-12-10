namespace Ducky;

/// <summary>
/// Observes and gates the actions a store processes. Register it with <see cref="DuckyBuilder.Use{TMiddleware}"/>: the
/// store creates it, owns it and disposes it.
/// </summary>
/// <remarks>
/// The store may call <see cref="BeforeReduce"/> and <see cref="AfterReduce"/> before this middleware's init has started
/// and concurrently with the asynchronous part of its init, so state shared between the hooks and init must be
/// thread-safe, and code that runs after the init token was cancelled must not restore or dispatch stale data.
/// </remarks>
public abstract partial class Middleware : IAsyncDisposable
{
    private DuckyStore? _store;

    /// <summary>Initializes a new instance of the <see cref="Middleware"/> class.</summary>
    protected Middleware()
    {
    }

    /// <summary>Gets the store this middleware belongs to.</summary>
    /// <exception cref="InvalidOperationException">The store has not attached itself yet (in the constructor).</exception>
    protected IStore Store => Attached;

    /// <summary>
    /// Gets how long the store waits for <see cref="DisposeAsync"/>: <see cref="DuckyBuilder.DisposeTimeout"/>, clamped to
    /// a bound <see cref="Task.WaitAsync(TimeSpan)"/> accepts (a negative value becomes zero). Bound any flush by it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The store has not attached itself yet (in the constructor).</exception>
    protected TimeSpan DisposeTimeout => Attached.Dispatcher.DisposeTimeout;

    // The store's dispatcher, for the core's own middleware (SourceFeed).
    internal Dispatcher StoreDispatcher => Attached.Dispatcher;

    private DuckyStore Attached => _store
        ?? throw new InvalidOperationException("The store attaches Store and DisposeTimeout after the constructor returns; use them from InitializeAsync or a hook.");

    /// <summary>
    /// Initializes this middleware. The store starts every middleware's init, in registration order and without awaiting
    /// between them, on its first use; user actions dispatched before every init finished wait in the init buffer.
    /// </summary>
    /// <param name="cancellationToken">Cancelled when init is aborted (the init timeout) or the store is disposed.</param>
    /// <returns>A task that completes when this middleware is initialized.</returns>
    /// <remarks>
    /// <para>
    /// The synchronous part (up to the first <see langword="await"/>) runs before the store's first use returns. Register
    /// on <paramref name="cancellationToken"/> there, and never block in it. A throw, synchronous or not, is logged and
    /// counts as a finished init.
    /// </para>
    /// <para>
    /// Use <see cref="DispatchSystem"/> here: awaiting <see cref="IDispatcher.DispatchAsync(object)"/> of a user action
    /// waits until <see cref="DuckyBuilder.InitTimeout"/>, because user actions are buffered until the store is ready.
    /// Likewise, awaiting <see cref="IStore.WhenIdleAsync"/> waits until the init timeout, because idle requires ready.
    /// </para>
    /// </remarks>
    public virtual ValueTask InitializeAsync(CancellationToken cancellationToken) => default;

    /// <summary>
    /// Decides whether an action is processed. Consulted only for <see cref="Origin.Local"/> and <see cref="Origin.Effect"/>
    /// actions, in registration order: the first <see langword="false"/> completes the action
    /// <see cref="DispatchResult.Vetoed"/>, and a throw completes it <see cref="DispatchResult.Failed"/>.
    /// </summary>
    /// <param name="context">The action, before the reduce.</param>
    /// <returns><see langword="false"/> to veto the action.</returns>
    public virtual bool MayDispatch(ActionContext context) => true;

    /// <summary>Runs before the reduce, in registration order. A throw fails the action and commits nothing.</summary>
    /// <param name="context">The action, before the reduce.</param>
    public virtual void BeforeReduce(ActionContext context)
    {
    }

    /// <summary>
    /// Runs after the reduce, in registration order, also for an action that failed in BeforeReduce or a reducer (it
    /// committed nothing: State equals PreviousState and ChangedKeys is empty). A throw is logged and the other middleware
    /// still run.
    /// </summary>
    /// <param name="context">The action, with the state after the reduce.</param>
    public virtual void AfterReduce(ActionContext context)
    {
    }

    /// <summary>
    /// Called once by the store's disposal, after its drain exited and after this middleware's own
    /// <see cref="InitializeAsync"/> ended, in reverse registration order. An init still running after
    /// <see cref="DisposeTimeout"/> delays only this call, which then runs when that init ends. The store waits for the
    /// returned task for at most <see cref="DisposeTimeout"/>, then logs a warning and disposes the next middleware. A throw
    /// is logged and the other middleware are still disposed.
    /// </summary>
    /// <returns>A task that completes when this middleware is disposed.</returns>
#pragma warning disable CA1816 // justification: the store owns middleware and calls DisposeAsync once; a derived finalizer is its own concern
    public virtual ValueTask DisposeAsync() => default;
#pragma warning restore CA1816

    // Called by the store when it creates this middleware, before any hook or init runs.
    internal void Attach(DuckyStore store) => _store = store;
}
