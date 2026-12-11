using Ducky.CodeFixes;
using Ducky.Draft.Generators.Tests.Infrastructure;
using Ducky.TestSupport;

namespace Ducky.Draft.Generators.Tests;

// #336: the missing-partial fix on DUCKY101 and DUCKY102, generator-reported diagnostics. The generator names the
// declarations to edit as additional locations, and only when `partial` is all DUCKY101 is missing: a record struct, a class
// or a file-local type gets none. After the fix the generator emits the draft with no diagnostic.
public sealed class PartialCodeFixTests
{
    private const string Prefix = "#pragma warning disable CS1591 // justification: undocumented test sources\nnamespace App;\n";

    private static Task VerifyAsync(string source, string fixedSource, string title) =>
        GeneratorCodeFixVerifier<PartialCodeFix, DraftGenerator>.VerifyAsync(s => GeneratorHarness.Compile(s), Prefix + source, Prefix + fixedSource, title);

    private static Task VerifyNoActionAsync(string source) =>
        GeneratorCodeFixVerifier<PartialCodeFix, DraftGenerator>.VerifyNoActionAsync(s => GeneratorHarness.Compile(s), Prefix + source);

    // AC3: DUCKY101 on a non-partial [Draftable] record class.
    [Fact]
    public Task Ducky101_NonPartialRecord_BecomesPartial() => VerifyAsync(
        "[Ducky.Draft.Draftable] public sealed record Todo(int Id);",
        "[Ducky.Draft.Draftable] public sealed partial record Todo(int Id);",
        "Make 'Todo' partial");

    // DUCKY101 comes before DUCKY102: one action fixes both, so no DUCKY102 follows.
    [Fact]
    public Task Ducky101_NonPartialRecordInNonPartialClass_BothBecomePartial() => VerifyAsync(
        "public class Host { [Ducky.Draft.Draftable] public sealed record Item(int Id); }",
        "public partial class Host { [Ducky.Draft.Draftable] public sealed partial record Item(int Id); }",
        "Make 'Host', 'Item' partial");

    // AC3: DUCKY102, every non-partial containing type.
    [Fact]
    public Task Ducky102_NonPartialContainers_BecomePartial() => VerifyAsync(
        "public class Outer { public class Host { [Ducky.Draft.Draftable] public sealed partial record Item(int Id); } }",
        "public partial class Outer { public partial class Host { [Ducky.Draft.Draftable] public sealed partial record Item(int Id); } }",
        "Make 'Outer', 'Host' partial");

    // AC3: `partial` is not all a record struct, a class or a file-local type is missing.
    [Theory]
    [InlineData("[Ducky.Draft.Draftable] public record struct Point(int X);")]
    [InlineData("[Ducky.Draft.Draftable] public sealed class Todo { }")]
    [InlineData("[Ducky.Draft.Draftable] file sealed record Todo(int Id);")]
    [InlineData("file class Host { [Ducky.Draft.Draftable] public sealed record Item(int Id); }")]
    public Task Ducky101_NotOnlyPartialMissing_NoAction(string source) => VerifyNoActionAsync(source);
}
