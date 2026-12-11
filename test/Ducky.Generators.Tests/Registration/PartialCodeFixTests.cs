using Ducky.CodeFixes;
using Ducky.Generators.Tests.Infrastructure;
using Ducky.TestSupport;

namespace Ducky.Generators.Tests.Registration;

// #336: the missing-partial fix on DUCKY027, a generator-reported diagnostic. The generator names the declarations to edit
// as additional locations; the fix adds `partial` to each, and the generator then registers the cases with no diagnostic.
public sealed class PartialCodeFixTests
{
    private const string Cart = """
        #pragma warning disable CS1591 // justification: undocumented test sources
        namespace App;
        public sealed record Cart(int Count);
        public sealed record AddItem(int Count);
        public sealed record Clear;
        public union CartAction(AddItem, Clear);

        """;

    private static Task VerifyAsync(string source, string fixedSource, string title) =>
        GeneratorCodeFixVerifier<PartialCodeFix, RegistrationGenerator>.VerifyAsync(s => GeneratorHarness.Compile(s), Cart + source, Cart + fixedSource, title);

    // AC2: a non-partial Slice<TState, TAction> nested in a non-partial class; the container comes first in the title.
    [Fact]
    public Task Ducky027_NestedSlice_BothBecomePartial() => VerifyAsync(
        """
        public static class Holder
        {
            public sealed class CartSlice : Ducky.Slice<Cart, CartAction>
            {
                protected override Cart Initial => new(0);
                protected override Cart Reduce(Cart state, CartAction action) => state;
            }
        }
        """,
        """
        public static partial class Holder
        {
            public sealed partial class CartSlice : Ducky.Slice<Cart, CartAction>
            {
                protected override Cart Initial => new(0);
                protected override Cart Reduce(Cart state, CartAction action) => state;
            }
        }
        """,
        "Make 'Holder', 'CartSlice' partial");

    // `partial` goes last among the modifiers (CS0267), after the attributes; with no modifier it takes the keyword's trivia.
    [Fact]
    public Task Ducky027_AttributedEffectGroup_BecomesPartial() => VerifyAsync(
        """
        /// <summary>Effects.</summary>
        [System.Serializable]
        sealed class CartEffects : Ducky.EffectGroup<CartAction>
        {
            public override System.Threading.Tasks.Task Handle(CartAction action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) =>
                System.Threading.Tasks.Task.CompletedTask;
        }
        """,
        """
        /// <summary>Effects.</summary>
        [System.Serializable]
        sealed partial class CartEffects : Ducky.EffectGroup<CartAction>
        {
            public override System.Threading.Tasks.Task Handle(CartAction action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) =>
                System.Threading.Tasks.Task.CompletedTask;
        }
        """,
        "Make 'CartEffects' partial");

    [Fact]
    public Task Ducky027_NoModifier_BecomesPartial() => VerifyAsync(
        """
        class CartEffects : Ducky.EffectGroup<CartAction>
        {
            public override System.Threading.Tasks.Task Handle(CartAction action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) =>
                System.Threading.Tasks.Task.CompletedTask;
        }
        """,
        """
        partial class CartEffects : Ducky.EffectGroup<CartAction>
        {
            public override System.Threading.Tasks.Task Handle(CartAction action, Ducky.EffectContext context, System.Threading.CancellationToken cancellationToken) =>
                System.Threading.Tasks.Task.CompletedTask;
        }
        """,
        "Make 'CartEffects' partial");

    // No fix-all: sibling types' actions would each edit their shared containers.
    [Fact]
    public void PartialFix_NoFixAll() => new PartialCodeFix().GetFixAllProvider().ShouldBeNull();
}
