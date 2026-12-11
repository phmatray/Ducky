using System.Collections.Immutable;
using System.Globalization;
using Ducky.Generators.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using VerifyXunit;

namespace Ducky.Generators.Tests.Registration;

// #332: one StateSnapshot extension property per registered slice's state type, named after the type without a trailing
// "State", in a static class of the state type's namespace; DUCKY034 when the name is taken.
public sealed class StatePropertiesTests
{
    private const string Undocumented = "#pragma warning disable CS1591 // justification: undocumented test sources\n";

    private const string Hint = "DuckyStateExtensions.g.cs";

    private static ImmutableArray<Diagnostic> Diagnose(Compilation input, out GeneratorDriver driver, out Compilation output)
    {
        input.ShouldCompileClean();
        driver = DiagnosingHarness.Run(new RegistrationGenerator(), input, out output, out var diagnostics);
        output.ShouldCompileClean();
        return diagnostics;
    }

    private static GeneratedSourceResult? StateSource(GeneratorDriver driver) =>
        driver.GetRunResult().Results.Single().GeneratedSources.Where(s => s.HintName == Hint).Cast<GeneratedSourceResult?>().SingleOrDefault();

    // AC5. Names (BasketState -> Basket, Account -> Account, State -> State, a keyword), accessibility (public, internal,
    // protected internal nested, a namespace of internal states only), SliceStore and union-first slices, two slices of one
    // state, [Obsolete]/[Experimental] state types, the global namespace; a generic, array, private-nested, error-obsolete
    // or file-local state type, or one from another assembly, gets none.
    [Fact]
    public Task Generated_CompilesClean_StateShape()
    {
        var input = GeneratorHarness.Compile(Undocumented + """
            public sealed record GlobalState(int Count);
            public sealed class GlobalSlice : Ducky.Slice<GlobalState> { protected override GlobalState Initial => new(0); }
            namespace App.Secrets
            {
                internal sealed record Secret(int Id);
                internal sealed class SecretSlice : Ducky.Slice<Secret> { protected override Secret Initial => new(0); }
            }
            namespace App
            {
                public sealed record BasketState(int Count);
                internal sealed record Account(int Id);
                public sealed record State(int Count);
                public sealed record @classState(int Count);
                public sealed record Box<T>(T Value);
                public sealed record Load(int Id);
                public sealed record Clear;
                public union AccountAction(Load, Clear);
                [System.Obsolete("old", DiagnosticId = "APP002")] public sealed record OldState(int Count);
                [System.Diagnostics.CodeAnalysis.Experimental("APP001")] public sealed record TrialState(int Count);
                public class Host
                {
                    public sealed record NestedState(int Count);
                    protected internal sealed record ShieldedState(int Count);
                    private sealed record HiddenState(int Count);
                    private sealed class HiddenSlice : Ducky.Slice<HiddenState> { protected override HiddenState Initial => new(0); }
                    public sealed class NestedSlice : Ducky.Slice<NestedState> { protected override NestedState Initial => new(0); }
                    internal sealed class ShieldedSlice : Ducky.Slice<ShieldedState> { protected override ShieldedState Initial => new(0); }
                }
                public sealed class BasketSlice : Ducky.Slice<BasketState> { protected override BasketState Initial => new(0); }
                public sealed class SecondBasketSlice : Ducky.Slice<BasketState> { protected override BasketState Initial => new(0); }
                internal sealed partial class AccountSlice : Ducky.Slice<Account, AccountAction>
                {
                    protected override Account Initial => new(0);
                    protected override Account Reduce(Account state, AccountAction action) => state;
                }
                public sealed class StateStore : Ducky.SliceStore<State> { protected override State Initial => new(0); }
                public sealed class KeywordSlice : Ducky.Slice<@classState> { protected override @classState Initial => new(0); }
                public sealed class BoxSlice : Ducky.Slice<Box<int>> { protected override Box<int> Initial => new(0); }
                public sealed class TextSlice : Ducky.Slice<string> { protected override string Initial => ""; }
                public sealed class ArraySlice : Ducky.Slice<int[]> { protected override int[] Initial => []; }
                [System.Obsolete("gone", true)] public sealed record GoneState(int Count);
                [System.Obsolete] public sealed class GoneSlice : Ducky.Slice<GoneState> { protected override GoneState Initial => new(0); }
                #pragma warning disable APP001, APP002
                public sealed class OldSlice : Ducky.Slice<OldState> { protected override OldState Initial => new(0); }
                public sealed class TrialSlice : Ducky.Slice<TrialState> { protected override TrialState Initial => new(0); }
                #pragma warning restore APP001, APP002
            }
            """);

        Diagnose(input, out var driver, out _).ShouldBeEmpty();
        return Verifier.Verify(StateSource(driver)!.Value.SourceText.ToString());
    }

    [Fact]
    public void StateProperties_FileLocalState_NoProperty()
    {
        var input = GeneratorHarness.Compile(Undocumented + """
            namespace App;
            file sealed record LocalState(int Count);
            file sealed class LocalSlice : Ducky.Slice<LocalState> { protected override LocalState Initial => new(0); }
            """);

        Diagnose(input, out var driver, out _).Select(d => d.Id).ShouldBe(["DUCKY023"]);
        StateSource(driver).ShouldBeNull();
    }

