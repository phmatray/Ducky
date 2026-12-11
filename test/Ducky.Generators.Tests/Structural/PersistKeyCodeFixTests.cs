using System.Runtime.Loader;
using Ducky.CodeFixes;
using Ducky.Generators.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Verifier = Ducky.Generators.Tests.Infrastructure.CodeFixVerifier<Ducky.Generators.StructuralAnalyzer, Ducky.CodeFixes.PersistKeyCodeFix, Ducky.Generators.RegistrationGenerator>;

namespace Ducky.Generators.Tests.Structural;

// The DUCKY012 fix (ADR-0031, ADR-0038): one action inserts `public override string Key => "<key>";` as the slice's first
// member, the key the analyzer derived (its Key property), so the data already stored under the derived key survives.
public sealed class PersistKeyCodeFixTests
{
    private const string Basket = """
        using Ducky;

        namespace Shop;

        public sealed record Basket(int Items);

        [Persist]
        public sealed class BasketSlice : Slice<Basket>
        {
            protected override Basket Initial => new(0);
        }
        """;

    private const string PinnedBasket = """
        using Ducky;

        namespace Shop;

        public sealed record Basket(int Items);

        [Persist]
        public sealed class BasketSlice : Slice<Basket>
        {
            public override string Key => "basket";

            protected override Basket Initial => new(0);
        }
        """;

    // AC1: on the [Persist] attribute.
    [Fact]
    public Task Ducky012_PersistAttribute_PinsDerivedKey() =>
        Verifier.VerifyAsync(Basket, PinnedBasket, "Pin key 'basket'");

    private const string Setup = """
        using Ducky;
        using Ducky.Blazor;

        namespace Shop;

        public static class Setup
        {
            public static void Configure(DuckyBuilder d) => d.AddSlice<BasketSlice>().Persist<BasketSlice>();
        }
        """;

    // AC2: on a Persist<BasketSlice>() call in another file, the slice's own file is edited and the call's file is not.
    [Fact]
    public Task Ducky012_PersistCallInOtherFile_PinsDerivedKeyInSliceFile() =>
        Verifier.VerifyAsync(
            [Basket.Replace("[Persist]\n", "", StringComparison.Ordinal), Setup],
            [PinnedBasket.Replace("[Persist]\n", "", StringComparison.Ordinal), Setup],
            "Pin key 'basket'");

    // AC3: the store built from the fixed source registers the slice under the key it had before the fix.
    [Fact]
    public async Task Ducky012_Fix_KeepsTheStoreKey()
    {
        await Verifier.VerifyAsync(Basket, PinnedBasket, "Pin key 'basket'");

        var before = await StoreKeyAsync(Basket, "Shop.BasketSlice");
        before.ShouldBe("basket");
        (await StoreKeyAsync(PinnedBasket, "Shop.BasketSlice")).ShouldBe(before);
    }

    // The analyzer's key is the runtime's: ADR-0031's rule on nesting, suffixes, acronyms and digits, compared with the key a
    // real store reports for the same slice.
    [Theory]
    [InlineData("[Persist] public sealed class UIStateSlice : Slice<S> { protected override S Initial => new(0); }", "UIStateSlice")]
    [InlineData("[Persist] public sealed class HTTPClientStore : SliceStore<S> { protected override S Initial => new(0); }", "HTTPClientStore")]
    [InlineData("[Persist] public sealed class Cart2Reducer : Slice<S> { protected override S Initial => new(0); }", "Cart2Reducer")]
    [InlineData("[Persist] public sealed class Reducers : Slice<S> { protected override S Initial => new(0); }", "Reducers")]
    [InlineData("public static class Outer { [Persist] public sealed class Cart : Slice<S> { protected override S Initial => new(0); } }", "Outer+Cart")]
    [InlineData("public static class Cart { [Persist] public sealed class Slice : Ducky.Slice<S> { protected override S Initial => new(0); } }", "Cart+Slice")]
    public async Task Ducky012_DerivedKey_IsTheStoreKey(string slice, string metadataName)
    {
        var source = "using Ducky;\npublic sealed record S(int Count);\n" + slice;
        var compilation = GeneratorHarness.Compile(source);
        var diagnostics = await compilation.WithAnalyzers([new StructuralAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        var key = diagnostics.Where(d => d.Id == "DUCKY012").ShouldHaveSingleItem().Properties[StructuralAnalyzer.KeyProperty];

        key.ShouldBe(await StoreKeyAsync(source, metadataName));
    }

    // A slice must override Key when it or a containing type is generic (DUCKY302): there is no derived key to pin.
    [Theory]
    [InlineData("[Persist] public sealed class CartSlice<T> : Slice<S> { protected override S Initial => new(0); }")]
    [InlineData("public static class Outer<T> { [Persist] public sealed class Cart : Slice<S> { protected override S Initial => new(0); } }")]
    public Task Ducky012_GenericSlice_NoAction(string slice) =>
        Verifier.VerifyNoActionAsync("using Ducky;\npublic sealed record S(int Count);\n" + slice);

    // A slice that a generator declares has no document to edit.
    [Fact]
    public Task Ducky012_GeneratedSlice_NoAction() =>
        CodeFixVerifier<StructuralAnalyzer, PersistKeyCodeFix, SliceGenerator>.VerifyNoActionAsync(
            "using Ducky.Blazor;\npublic static class Setup { public static void Configure(Ducky.DuckyBuilder d) => d.Persist<Gen.GeneratedSlice>(); }");

    // A slice declared with a semicolon body (its Initial inherited) gets braces around the inserted member.
    [Fact]
    public Task Ducky012_SemicolonBody_GetsBraces() =>
        Verifier.VerifyAsync(
            """
            using Ducky;

            public sealed record S(int Count);
            public abstract class Base : Slice<S> { protected override S Initial => new(0); }

            [Persist]
            public sealed class CartSlice : Base;
            """,
            """
            using Ducky;

            public sealed record S(int Count);
            public abstract class Base : Slice<S> { protected override S Initial => new(0); }

            [Persist]
            public sealed class CartSlice : Base
            {
                public override string Key => "cart";
            }
            """,
            "Pin key 'cart'");

    // No Fix All: a slice reported twice (its attribute and a Persist<T>() call) would get the override twice.
    [Fact]
    public void Ducky012_NoFixAll() => new PersistKeyCodeFix().GetFixAllProvider().ShouldBeNull();

    // The key under which a store built with the slice registers it.
    private static async Task<string> StoreKeyAsync(string source, string metadataName)
    {
        var compilation = GeneratorHarness.Compile(source);
        compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        using var image = new MemoryStream();
        compilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();
        image.Position = 0;
        var context = new AssemblyLoadContext("persist-key", isCollectible: true);
        try
        {
            var slice = context.LoadFromStream(image).GetType(metadataName)!;
            var add = typeof(DuckyBuilder).GetMethod(nameof(DuckyBuilder.AddSlice), Type.EmptyTypes)!.MakeGenericMethod(slice);
            await using var provider = new ServiceCollection().AddDucky(b => add.Invoke(b, null)).BuildServiceProvider();
            return provider.GetRequiredService<IStore>().State.Keys.ShouldHaveSingleItem();
        }
        finally
        {
            context.Unload();
        }
    }

    private sealed class SliceGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterPostInitializationOutput(static c => c.AddSource("GeneratedSlice.g.cs", """
                namespace Gen;
                public sealed record G(int N);
                public sealed class GeneratedSlice : Ducky.Slice<G> { protected override G Initial => new(0); }
                """));
    }
}
