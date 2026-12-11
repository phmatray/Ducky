using Microsoft.AspNetCore.Components;

namespace Ducky.Blazor;

/// <summary>
/// What <see cref="DuckyComponent"/> and <see cref="DuckyLayout"/> share (SPEC §11.2, INV-20): the registration guard and
/// one lazily created <see cref="SubscriptionCore"/>. Renderer-only.
/// </summary>
internal sealed class ComponentSelections
{
    private SubscriptionCore? _core;
    private List<IDisposable>? _slices;
    private bool _rendered;

    public Selection<T> Select<T>(
        object component,
        IStore store,
        IServiceProvider services,
        Func<RendererInfo> renderer,
        Func<Func<Task>, Task> invokeAsync,
        Action stateHasChanged,
        Func<StateSnapshot, T> selector,
        IEqualityComparer<T>? comparer)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return Core(component, store, services, renderer, invokeAsync, stateHasChanged).Select(selector, comparer);
    }

    public Selection<T> Watch<T>(
        object component,
        IStore store,
        IServiceProvider services,
        Func<RendererInfo> renderer,
        Func<Func<Task>, Task> invokeAsync,
        Action stateHasChanged,
        Func<StateSnapshot, T> selector,
        Func<T, T, Task> onChange,
        IEqualityComparer<T>? comparer)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(onChange);
        return Core(component, store, services, renderer, invokeAsync, stateHasChanged).Watch(selector, onChange, comparer);
    }

    /// <summary>Runs in the after-render hook: closes registration; returns whether this is the first render.</summary>
    public bool CloseRegistration()
    {
        var first = !_rendered;
        _rendered = true;
        return first;
    }

    /// <summary>
    /// Makes a slice-typed selection a selection of its slice too (Ducky#366), through the core's slice-typed
    /// <see cref="StoreExtensions.Select{TState, T}"/>, which counts it until disposed: disposing the returned selection or
    /// the component releases it. That selection has no change callback, so its selector never runs.
    /// </summary>
    public Selection<T> OfSlice<TState, T>(IStore store, Func<TState, T> selector, Selection<T> selection)
        where TState : class
    {
        var slice = store.Select(selector);
        (_slices ??= []).Add(slice);
        return Selection<T>.Create(() => selection.Value, onDispose: () =>
        {
            selection.Dispose();
            slice.Dispose();
        });
    }

    public void Dispose()
    {
        _core?.Dispose();
        _slices?.ForEach(static slice => slice.Dispose());
    }

    private SubscriptionCore Core(
        object component,
        IStore store,
        IServiceProvider services,
        Func<RendererInfo> renderer,
        Func<Func<Task>, Task> invokeAsync,
        Action stateHasChanged)
    {
        if (_rendered)
        {
            throw new InvalidOperationException(BlazorErrors.Format(BlazorErrors.SelectAfterFirstRender(component.GetType())));
        }

        return _core ??= SubscriptionCore.Create(store, services, renderer, invokeAsync, stateHasChanged);
    }
}