    // AC1, AC2: one receiver type covers IStore.State, EffectContext.State and a Selector.Define input.
    [Fact]
    public void StateProperties_Consumer_ReadsThroughEveryReceiver()
    {
        var input = GeneratorHarness.Compile(Undocumented + """
            namespace App;
            public sealed record BasketState(int Count);
            public sealed record Load(int Id);
            public sealed class BasketSlice : Ducky.Slice<BasketState> { protected override BasketState Initial => new(0); }
            public static class Reads
            {
                public static BasketState FromStore(Ducky.IStore store) => store.State.Basket;
                public static BasketState FromEffect(Ducky.EffectContext context) => context.State.Basket;
                public static readonly Ducky.SelectorDef<int> Count = Ducky.Selector.Define((Ducky.StateSnapshot s) => s.Basket, b => b.Count);
            }
            """);

        // The consumer only compiles once the generator ran.
        input.GetDiagnostics(TestContext.Current.CancellationToken).ShouldContain(d => d.Id == "CS1061");
        DiagnosingHarness.Run(new RegistrationGenerator(), input, out var output, out var diagnostics);

        diagnostics.ShouldBeEmpty();
        output.ShouldCompileClean();
    }

    // Without C# 14 an extension block can't compile, so none is emitted, and no DUCKY034 is reported.
    [Fact]
    public void StateProperties_CSharp13_NotEmitted()
    {
        var parse = GeneratorHarness.ParseOptions.WithLanguageVersion(LanguageVersion.CSharp13);
        var input = GeneratorHarness.Compile().AddSyntaxTrees(CSharpSyntaxTree.ParseText(Undocumented + """
            namespace App;
            public sealed record BasketState(int Count);
            public sealed record VersionState(int Count);
            public sealed class BasketSlice : Ducky.Slice<BasketState> { protected override BasketState Initial => new(0); }
            public sealed class VersionSlice : Ducky.Slice<VersionState> { protected override VersionState Initial => new(0); }
            """, parse, cancellationToken: TestContext.Current.CancellationToken));

        var driver = CSharpGeneratorDriver.Create([new RegistrationGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);

        diagnostics.ShouldBeEmpty();
        output.ShouldCompileClean();
        StateSource(driver).ShouldBeNull();
    }

    private const string TakenByMember = "StateSnapshot already has a public member with that name";

    // AC3 and the two-types-one-name case: DUCKY034 on the slice, no property, and the consumer still compiles.
    public static TheoryData<string, string, string, string> Collisions => new()
    {
        { "public sealed record VersionState(int Count); public sealed class S : Ducky.Slice<VersionState> { protected override VersionState Initial => new(0); }", "App.VersionState", "Version", TakenByMember },
        { "public sealed record Keys(int Count); public sealed class S : Ducky.Slice<Keys> { protected override Keys Initial => new(0); }", "App.Keys", "Keys", TakenByMember },
        { "public sealed record GetHashCodeState(int Count); public sealed class S : Ducky.Slice<GetHashCodeState> { protected override GetHashCodeState Initial => new(0); }", "App.GetHashCodeState", "GetHashCode", TakenByMember },
    };

    [Theory]
    [MemberData(nameof(Collisions))]
    public void Ducky034_ReservedName_ReportedAndNotEmitted(string source, string display, string name, string reason)
    {
        var input = GeneratorHarness.Compile(Undocumented + "namespace App;\n" + source);
        var diagnostic = Diagnose(input, out var driver, out _).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("DUCKY034");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        diagnostic.GetMessage(CultureInfo.InvariantCulture)
            .ShouldBe($"'{display}' gets no generated state property '{name}': {reason}; read it with Get<{display}>()");
        diagnostic.Location.SourceSpan.ShouldBe(input.GetTypeByMetadataName("App.S")!.Locations[0].SourceSpan);
        StateSource(driver).ShouldBeNull();
    }

    [Fact]
    public void Ducky034_SameNameInOneNamespace_BothReportedOthersEmitted()
    {
        var input = GeneratorHarness.Compile(Undocumented + """
            namespace App;
            public sealed record Cart(int Count);
            public sealed record CartState(int Count);
            public sealed record Host { public sealed record Cart(int Count); }
            public sealed record Todos(int Count);
            public sealed class A : Ducky.Slice<Cart> { protected override Cart Initial => new(0); }
            public sealed class B : Ducky.Slice<CartState> { protected override CartState Initial => new(0); }
            public sealed class C : Ducky.Slice<Host.Cart> { protected override Host.Cart Initial => new(0); }
            public sealed class D : Ducky.Slice<Todos> { protected override Todos Initial => new(0); }
            """);
        var diagnostics = Diagnose(input, out var driver, out _);

        diagnostics.Select(d => (d.Id, d.GetMessage(CultureInfo.InvariantCulture))).ShouldBe(
        [
            ("DUCKY034", "'App.Cart' gets no generated state property 'Cart': another state type of the same namespace derives the same name; read it with Get<App.Cart>()"),
            ("DUCKY034", "'App.CartState' gets no generated state property 'Cart': another state type of the same namespace derives the same name; read it with Get<App.CartState>()"),
            ("DUCKY034", "'App.Host.Cart' gets no generated state property 'Cart': another state type of the same namespace derives the same name; read it with Get<App.Host.Cart>()"),
        ], ignoreOrder: true);
        var source = StateSource(driver)!.Value.SourceText.ToString();
        source.ShouldContain(" Todos => ");
        source.ShouldNotContain(" Cart => ");
    }

    [Fact]
    public void Ducky034_Pragma_Suppressed()
    {
        var input = GeneratorHarness.Compile(Undocumented + """
            namespace App;
            public sealed record VersionState(int Count);
            #pragma warning disable DUCKY034 // justification: read with Get<VersionState>()
            public sealed class S : Ducky.Slice<VersionState> { protected override VersionState Initial => new(0); }
            #pragma warning restore DUCKY034
            """);

        Diagnose(input, out _, out _).ShouldHaveSingleItem().IsSuppressed.ShouldBeTrue();
    }
}
