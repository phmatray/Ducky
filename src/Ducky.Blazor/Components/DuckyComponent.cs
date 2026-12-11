using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;

namespace Ducky.Blazor;

/// <summary>
/// The base class of a component that reads the store (SPEC §11.1, §11.2). Register selections with
/// <see cref="Select{T}(Func{StateSnapshot, T}, IEqualityComparer{T})"/> in <c>OnInitialized</c>; the component re-renders
/// only when a selected value changes, compared on the renderer with the value it last rendered.
/// </summary>
public abstract class DuckyComponent : ComponentBase, IHandleAfterRender, IDisposable
{
    // Blazor sets the [Inject] properties below by reflection, and its trimming annotation on the component type keeps
    // that type's non-public properties only, never a base class's: without this dependency (kept with every derived
    // component, which runs this initializer) a trimmed WebAssembly publish drops their private setters and injection
    // throws (SPEC §11.2, InjectionReflectionTests).
    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicProperties, typeof(DuckyComponent))]
    private readonly ComponentSelections _selections = new();

    /// <summary>Gets the store.</summary>
    [Inject]
    protected IStore Store { get; private set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

#pragma warning disable RS0026 // justification: SPEC §11.1 fixes both Select and both Watch overloads, each with an optional comparer
    /// <summary>
    /// Registers a selection. Its <see cref="Selection{T}.Value"/> evaluates on read, so a selector may read parameters and
    /// fields. Call it before the first render (in <c>OnInitialized</c>).
    /// </summary>
    /// <remarks>
    /// Read <see cref="Selection{T}.Value"/> only on the component's renderer (render, lifecycle methods, event handlers),
    /// like any component state. Each read is the value the change check compares against, so a read from another
    /// thread, such as a timer callback, can hide a change until the next commit. Marshal such work with
    /// <c>InvokeAsync</c>.
    /// </remarks>
    /// <typeparam name="T">The selected value's type.</typeparam>
    /// <param name="selector">Projects a snapshot to the value; must be pure.</param>
    /// <param name="comparer">Decides whether the value changed; <see cref="EqualityComparer{T}.Default"/> when null.</param>
    /// <returns>The selection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> is null.</exception>
    /// <exception cref="InvalidOperationException">DUCKY352: called after the component's first render.</exception>
    protected Selection<T> Select<T>(Func<StateSnapshot, T> selector, IEqualityComparer<T>? comparer = null) =>
        _selections.Select(this, Store, Services, () => RendererInfo, InvokeAsync, StateHasChanged, selector, comparer);

    /// <summary>
    /// Registers a selection over one slice's state; see <see cref="Select{T}(Func{StateSnapshot, T}, IEqualityComparer{T})"/>.
    /// Until it or the component is disposed, it is a selection of the slice (<see cref="EffectContext.IsSelected{TState}"/>,
    /// <see cref="SliceSelected{TState}"/>).
    /// </summary>
    /// <typeparam name="TState">The slice's state type.</typeparam>
    /// <typeparam name="T">The selected value's type.</typeparam>
    /// <param name="selector">Projects the slice's state to the value; must be pure.</param>
    /// <param name="comparer">Decides whether the value changed; <see cref="EqualityComparer{T}.Default"/> when null.</param>
    /// <returns>The selection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> is null.</exception>
    /// <exception cref="InvalidOperationException">DUCKY352: called after the component's first render.</exception>
    protected Selection<T> Select<TState, T>(Func<TState, T> selector, IEqualityComparer<T>? comparer = null)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        return _selections.OfSlice(Store, selector, Select(state => selector(state.Get<TState>()), comparer));
    }

    /// <summary>
    /// Registers a watch: <paramref name="onChange"/> runs on the component's renderer when the selected value changes, with
    /// the value it last received as current (at first, the value at registration) and the new value. Call it before the
    /// first render (in <c>OnInitialized</c>), like <see cref="Select{T}(Func{StateSnapshot, T}, IEqualityComparer{T})"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The callback runs once per change, never for an equal value, and never concurrently with itself: a change that
    /// arrives while its task runs is checked when that task completes, against the then current state, so intermediate
    /// values may be skipped. A change does not re-render the component by itself; the component renders once after each
    /// callback completes, synchronously or asynchronously, like an <see cref="EventCallback"/> (a synchronous callback
    /// shares one render with the selections that changed in the same commit).
    /// </para>
    /// <para>
    /// A callback, selector or comparer that throws is logged and does not stop later changes. After
    /// <see cref="Dispose()"/>, or after the returned selection is disposed, no callback runs. Reading the selection's
    /// <see cref="Selection{T}.Value"/> evaluates the selector and affects neither the watch nor the re-render check.
    /// </para>
    /// <para>
    /// Registration evaluates the selector once, at once, for the first previous value: a selector that throws there
    /// throws from the registering call (<c>OnInitialized</c>).
    /// </para>
    /// </remarks>
    /// <typeparam name="T">The selected value's type.</typeparam>
    /// <param name="selector">Projects a snapshot to the value; must be pure.</param>
    /// <param name="onChange">Called with the previous and the current value.</param>
    /// <param name="comparer">Decides whether the value changed; <see cref="EqualityComparer{T}.Default"/> when null.</param>
    /// <returns>The selection; dispose it to stop the watch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> or <paramref name="onChange"/> is null.</exception>
    /// <exception cref="InvalidOperationException">DUCKY352: called after the component's first render.</exception>
    protected Selection<T> Watch<T>(Func<StateSnapshot, T> selector, Func<T, T, Task> onChange, IEqualityComparer<T>? comparer = null) =>
        _selections.Watch(this, Store, Services, () => RendererInfo, InvokeAsync, StateHasChanged, selector, onChange, comparer);

    /// <summary>
    /// Registers a watch over one slice's state; see <see cref="Watch{T}(Func{StateSnapshot, T}, Func{T, T, Task}, IEqualityComparer{T})"/>.
    /// Until it or the component is disposed, it is a selection of the slice (<see cref="EffectContext.IsSelected{TState}"/>,
    /// <see cref="SliceSelected{TState}"/>).
    /// </summary>
    /// <typeparam name="TState">The slice's state type.</typeparam>
    /// <typeparam name="T">The selected value's type.</typeparam>
    /// <param name="selector">Projects the slice's state to the value; must be pure.</param>
    /// <param name="onChange">Called with the previous and the current value.</param>
    /// <param name="comparer">Decides whether the value changed; <see cref="EqualityComparer{T}.Default"/> when null.</param>
    /// <returns>The selection; dispose it to stop the watch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> or <paramref name="onChange"/> is null.</exception>
    /// <exception cref="InvalidOperationException">DUCKY352: called after the component's first render.</exception>
    protected Selection<T> Watch<TState, T>(Func<TState, T> selector, Func<T, T, Task> onChange, IEqualityComparer<T>? comparer = null)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        return _selections.OfSlice(Store, selector, Watch(state => selector(state.Get<TState>()), onChange, comparer));
    }

