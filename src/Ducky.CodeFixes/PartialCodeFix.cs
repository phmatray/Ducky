using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ducky.CodeFixes;

/// <summary>
/// The missing-partial fix (#336, ADR-0038) for DUCKY027 (Ducky.Generators) and DUCKY101/DUCKY102 (Ducky.Draft.Generators),
/// which source generators report: one action adds <c>partial</c>, last among the modifiers (CS0267), to each type
/// declaration at the diagnostic's additional locations. The generators decide what to edit: they supply those locations
/// only when <c>partial</c> is all that is missing, so a DUCKY101 on a record struct, a class or a file-local type gets
/// none and no action. The ids are strings: this assembly never references Ducky.Draft.Generators.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp)]
public sealed class PartialCodeFix : CodeFixProvider
{
    private const string EquivalenceKey = "DuckyPartial";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["DUCKY027", "DUCKY101", "DUCKY102"];

    /// <inheritdoc />
    /// <remarks>None: one diagnostic per type, and sibling types share the containers their actions edit.</remarks>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false))!;
        foreach (var diagnostic in context.Diagnostics)
        {
            // A non-partial type has one declaration, and its containers enclose it: every location is in this document.
            var declarations = diagnostic.AdditionalLocations
                .Select(l => root.FindToken(l.SourceSpan.Start).Parent)
                .OfType<TypeDeclarationSyntax>()
                .ToList();
            if (declarations.Count == 0)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Make {string.Join(", ", declarations.Select(d => $"'{d.Identifier.ValueText}'"))} partial",
                    _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNodes(declarations, (_, updated) => AddPartial(updated)))),
                    EquivalenceKey),
                diagnostic);
        }
    }

    // `partial` takes the keyword's leading trivia (indentation, or a doc comment when there is no modifier or attribute).
    private static TypeDeclarationSyntax AddPartial(TypeDeclarationSyntax declaration) =>
        declaration
            .WithKeyword(declaration.Keyword.WithLeadingTrivia())
            .AddModifiers(SyntaxFactory.Token(declaration.Keyword.LeadingTrivia, SyntaxKind.PartialKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)));
}
