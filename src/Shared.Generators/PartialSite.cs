using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ducky.Shared.Generators;

/// <summary>
/// The identifier of a type declaration that lacks <c>partial</c>, reported as an additional location of a missing-partial
/// diagnostic (DUCKY027, DUCKY101, DUCKY102) for the Ducky.CodeFixes fix that adds it (#336). A record, so an
/// <see cref="EquatableArray{T}"/> of them compares by value (<see cref="Location"/> is not <c>IEquatable</c>) and the
/// diagnostic's model still caches (GEN-06).
/// </summary>
internal sealed record PartialSite(Location Location)
{
    /// <summary>The declarations of <paramref name="types"/> without <c>partial</c>, in the given order.</summary>
    public static EquatableArray<PartialSite> Of(IEnumerable<INamedTypeSymbol> types, CancellationToken cancellationToken) =>
        new([.. types.SelectMany(t => t.DeclaringSyntaxReferences)
            .Select(r => (TypeDeclarationSyntax)r.GetSyntax(cancellationToken))
            .Where(d => !d.Modifiers.Any(SyntaxKind.PartialKeyword))
            .Select(d => new PartialSite(d.Identifier.GetLocation()))]);
}
