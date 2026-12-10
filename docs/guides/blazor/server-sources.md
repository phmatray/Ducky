# Feeding circuits from the server

On Blazor Server each circuit has its own store (ADR-0025), and code outside a circuit, such as a hosted service or a background job, resolves a different, empty store. When the server owns the data, keep it in one singleton `StateSource<TState>` and let every circuit's store receive it: pages then render from selectors only.

```text
background service ──Publish──▶ StateSource<TState> (singleton) ──▶ each circuit's store ──▶ components' selectors
```

## The state and its slice

The published value is an immutable record. The slice whose state type is that record takes each value as its new state; it needs no reducer for it:

[!code-csharp[](../../../test/Ducky.Docs.Tests/Blazor/ServerSourcesGuideTests.cs#source-state)]

## Registering the source

`AddStateSource<TState>()` registers `StateSource<TState>` as a singleton (unless you registered it yourself) and feeds every store from it:

[!code-csharp[](../../../test/Ducky.Docs.Tests/Blazor/ServerSourcesGuideTests.cs#source-registration)]

Your own projection can be the source: derive it from `StateSource<TState>` and register it with `AddStateSource<TState, TSource>()`; `StateSource<TState>` then resolves to it.

## Publishing

Anything that can resolve the singleton publishes, from any thread:

[!code-csharp[](../../../test/Ducky.Docs.Tests/Blazor/ServerSourcesGuideTests.cs#source-publisher)]

Components read the slice like any other, with `DuckyComponent<TState>` or `Select`, and re-render when it changes.

## What a store receives

- **The current value first.** A store subscribes when it initializes, then reads `Current`, so a value published in between is never lost. That first value is reduced before `StoreInitialized`, so the prerendered page already shows it. Until the first `Publish`, `Current` is null and the slice keeps its initial state.
- **The same instance.** Values are passed by reference, never copied or serialized: every circuit holds the very record you published.
- **Never on the publisher's thread.** `Publish` returns at once. Each store reduces on a thread-pool thread, and Ducky's components marshal their re-render to the renderer as usual, so a background job never runs a reducer or a render.
- **The latest, not every value.** A store keeps at most one value queued or in flight. When values arrive faster than it reduces them, it skips to the latest (last writer wins). A slow circuit, or one whose reducer throws, never slows the publisher or another circuit.
- **Nothing after disposal.** A store unsubscribes as soon as its disposal begins: a closed circuit holds no subscription and receives nothing.

## Mapping into another slice

The action each store receives is `SourcePublished<TState>`. Any slice may handle it to keep only part of the value, and a slice of state type `TState` that handles it itself replaces the built-in reducer:

[!code-csharp[](../../../test/Ducky.Docs.Tests/Blazor/ServerSourcesGuideTests.cs#source-mapping)]

## Reconnection

A circuit that loses its connection keeps its store on the server, and the store keeps receiving the source's values while the browser is away: when the connection comes back, the renderer sends the current UI, so a source-fed slice needs no re-read.

A slice loaded by an effect is different: an event raised while the browser was away can still have been missed. Ducky.Blazor stays WebAssembly-safe and ships no `CircuitHandler`, so register one in the server project that dispatches your own re-read action:

```csharp
internal sealed class RereadOnReconnect(IDispatcher dispatcher) : CircuitHandler
{
    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(new Reread());
}

// Program.cs of the server project:
builder.Services.AddScoped<CircuitHandler, RereadOnReconnect>();
```

The [server sample](https://github.com/phmatray/Ducky/tree/v2/samples/Ducky.Samples.Server) runs the whole pattern on its `/pulse` page: a hosted service publishes a beat every second, and every open tab shows it.
