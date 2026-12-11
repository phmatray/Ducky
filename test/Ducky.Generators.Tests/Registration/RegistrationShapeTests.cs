using Ducky.Generators.Tests.Infrastructure;
using VerifyXunit;

namespace Ducky.Generators.Tests.Registration;

// GEN-02 shape matrix (SPEC §16.1, §17.7, INV-25): every shape's output compiles without any diagnostic under
// DocumentationMode.Diagnose, nullable enabled and warning level 9999, the generator reports no diagnostic, and its
// generated source is snapshotted. The core rows reference Ducky.dll only (no Ducky.Blazor, no Ducky.Reactive); the [Persist]/[Prerender]
// rows add the real Ducky.Blazor.dll, the ReactiveEffect rows the real Ducky.Reactive.dll.
public sealed class RegistrationShapeTests
{
    private const string Undocumented = "#pragma warning disable CS1591 // justification: shape sources are undocumented; only generated code is checked\n";

    private static readonly Dictionary<string, string> _shapes = new()
    {
        ["SlicesAndEffects"] = """
            namespace App;
            public sealed record Cart(int Count);
            public sealed record Todos(int Count);
            public sealed record Load(int Id);
            public interface IProductApi { }
            public sealed class CartSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public sealed class TodosStore : Ducky.SliceStore<Todos> { protected override Todos Initial => new(0); }
            public sealed class Ping : Ducky.Effect<Load>
            {
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            public sealed class LoadProduct(IProductApi api) : Ducky.Effect<Load>
            {
                public IProductApi Api => api;
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            public sealed class FetchRemote(System.Net.Http.HttpClient http) : Ducky.Effect<Load>
            {
                public System.Net.Http.HttpClient Http => http;
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            public sealed class CartEffects : Ducky.EffectGroup
            {
                public CartEffects() => On<Load>((_, _, _) => System.Threading.Tasks.Task.CompletedTask);
            }
            public sealed class Mixed : Ducky.EffectGroup
            {
                private Mixed() { }
                public Mixed(int unused) { }
            }
            public sealed class Unconstructible : Ducky.EffectGroup { internal Unconstructible() { } }
            public sealed class Audit : Ducky.Middleware { }
            public sealed class NotDucky : System.Exception { }
            """,
        ["Hierarchy"] = """
            namespace App;
            public sealed record Cart(int Count);
            public sealed record Load(int Id);
            public abstract class CartBase : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public sealed class CartSlice : CartBase { }
            public abstract class LoadBase : Ducky.Effect<Load>
            {
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            public class LoadOnce : LoadBase { }
            public sealed class LoadTwice : LoadOnce { }
            """,
        ["Accessibility"] = """
            namespace App;
            public sealed record Cart(int Count);
            internal sealed class Hidden : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public class Host
            {
                public sealed class Public : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                internal sealed class Internal : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                protected internal sealed class ProtectedInternal : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                private sealed class Private : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                protected sealed class Protected : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                private protected sealed class PrivateProtected : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                private static class Locked
                {
                    public sealed class Inside : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                }
            }
            internal static class Outer
            {
                public static class Middle
                {
                    public sealed class Deep : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
                }
            }
            """,
        ["Generic"] = """
            namespace App;
            public sealed record Cart(int Count);
            public sealed record Load(int Id);
            public sealed class Box<T> : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public sealed class Run<T> : Ducky.Effect<Load>
            {
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            public class Host<T>
            {
                public sealed class Inner : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            }
            """,
        ["Obsolete"] = """
            namespace App;
            public sealed record Cart(int Count);
            public sealed record Load(int Id);
            [System.Obsolete] public sealed class Old : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [System.Obsolete("old")] public sealed class OldMessage : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [System.Obsolete("old", false)] public sealed class OldWarning : Ducky.EffectGroup { }
            [System.Obsolete("gone", true)] public sealed class Gone : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [System.Obsolete("gone", error: true)] public sealed class GoneEffect : Ducky.EffectGroup { }
            [System.Obsolete("gone", true)]
            public static class GoneHost
            {
                public sealed class Inside : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            }
            [System.Serializable] public sealed class Marked : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [System.Obsolete("old", DiagnosticId = "APP002")] public sealed class OldWithId : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [System.Obsolete("old", DiagnosticId = "APP003")]
            public static class OldHost
            {
                public sealed class Inner : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            }
            [System.Diagnostics.CodeAnalysis.Experimental("APP001")] public sealed class Trial : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [System.Diagnostics.CodeAnalysis.Experimental("APP001")] public sealed class TrialEffect : Ducky.EffectGroup { }
            [System.Obsolete("old", DiagnosticId = "")] public sealed class OldEmptyId : Ducky.EffectGroup { }
            // Only [Obsolete]'s DiagnosticId is suppressed, not a DiagnosticId argument of another attribute.
            [System.AttributeUsage(System.AttributeTargets.Class)] public sealed class TaggedAttribute : System.Attribute { public string DiagnosticId { get; set; } = ""; }
            [Tagged(DiagnosticId = "APP009")] public sealed class TaggedSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            """,
        ["Names"] = """
            public sealed record Cart(int Count);
            public sealed class GlobalSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            namespace App.@namespace
            {
                public sealed class @class : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            }
            """,
        ["Partial"] = """
            namespace App;
            public sealed record Cart(int Count);
            public partial class CartSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public partial class CartSlice : System.IDisposable { public void Dispose() { } }
            public partial class CartSlice { }
            """,
        ["RequiredMembers"] = """
            namespace App;
            public sealed record Cart(int Count);
            public sealed class Configured : Ducky.Slice<Cart>
            {
                [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
                public Configured() => Name = "cart";
                public required string Name { get; init; }
                protected override Cart Initial => new(0);
            }
            """,
        ["Empty"] = """
            namespace App;
            public sealed record Cart(int Count);
            """,
    };

