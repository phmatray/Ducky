using Microsoft.AspNetCore.Components;

namespace Ducky.Blazor;

/// <summary>
/// What <see cref="DuckyComponent"/> and <see cref="DuckyLayout"/> share (SPEC §11.2, INV-20): the registration guard and
/// one lazily created <see cref="SubscriptionCore"/>. Renderer-only.
/// </summary>
internal sealed class ComponentSelections
{
    private SubscriptionCore? _core;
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

    public void Dispose() => _core?.Dispose();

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
