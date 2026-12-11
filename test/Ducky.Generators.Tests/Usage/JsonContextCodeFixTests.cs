using System.Text.Json.SourceGeneration;
using Ducky.CodeFixes;
using Verifier = Ducky.Generators.Tests.Infrastructure.CodeFixVerifier<Ducky.Generators.JsonContextAnalyzer, Ducky.CodeFixes.JsonContextCodeFix, System.Text.Json.SourceGeneration.JsonSourceGenerator>;

namespace Ducky.Generators.Tests.Usage;

// The DUCKY006 fix (ADR-0038, ADR-0022): one action adds a [JsonSerializable(typeof(T))] per missing type of the UseJson
// argument to the source-declared context, after its attributes and in ordinal order of the qualified names, and the fixed
// source reports no DUCKY006.
public sealed class JsonContextCodeFixTests
{
    private static string Source(string context, string argument, string types = "") => $$"""
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using Ducky;
        using Microsoft.Extensions.DependencyInjection;

        namespace Shop;

        public sealed record Unrelated(int X);
        {{types}}
        {{context}}

        public static class Startup
        {
            public static void Configure(IServiceCollection services) => services.AddDucky(b => b.UseJson({{argument}}));
        }
        """;

    private const string Three = """
        [DuckyAction] public sealed record TypeSearch(string Text);
        public static class Feature { [DuckyAction] public sealed record Reset; }
        public sealed record Cart(int Items);
        public sealed class CartSlice : Slice<Cart> { protected override Cart Initial => new(0); }
        """;

    // AC2: three missing types, one action applied once, the three attributes after the existing one and no DUCKY006 left;
    // the doc comment stays in front of the first attribute.
    [Fact]
    public Task Ducky006_ThreeMissingTypes_OneActionAddsThemAll() =>
        Verifier.VerifyAsync(
            Source("""
                /// <summary>The shop's JSON context.</summary>
                [JsonSerializable(typeof(Unrelated))]
                public sealed partial class ShopJson : JsonSerializerContext;
                """, "ShopJson.Default", Three),
            Source("""
                /// <summary>The shop's JSON context.</summary>
                [JsonSerializable(typeof(Unrelated))]
                [JsonSerializable(typeof(Cart))]
                [JsonSerializable(typeof(Feature.Reset))]
                [JsonSerializable(typeof(TypeSearch))]
                public sealed partial class ShopJson : JsonSerializerContext;
                """, "ShopJson.Default", Three),
            "Add 3 missing types to 'ShopJson'");

    // One missing type, the title says so; a nested context written on one line gets the attribute on its own line, indented.
    [Fact]
    public Task Ducky006_OneMissingType_Added() =>
        Verifier.VerifyAsync(
            Source("public static partial class Json { [JsonSerializable(typeof(Unrelated))] internal sealed partial class ShopJson : JsonSerializerContext; }",
                "Json.ShopJson.Default", "[DuckyAction] public sealed record Placed(int Id);"),
            Source("""
                public static partial class Json { [JsonSerializable(typeof(Unrelated))]
                    [JsonSerializable(typeof(Placed))]
                    internal sealed partial class ShopJson : JsonSerializerContext; }
                """, "Json.ShopJson.Default", "[DuckyAction] public sealed record Placed(int Id);"),
            "Add 1 missing type to 'ShopJson'");

    // AC3: a Combine names several contexts, so no action is offered (choosing one is out of scope).
    [Fact]
    public Task Ducky006_Combine_NoAction() =>
        Verifier.VerifyNoActionAsync(Source("""
            [JsonSerializable(typeof(Unrelated))] public sealed partial class AJson : JsonSerializerContext;
            [JsonSerializable(typeof(Unrelated))] public sealed partial class BJson : JsonSerializerContext;
            """, "JsonTypeInfoResolver.Combine(AJson.Default, BJson.Default)", Three));

    // No Fix All: one action already adds every missing type of its argument.
    [Fact]
    public void Ducky006_NoFixAll() => new JsonContextCodeFix().GetFixAllProvider().ShouldBeNull();
}