    public static TheoryData<string> Shapes => [.. _shapes.Keys];

    // [Persist]/[Prerender] rows, compiled against the real Ducky.Blazor (stages 11 and 12): after every AddSlice, one
    // fully qualified PersistAttributeDefaults<T>(b, ...) call per registered [Persist] slice, carrying only the named
    // arguments written, in written order (an empty delegate for a bare [Persist]), then one Prerender<T>(b) call per
    // registered [Prerender] slice, all inside the [Obsolete]/[Experimental] suppressions.
    private static readonly Dictionary<string, string> _blazorShapes = new()
    {
        ["Persist"] = """
            namespace App;
            public sealed record Cart(int Count);
            public static class Versions { public const int Current = 4; }
            [Ducky.Persist] public sealed class Bare : Ducky.Slice<Cart> { public override string Key => "bare"; protected override Cart Initial => new(0); }
            [Ducky.Persist(SyncAcrossTabs = true, Version = 2)] public sealed class Versioned : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.PersistAttribute(Version = 1, Storage = Ducky.PersistStorage.Local, SyncAcrossTabs = false)] public sealed class Explicit : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Persist(Storage = Ducky.PersistStorage.Server)] public sealed class Shared : Ducky.SliceStore<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Persist(Version = Versions.Current)] public sealed class Constant : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public partial class Split : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Persist(Storage = Ducky.PersistStorage.Session)] public partial class Split { }
            public class Host
            {
                [Ducky.Persist, Ducky.Prerender] public sealed class Nested : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            }
            [Ducky.Persist] public abstract class Base : Ducky.Slice<Cart>;
            public sealed class Derived : Base { protected override Cart Initial => new(0); }
            public sealed class Plain : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Persist, System.Obsolete("old")] public sealed class Old : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Persist, System.Diagnostics.CodeAnalysis.Experimental("APP002")] public sealed class Trial : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Persist, System.Obsolete("gone", true)] public sealed class Gone : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            """,
        ["Prerender"] = """
            namespace App;
            public sealed record Cart(int Count);
            public sealed record Todos(int Count);
            public sealed record Load(int Id);
            [Ducky.Prerender] public sealed class CartSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Prerender] public sealed class TodosStore : Ducky.SliceStore<Todos> { protected override Todos Initial => new(0); }
            public sealed class Plain : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public partial class Split : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Prerender] public partial class Split { }
            public class Host
            {
                [Ducky.Prerender] public sealed class Nested : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            }
            [Ducky.Prerender]
            public sealed class Configured : Ducky.Slice<Cart>
            {
                [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
                public Configured() => Name = "cart";
                public required string Name { get; init; }
                protected override Cart Initial => new(0);
            }
            [Ducky.Prerender, System.Obsolete("old")] public sealed class Old : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Prerender, System.Diagnostics.CodeAnalysis.Experimental("APP001")] public sealed class Trial : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            [Ducky.Prerender, System.Obsolete("gone", true)] public sealed class Gone : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public sealed class Ping : Ducky.Effect<Load>
            {
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            """,
        ["PrerenderGlobal"] = """
            public sealed record Cart(int Count);
            [Ducky.Prerender] public sealed class GlobalSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            """,
    };

    public static TheoryData<string> BlazorShapes => [.. _blazorShapes.Keys];

