using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;

namespace Ducky.TestSupport;

// Code-fix verifier for fixes on generator-reported diagnostics (#336, ADR-0038), linked into both generator test projects.
// A workspace keeps those diagnostics out of Compilation.GetDiagnostics: the IDE reads them from the generator run
// (Roslyn's GeneratorDiagnosticsPlaceholderAnalyzer, dotnet/roslyn#67953) and hands them to the provider like an
// analyzer's. This runs the generator the same way, over the document's own tree, and passes every diagnostic of TFix's ids
// on one span to one RegisterCodeFixesAsync. Source in, the one action applied once, fixed source out; the generator must
// then report nothing and its output compile clean.
internal static class GeneratorCodeFixVerifier<TFix, TGenerator>
    where TFix : CodeFixProvider, new()
    where TGenerator : IIncrementalGenerator, new()
{
    // `compile` is the test project's GeneratorHarness.Compile: its references and options become the workspace project's.
    public static async Task VerifyAsync(Func<string, CSharpCompilation> compile, string source, string fixedSource, string title)
    {
        var ct = TestContext.Current.CancellationToken;
        var (document, diagnostics) = await DiagnoseAsync(compile, source);
        diagnostics.ShouldNotBeEmpty();

        var action = (await ActionsAsync(document, diagnostics)).ShouldHaveSingleItem();
        action.Title.ShouldBe(title);
        var operation = (await action.GetOperationsAsync(ct)).OfType<ApplyChangesOperation>().ShouldHaveSingleItem();
        var text = (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync(ct)).ToString();
        text.ShouldBe(fixedSource);

        CSharpGeneratorDriver.Create([new TGenerator().AsSourceGenerator()], parseOptions: (CSharpParseOptions)compile("").SyntaxTrees.First().Options)
            .RunGeneratorsAndUpdateCompilation(compile(fixedSource), out var output, out var generated, ct);
        generated.Select(d => d.ToString()).ShouldBeEmpty();
        output.GetDiagnostics(ct).Where(d => d.Severity != DiagnosticSeverity.Hidden).Select(d => d.ToString()).ShouldBeEmpty();
    }

    public static async Task VerifyNoActionAsync(Func<string, CSharpCompilation> compile, string source)
    {
        var (document, diagnostics) = await DiagnoseAsync(compile, source);
        diagnostics.ShouldNotBeEmpty();
        (await ActionsAsync(document, diagnostics)).ShouldBeEmpty();
    }

    private static async Task<List<CodeAction>> ActionsAsync(Document document, ImmutableArray<Diagnostic> diagnostics)
    {
        var actions = new List<CodeAction>();
        foreach (var span in diagnostics.GroupBy(d => d.Location.SourceSpan))
        {
            await new TFix().RegisterCodeFixesAsync(new CodeFixContext(
                document, span.Key, [.. span], (a, _) => actions.Add(a), TestContext.Current.CancellationToken));
        }
        return actions;
    }

    // The diagnostics of TFix's ids that TGenerator reports on a one-document project's compilation.
    private static async Task<(Document Document, ImmutableArray<Diagnostic> Diagnostics)> DiagnoseAsync(Func<string, CSharpCompilation> compile, string source)
    {
        var ct = TestContext.Current.CancellationToken;
        var template = compile(source);
        var parseOptions = (CSharpParseOptions)template.SyntaxTrees.First().Options;
        var document = new AdhocWorkspace().CurrentSolution
            .AddProject("Consumer", "Consumer", LanguageNames.CSharp)
            .WithParseOptions(parseOptions)
            .WithCompilationOptions(template.Options)
            .WithMetadataReferences(template.References)
            .AddDocument("Test0.cs", source);
        var compilation = (await document.Project.GetCompilationAsync(ct))!;
        CSharpGeneratorDriver.Create([new TGenerator().AsSourceGenerator()], parseOptions: parseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics, ct);
        var ids = new TFix().FixableDiagnosticIds;
        return (document, [.. diagnostics.Where(d => ids.Contains(d.Id))]);
    }
}
