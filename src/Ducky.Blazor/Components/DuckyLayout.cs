using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;

namespace Ducky.Blazor;

/// <summary>A layout that reads the store, with the same members as <see cref="DuckyComponent"/> (SPEC §11.1, §11.2).</summary>
public abstract class DuckyLayout : LayoutComponentBase, IHandleAfterRender, IDisposable
{
    // Blazor sets the [Inject] properties below by reflection, and its trimming annotation on the component type keeps
    // that type's non-public properties only, never a base class's: without this dependency (kept with every derived
    // component, which runs this initializer) a trimmed WebAssembly publish drops their private setters and injection
    // throws (SPEC §11.2, InjectionReflectionTests).
    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicProperties, typeof(DuckyLayout))]
    private readonly ComponentSelections _selections = new();

    /// <summary>Gets the store.</summary>
    [Inject]
    protected IStore Store { get; private set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

#pragma warning disable RS0026 // justification: SPEC §11.1 fixes both Select and both Watch overloads, each with an optional comparer
    /// <inheritdoc cref="DuckyComponent.Select{T}(Func{StateSnapshot, T}, IEqualityComparer{T})"/>
    protected Selection<T> Select<T>(Func<StateSnapshot, T> selector, IEqualityComparer<T>? comparer = null) =>
        _selections.Select(this, Store, Services, () => RendererInfo, InvokeAsync, StateHasChanged, selector, comparer);

    /// <inheritdoc cref="DuckyComponent.Select{TState, T}(Func{TState, T}, IEqualityComparer{T})"/>
    protected Selection<T> Select<TState, T>(Func<TState, T> selector, IEqualityComparer<T>? comparer = null)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        return _selections.OfSlice(Store, selector, Select(state => selector(state.Get<TState>()), comparer));
    }

    /// <inheritdoc cref="DuckyComponent.Watch{T}(Func{StateSnapshot, T}, Func{T, T, Task}, IEqualityComparer{T})"/>
    protected Selection<T> Watch<T>(Func<StateSnapshot, T> selector, Func<T, T, Task> onChange, IEqualityComparer<T>? comparer = null) =>
        _selections.Watch(this, Store, Services, () => RendererInfo, InvokeAsync, StateHasChanged, selector, onChange, comparer);

    /// <inheritdoc cref="DuckyComponent.Watch{TState, T}(Func{TState, T}, Func{T, T, Task}, IEqualityComparer{T})"/>
    protected Selection<T> Watch<TState, T>(Func<TState, T> selector, Func<T, T, Task> onChange, IEqualityComparer<T>? comparer = null)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        return _selections.OfSlice(Store, selector, Watch(state => selector(state.Get<TState>()), onChange, comparer));
    }

#pragma warning restore RS0026

    /// <inheritdoc cref="DuckyComponent.Dispatch(object)"/>
    protected void Dispatch(object action) => Store.Dispatch(action);

    /// <inheritdoc cref="DuckyComponent.DispatchAsync(object)"/>
    protected Task<DispatchResult> DispatchAsync(object action) => Store.DispatchAsync(action);

    /// <inheritdoc cref="DuckyComponent.Dispose()"/>
    public void Dispose()
    {
        Dispose(disposing: true);
        // Stryker disable once Statement : equivalent, the class has no finalizer; CA1816 asks for the call for subclasses that add one
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc cref="DuckyComponent.Dispose(bool)"/>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _selections.Dispose();
        }
    }

    // Mirrors ComponentBase, and closes registration before any user override runs (INV-20).
    Task IHandleAfterRender.OnAfterRenderAsync()
    {
        var first = _selections.CloseRegistration();
        OnAfterRender(first);
        return OnAfterRenderAsync(first);
    }
}
