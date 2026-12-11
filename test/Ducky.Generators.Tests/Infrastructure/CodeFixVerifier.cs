using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ducky.Generators.Tests.Infrastructure;

// Code-fix verifier for Ducky.CodeFixes (ADR-0038), modeled on AnalyzerVerifier and over its references, run the way the
// IDE runs a fix: the workspace runs TGenerator (DUCKY006 and its fix read the System.Text.Json generator's output), and
// every diagnostic of TFix's ids on one span goes to one RegisterCodeFixesAsync. Microsoft's CSharpCodeFixTest can't stand
// in: it passes one diagnostic per call and its workspace runs no generator. Source in, the one action applied once,
// fixed source out; the fixed source must report none of the fixed diagnostics.
internal static class CodeFixVerifier<TAnalyzer, TFix, TGenerator>
    where TAnalyzer : DiagnosticAnalyzer, new()
    where TFix : CodeFixProvider, new()
    where TGenerator : IIncrementalGenerator, new()
{
    public static async Task VerifyAsync(string source, string fixedSource, string title)
    {
        var ct = TestContext.Current.CancellationToken;
        var (document, diagnostics) = await DiagnoseAsync(source);
        diagnostics.ShouldNotBeEmpty();

        var actions = await ActionsAsync(document, diagnostics);
        var action = actions.ShouldHaveSingleItem();
        action.Title.ShouldBe(title);
        var operation = (await action.GetOperationsAsync(ct)).OfType<ApplyChangesOperation>().ShouldHaveSingleItem();
        var text = await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync(ct);
        // The formatter writes the workspace's new line (Environment.NewLine): the repository's sources are LF.
        text.ToString().ReplaceLineEndings("\n").ShouldBe(fixedSource);

        (await DiagnoseAsync(fixedSource)).Diagnostics.ShouldBeEmpty();
    }

    public static async Task VerifyNoActionAsync(string source)
    {
        var (document, diagnostics) = await DiagnoseAsync(source);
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

    // The diagnostics of TFix's ids that TAnalyzer reports on the generator-updated compilation of a one-document project.
    private static async Task<(Document Document, ImmutableArray<Diagnostic> Diagnostics)> DiagnoseAsync(string source)
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = new AdhocWorkspace();
        var project = workspace.CurrentSolution
            .AddProject("Consumer", "Consumer", LanguageNames.CSharp)
            .WithParseOptions(GeneratorHarness.ParseOptions)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
            .WithMetadataReferences(AnalyzerVerifier<TAnalyzer>.References)
            .AddAnalyzerReference(new GeneratorReference());
        var document = project.AddDocument("Test0.cs", source);
        var compilation = (await document.Project.GetCompilationAsync(ct))!;
        // A source that doesn't compile (a context the generator skipped) would report no DUCKY006 and prove nothing.
        compilation.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ShouldBeEmpty();
        var ids = new TFix().FixableDiagnosticIds;
        var diagnostics = await compilation.WithAnalyzers([new TAnalyzer()]).GetAnalyzerDiagnosticsAsync(ct);
        return (document, [.. diagnostics.Where(d => ids.Contains(d.Id))]);
    }

    private sealed class GeneratorReference : AnalyzerReference
    {
        public override string FullPath => typeof(TGenerator).Assembly.Location;

        public override object Id => typeof(TGenerator);

        public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzersForAllLanguages() => [];

        public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(string language) => [];

        // One instance: the workspace keys its generator state by it.
        private readonly ImmutableArray<ISourceGenerator> _generators = [new TGenerator().AsSourceGenerator()];

        public override ImmutableArray<ISourceGenerator> GetGeneratorsForAllLanguages() => _generators;

        public override ImmutableArray<ISourceGenerator> GetGenerators(string language) => _generators;
    }
}
