using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Ducky.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace Ducky.CodeFixes;

/// <summary>
/// The DUCKY012 fix (ADR-0031, ADR-0038): inserts <c>public override string Key =&gt; "&lt;key&gt;";</c> as the slice's
/// first member, with the key the analyzer derived (the diagnostic's <c>Key</c> property), so data already stored under
/// it survives. The slice is the one the <c>[Persist]</c> attribute is applied to, or the declaration a
/// <c>Persist&lt;T&gt;()</c> call's diagnostic names as additional location. Offered only when the analyzer gives a key
/// (not for a generic slice, nor for a slice declared outside the compilation's source) and the slice has a document.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp)]
public sealed class PersistKeyCodeFix : CodeFixProvider
{
    private const string Id = "DUCKY012";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = [Id];

    /// <inheritdoc />
    /// <remarks>None: a slice reported twice (its attribute and a <c>Persist&lt;T&gt;()</c> call) would get the override twice.</remarks>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc />
    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(StructuralAnalyzer.KeyProperty, out var key))
            {
                continue;
            }

            var declaration = diagnostic.AdditionalLocations.Count > 0 ? diagnostic.AdditionalLocations[0] : diagnostic.Location;
            // The analyzer's declaration is in the compilation's source, so it has a document; a generator's can't be edited.
            var document = context.Document.Project.Solution.GetDocument(declaration.SourceTree);
            if (document is SourceGeneratedDocument)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create($"Pin key '{key}'", ct => PinAsync(document!, declaration, key!, ct), Id),
                diagnostic);
        }

        return Task.CompletedTask;
    }

    private static async Task<Document> PinAsync(Document document, Location declaration, string key, CancellationToken cancellationToken)
    {
        var root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        // The attribute's span gives the attribute, the slice's identifier gives the declaration itself.
        var slice = root.FindNode(declaration.SourceSpan).FirstAncestorOrSelf<TypeDeclarationSyntax>()!;
        var member = SyntaxFactory.ParseMemberDeclaration(
                $"public override string Key => {SymbolDisplay.FormatLiteral(key, quote: true)};")!
            .WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)
            .WithAdditionalAnnotations(Formatter.Annotation);
        var updated = slice;
        // `class CartSlice : Base;` has no braces to hold a member.
        if (slice.OpenBraceToken.IsKind(SyntaxKind.None))
        {
            updated = slice
                .WithSemicolonToken(default)
                .WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
                .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken).WithTrailingTrivia(slice.SemicolonToken.TrailingTrivia));
        }

        updated = updated.WithMembers(updated.Members.Insert(0, member)).WithAdditionalAnnotations(Formatter.Annotation);
        return document.WithSyntaxRoot(root.ReplaceNode(slice, updated));
    }
}