#pragma warning restore RS0026

    /// <summary>Dispatches an action to <see cref="Store"/>.</summary>
    /// <param name="action">The action.</param>
    protected void Dispatch(object action) => Store.Dispatch(action);

    /// <summary>Dispatches an action to <see cref="Store"/> and completes when it was processed; it never faults.</summary>
    /// <param name="action">The action.</param>
    /// <returns>How the action ended.</returns>
    protected Task<DispatchResult> DispatchAsync(object action) => Store.DispatchAsync(action);

    /// <summary>Disposes the component's store subscription. Idempotent.</summary>
    /// <remarks>
    /// Blazor calls only <see cref="IAsyncDisposable.DisposeAsync"/> on a component that implements
    /// <see cref="IAsyncDisposable"/>, so a subclass that adds it must call <see cref="Dispose()"/> from its
    /// <c>DisposeAsync</c>; otherwise the component stays subscribed to the store and its selectors keep running.
    /// </remarks>
    public void Dispose()
    {
        Dispose(disposing: true);
        // Stryker disable once Statement : equivalent, the class has no finalizer; CA1816 asks for the call for subclasses that add one
        GC.SuppressFinalize(this);
    }

    /// <summary>Disposes the component's store subscription when <paramref name="disposing"/> is true.</summary>
    /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _selections.Dispose();
        }
    }

    // Mirrors ComponentBase, and closes registration before any user override runs, so no override can skip it (INV-20).
    Task IHandleAfterRender.OnAfterRenderAsync()
    {
        BeforeRegistrationCloses();
        var first = _selections.CloseRegistration();
        OnAfterRender(first);
        return OnAfterRenderAsync(first);
    }

    // DuckyComponent<TState> creates its whole-slice selection here at the latest.
    private protected virtual void BeforeRegistrationCloses()
    {
    }
}
