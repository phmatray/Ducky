using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ducky.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;

namespace Ducky.CodeFixes;

/// <summary>
/// The DUCKY006 fix (ADR-0038, ADR-0022): one action adds a <c>[JsonSerializable(typeof(T))]</c> for each type the
/// diagnostics of the <c>UseJson</c> argument name (their <c>Type</c> property) to the context's first declaration in
/// source, after its attributes, in ordinal order. The IDE passes every diagnostic of one span together. Offered only when
/// the argument's type is declared in source: a <c>JsonTypeInfoResolver.Combine</c> (typed <c>IJsonTypeInfoResolver</c>)
/// or a context from metadata gets none.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp)]
public sealed class JsonContextCodeFix : CodeFixProvider
{
    private const string Id = "DUCKY006";
    private const string Attribute = "global::System.Text.Json.Serialization.JsonSerializable";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = [Id];

    /// <inheritdoc />
    /// <remarks>None: one action already adds every missing type of its argument.</remarks>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false))!;
        var model = (await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false))!;
        var type = model.GetTypeInfo(root.FindNode(context.Span, getInnermostNodeForTie: true), context.CancellationToken).Type!;
        // The user's parts precede the System.Text.Json generator's, which has no document.
        var solution = context.Document.Project.Solution;
        var document = type.DeclaringSyntaxReferences.Select(r => solution.GetDocument(r.SyntaxTree)).OfType<Document>().FirstOrDefault();
        if (document is null)
        {
            return;
        }

        var types = context.Diagnostics.Select(d => d.Properties[JsonContextAnalyzer.TypeProperty]!).OrderBy(t => t, StringComparer.Ordinal).ToList();
        context.RegisterCodeFix(
            CodeAction.Create(
                $"Add {types.Count} missing type{(types.Count == 1 ? "" : "s")} to '{type.Name}'",
                ct => AddAsync(document, type, types, ct),
                Id),
            context.Diagnostics);
    }

    private static async Task<Document> AddAsync(Document document, ITypeSymbol type, List<string> types, CancellationToken cancellationToken)
    {
        var root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        var declaration = (TypeDeclarationSyntax)await type.DeclaringSyntaxReferences.First(r => r.SyntaxTree == root.SyntaxTree)
            .GetSyntaxAsync(cancellationToken).ConfigureAwait(false);
        var lists = types.Select(t => SyntaxFactory.AttributeList(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.Attribute(SyntaxFactory.ParseName(Attribute), SyntaxFactory.ParseAttributeArgumentList($"(typeof({t}))"))))
            .WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)
            .WithAdditionalAnnotations(Simplifier.Annotation, Formatter.Annotation));
        // The declaration's leading trivia (indentation, doc comment) stays in front of its first attribute list.
        var updated = declaration.WithoutLeadingTrivia().AddAttributeLists([.. lists]).WithLeadingTrivia(declaration.GetLeadingTrivia());
        return document.WithSyntaxRoot(root.ReplaceNode(declaration, updated));
    }
}
