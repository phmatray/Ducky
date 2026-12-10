namespace Ducky;

// Feeds one store from a StateSource (AddStateSource, SPEC §5.11). It subscribes before it reads Current, so a value
// published from then on is never lost. _pending counts the notifications not yet looked at: the one loop that turned it
// from 0 to 1 keeps one SourcePublished queued or in flight at a time and re-reads Current after each, so a burst
// coalesces to its last value. The publisher only increments and queues a work item: it never drains, never blocks.
internal sealed class SourceFeed<TState>(StateSource<TState> source) : Middleware
    where TState : class
{
    private int _pending;
    private TState? _pushed;

    public override ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        // Released as soon as disposal begins (the lifetime, not this init token, which an init timeout also cancels).
        var unsubscribe = source.Subscribe(Schedule);
        StoreDispatcher.Lifetime.UnsafeRegister(static unsubscribe => ((Action)unsubscribe!)(), unsubscribe);

        // The current value, inline on the initializing caller, so it is reduced before StoreInitialized; unless a value
        // published since the subscription already queued the loop.
        if (Interlocked.Increment(ref _pending) == 1)
        {
            _ = PushAsync();
        }

        return default;
    }

    // Publisher thread.
    private void Schedule()
    {
        if (Interlocked.Increment(ref _pending) == 1)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static feed => _ = feed.PushAsync(), this, preferLocal: false);
        }
    }

    // The only loop of this feed (_pending is above 0 while it runs). A dispatch never faults, so neither does this.
    private async Task PushAsync()
    {
        var dispatcher = StoreDispatcher;
        int seen;
        do
        {
            seen = Volatile.Read(ref _pending);
            if (dispatcher.Lifetime.IsCancellationRequested)
            {
                return;
            }

            if (source.Current is { } value && !ReferenceEquals(value, _pushed))
            {
                _pushed = value;
                var completion = new TaskCompletionSource<DispatchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                dispatcher.Enqueue(dispatcher.NewPending(new SourcePublished<TState>(value), Origin.System, completion));
                await completion.Task.ConfigureAwait(false);
            }
        }
        while (Interlocked.Add(ref _pending, -seen) != 0);
    }
}
