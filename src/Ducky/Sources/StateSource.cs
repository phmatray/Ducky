namespace Ducky;

/// <summary>
/// A value held outside every store, such as a server-side projection fed by background jobs, that each store registered
/// with <see cref="DuckyBuilder.AddStateSource{TState, TSource}"/> receives as <see cref="SourcePublished{TState}"/>.
/// Register it as a singleton: on Blazor Server every circuit's store then receives the same instance.
/// </summary>
/// <remarks>
/// <para>
/// A store receives the <see cref="Current"/> value when it initializes, then every later value. Values are passed by
/// reference, never copied or serialized, so publish immutable instances.
/// </para>
/// <para>
/// <see cref="Publish"/> never blocks and runs no reducer: each store reduces on a thread-pool thread, one value at a time.
/// When values arrive faster than a store reduces them, it skips to the latest (last writer wins), so a slow store never
/// slows the publisher or another store. A store stops receiving values as soon as its disposal begins.
/// </para>
/// </remarks>
/// <typeparam name="TState">The published value's type; a reference type, since change detection is by reference.</typeparam>
public class StateSource<TState>
    where TState : class
{
    private readonly Lock _gate = new();
    private Action[] _subscribers = [];
    private TState? _current;

    /// <summary>Gets the last published value; null until the first <see cref="Publish"/>.</summary>
    public TState? Current => Volatile.Read(ref _current);

    // The stores currently receiving values (one per live store that registered this source).
    internal int SubscriberCount => Volatile.Read(ref _subscribers).Length;

    /// <summary>
    /// Makes <paramref name="value"/> the <see cref="Current"/> value and notifies every subscribed store. It returns at
    /// once: the stores reduce it later, on thread-pool threads. Callable from any thread.
    /// </summary>
    /// <param name="value">The new value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public void Publish(TState value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Volatile.Write(ref _current, value);
        foreach (var notify in Volatile.Read(ref _subscribers))
        {
            notify();
        }
    }

    // Copy-on-write, so Publish reads the array without a lock. notify must never throw or block. Returns the unsubscribe.
    internal Action Subscribe(Action notify)
    {
        lock (_gate)
        {
            _subscribers = [.. _subscribers, notify];
        }

        return () =>
        {
            lock (_gate)
            {
                _subscribers = [.. _subscribers.Where(subscriber => !ReferenceEquals(subscriber, notify))];
            }
        };
    }
}

/// <summary>
/// The action a store receives for each value of a <see cref="StateSource{TState}"/>. The slice whose state type is
/// <typeparamref name="TState"/> takes <see cref="Value"/> as its new state, unless it handles this action itself with
/// <c>On&lt;SourcePublished&lt;TState&gt;&gt;</c>; any other slice may handle it to map the value into its own state.
/// </summary>
/// <typeparam name="TState">The published value's type.</typeparam>
/// <param name="Value">The published value, by reference.</param>
public sealed record SourcePublished<TState>(TState Value)
    where TState : class;
