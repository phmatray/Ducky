using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ducky.Generators;

/// <summary>
/// DUCKY033 (SPEC §16.2, #365): suppresses CA1849 and VSTHRD103 on a call to <c>Dispatch</c> declared by
/// <c>Ducky.IDispatcher</c> or a type implementing it (<c>IStore</c>, <c>EffectContext</c>, <c>TestStore</c>…). Both rules
/// pair it with its <c>DispatchAsync</c> sibling and report it in async code as blocking, but <c>Dispatch</c> only
/// enqueues the action and never blocks. Neither reports the protected <c>Dispatch</c> of <c>DuckyComponent</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DispatchSuppressor : DiagnosticSuppressor
{
    private const string Id = "DUCKY033";
    private const string Justification = "Dispatch enqueues the action and returns: it never blocks, so it needs no DispatchAsync in async code";

    /// <inheritdoc />
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } =
        [new(Id, "CA1849", Justification), new(Id, "VSTHRD103", Justification)];

    /// <inheritdoc />
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        // Null without a Ducky reference, matching no type.
        var dispatcher = context.Compilation.GetTypeByMetadataName("Ducky.IDispatcher");
        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            // Both rules report in source, at the invocation (CA1849) or at the invoked name (VSTHRD103); either binds to the
            // method. A diagnostic on anything else there (VSTHRD103 on a .Result in Dispatch's argument) binds to another symbol.
            var tree = diagnostic.Location.SourceTree!;
            var node = tree.GetRoot(context.CancellationToken).FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (context.GetSemanticModel(tree).GetSymbolInfo(node, context.CancellationToken).Symbol is IMethodSymbol { Name: "Dispatch" } method
                && method.ContainingType.AllInterfaces.Append(method.ContainingType).Contains(dispatcher, SymbolEqualityComparer.Default))
            {
                context.ReportSuppression(Suppression.Create(SupportedSuppressions.First(d => d.SuppressedDiagnosticId == diagnostic.Id), diagnostic));
            }
        }
    }
}