    // ReactiveEffect rows, compiled against the real Ducky.Reactive (stage 16): after every AddSlice/AddEffect, one fully
    // qualified AddReactiveEffect<T>(b) call per registered reactive effect, whatever its public constructor injects
    // (DUCKY309 checks it at run time), inside the [Obsolete]/[Experimental] suppressions.
    private const string Handle = "public override R3.Observable<object> Handle(R3.Observable<object> actions, R3.Observable<Ducky.StateSnapshot> state) => actions;";

    private static readonly Dictionary<string, string> _reactiveShapes = new()
    {
        ["Reactive"] = $$"""
            namespace App;
            public sealed record Cart(int Count);
            public sealed record Load(int Id);
            public interface ISearchApi { }
            public sealed class CartSlice : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public sealed class Ping : Ducky.Effect<Load>
            {
                public override System.Threading.Tasks.Task Handle(Load action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
            }
            public sealed class Search : Ducky.Reactive.ReactiveEffect { {{Handle}} }
            public sealed class Lookup(ISearchApi api) : Ducky.Reactive.ReactiveEffect { public ISearchApi Api => api; {{Handle}} }
            public sealed class Choice : Ducky.Reactive.ReactiveEffect
            {
                private Choice() { }
                public Choice(int unused) { }
                {{Handle}}
            }
            public sealed class Hidden : Ducky.Reactive.ReactiveEffect { internal Hidden() { } {{Handle}} }
            public abstract class SearchBase : Ducky.Reactive.ReactiveEffect { }
            public class Derived : SearchBase { {{Handle}} }
            public sealed class Box<T> : Ducky.Reactive.ReactiveEffect { {{Handle}} }
            public class Host
            {
                public sealed class Nested : Ducky.Reactive.ReactiveEffect { {{Handle}} }
                private sealed class Private : Ducky.Reactive.ReactiveEffect { {{Handle}} }
            }
            [System.Obsolete("old")] public sealed class Old : Ducky.Reactive.ReactiveEffect { {{Handle}} }
            [System.Diagnostics.CodeAnalysis.Experimental("APP001")] public sealed class Trial : Ducky.Reactive.ReactiveEffect { {{Handle}} }
            [System.Obsolete("gone", true)] public sealed class Gone : Ducky.Reactive.ReactiveEffect { {{Handle}} }
            """,
        ["ReactiveHttpClient"] = $$"""
            namespace App;
            public sealed class Fetch(System.Net.Http.HttpClient http) : Ducky.Reactive.ReactiveEffect
            {
                public System.Net.Http.HttpClient Http => http;
                {{Handle}}
            }
            """,
    };

    public static TheoryData<string> ReactiveShapes => [.. _reactiveShapes.Keys];

    [Theory]
    [MemberData(nameof(ReactiveShapes))]
    public Task Generated_CompilesClean_ReactiveShape(string shape)
    {
        var input = DiagnosingHarness.WithReactive(GeneratorHarness.Compile(Undocumented + _reactiveShapes[shape]));
        input.ShouldCompileClean();

        var driver = DiagnosingHarness.Run(new RegistrationGenerator(), input, out var output, out var diagnostics);

        diagnostics.ShouldBeEmpty();
        output.ShouldCompileClean();
        var generated = driver.GetRunResult().Results.Single().GeneratedSources.Single(s => s.HintName == "DuckyRegistrations.g.cs");
        return Verifier.Verify(generated.SourceText.ToString()).UseParameters(shape);
    }

    [Theory]
    [MemberData(nameof(BlazorShapes))]
    public Task Generated_CompilesClean_BlazorShape(string shape)
    {
        var input = DiagnosingHarness.WithBlazor(GeneratorHarness.Compile(Undocumented + _blazorShapes[shape]));
        input.ShouldCompileClean();

        var driver = DiagnosingHarness.Run(new RegistrationGenerator(), input, out var output, out var diagnostics);

        diagnostics.ShouldBeEmpty();
        output.ShouldCompileClean();
        var generated = driver.GetRunResult().Results.Single().GeneratedSources.Single(s => s.HintName == "DuckyRegistrations.g.cs");
        return Verifier.Verify(generated.SourceText.ToString()).UseParameters(shape);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public Task Generated_CompilesClean_RegistrationShape(string shape)
    {
        var input = GeneratorHarness.Compile(Undocumented + _shapes[shape]);
        input.ShouldCompileClean();

        var driver = DiagnosingHarness.Run(new RegistrationGenerator(), input, out var output, out var diagnostics);

        diagnostics.ShouldBeEmpty();
        output.ShouldCompileClean();
        var generated = driver.GetRunResult().Results.Single().GeneratedSources.Single(s => s.HintName == "DuckyRegistrations.g.cs");
        return Verifier.Verify(generated.SourceText.ToString()).UseParameters(shape);
    }
}
