using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Ducky.Shared.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ducky.Generators.Registration;

/// <summary>
/// A union-first type (ADR-0051) deriving directly from <c>Ducky.Slice&lt;TState, TAction&gt;</c>,
/// <c>Ducky.EffectGroup&lt;TAction&gt;</c> or, over a union, <c>Ducky.Effect&lt;TAction&gt;</c>, symbol-free.
/// Emitted as an override of
/// <c>RegisterCases</c> in its <see cref="Declarations"/> (outermost first, inside <see cref="Namespace"/>), one
/// <see cref="Registrations"/> line per case of the union (suppressing the <see cref="Suppressed"/> ids of the
/// [Experimental] and [Obsolete] cases besides CS0612/CS0618), when <see cref="Rule"/> is null; otherwise that diagnostic,
/// formatted with <see cref="Arguments"/>, at <see cref="Location"/>: DUCKY026 (not a union), DUCKY027 (not partial),
/// DUCKY029 (a case dispatch never matches), DUCKY030 (file-local), DUCKY031 (a hand-written <c>RegisterCases</c>) or
/// DUCKY032 (an error-obsolete case, union or constructor). A DUCKY027 carries the declarations that lack <c>partial</c> in
/// <see cref="Partial"/> (outermost first), its additional locations for the Ducky.CodeFixes fix (#336).
/// </summary>
internal sealed record UnionSliceModel(
    string Display, string HintName, string? Namespace, EquatableArray<string> Declarations, EquatableArray<string> Registrations,
    DiagnosticDescriptor? Rule, EquatableArray<string> Arguments, Location Location, EquatableArray<string> Suppressed = default,
    EquatableArray<PartialSite> Partial = default)
{
    private static readonly SymbolDisplayFormat _declaration = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    // The union-first bases: where the action type is among the type arguments, the hint-name suffix, the registration of
    // one case ({0}) through the expression that wraps the case value `a` into the action type ({1}), and whether the base
    // is also an ordinary type over a non-union action, which no union rule applies to.
    private static readonly ImmutableArray<Kind> _kinds =
    [
        new("Ducky.Slice`2", 1, "Slice<TState, TAction>", ".UnionSlice", "On<{0}>((s, a) => Reduce(s, {1}));"),
        new("Ducky.EffectGroup`1", 0, "EffectGroup<TAction>", ".UnionEffectGroup", "On<{0}>((a, c, t) => Handle({1}, c, t));"),
        new("Ducky.Effect`1", 0, "Effect<TAction>", ".UnionEffect", "OnCase<{0}>(a => {1});", UnionOnly: true),
    ];

    /// <summary>
    /// Null unless <paramref name="type"/>'s direct base is a union-first base with a closed action type, which
    /// <c>Effect&lt;TAction&gt;</c> is only over a union.
    /// </summary>
    public static UnionSliceModel? Classify(INamedTypeSymbol type, Compilation compilation, CancellationToken cancellationToken)
    {
        if (type.BaseType is not { } baseType
            || _kinds.FirstOrDefault(k => SymbolEqualityComparer.Default.Equals(baseType.OriginalDefinition, compilation.GetTypeByMetadataName(k.MetadataName))) is not { } kind)
        {
            return null;
        }

        // An open action type (a reusable generic base) has no cases to read; its concrete subclasses aren't generated
        // either, since only the direct derivation is.
        var action = baseType.TypeArguments[kind.ActionIndex];
        if (action is ITypeParameterSymbol)
        {
            return null;
        }

        // Effect<NonUnion> is the ordinary effect, valid in every shape: this comes before each rule below.
        var iunion = UnionCases.Resolve(compilation);
        var isUnion = UnionCases.IsUnion(action, iunion);
        if (kind.UnionOnly && !isUnion)
        {
            return null;
        }

        var display = type.ToDisplayString();
        var location = type.Locations[0];
        var model = new UnionSliceModel(display, IdentifierSanitizer.HintName(display) + kind.Suffix, null, default, default, null, default, location);
        UnionSliceModel Reported(DiagnosticDescriptor rule, params string[] arguments) => model with { Rule = rule, Arguments = new([display, .. arguments]) };

        var chain = new List<INamedTypeSymbol>();
        for (var t = type; t is not null; t = t.ContainingType)
        {
            chain.Insert(0, t);
        }

        // A file-local type can't span two files, so no generated declaration can extend it (its DUCKY023 is dropped).
        if (chain[0].IsFileLocal)
        {
            return Reported(RegistrationDiagnostics.FileLocal, chain[0].ToDisplayString());
        }

        if (!isUnion)
        {
            return Reported(RegistrationDiagnostics.NotUnion, kind.Display, action.ToDisplayString());
        }

        // Checked before partial: a hand-written override is the generator-off shape, which needs no partial.
        if (type.GetMembers("RegisterCases").Any(m => m is IMethodSymbol { Parameters.IsEmpty: true, IsGenericMethod: false }))
        {
            return Reported(RegistrationDiagnostics.HandWritten);
        }

        var notPartial = chain.Where(t => !t.DeclaringSyntaxReferences.All(r =>
                ((TypeDeclarationSyntax)r.GetSyntax(cancellationToken)).Modifiers.Any(SyntaxKind.PartialKeyword)))
            .Select(t => $"'{t.ToDisplayString()}'").ToList();
        if (notPartial.Count > 0)
        {
            return Reported(RegistrationDiagnostics.NotPartial, string.Join(", ", notPartial)) with { Partial = PartialSite.Of(chain, cancellationToken) };
        }

        // Dispatch matches an action's exact runtime type (ADR-0008): never an abstract type, an interface or object
        // (On<T> throws DUCKY307), nor a Nullable<T>, which boxes to its T. The first path to a case wins, since On<T>
        // takes one handler per type.
        var cases = UnionCases.Of(action, iunion);
        var undispatchable = cases.Where(c => c.Case.IsAbstract || c.Case.SpecialType == SpecialType.System_Object || c.Case.TypeKind == TypeKind.Dynamic
                || c.Case.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            .Select(c => $"'{c.Case.ToDisplayString()}'").ToList();
        if (undispatchable.Count > 0)
        {
            return Reported(RegistrationDiagnostics.Undispatchable, string.Join(", ", undispatchable));
        }

        // Every symbol the registrations name: the cases, the unions the wraps construct and the constructors they call,
        // their containing types, type arguments and array element types.
        var referenced = new List<ISymbol>();
        foreach (var (@case, _, path) in cases)
        {
            Referenced(@case, referenced);
            foreach (var step in path)
            {
                if (step is ITypeSymbol union)
                {
                    Referenced(union, referenced);
                }
                else
                {
                    referenced.Add(step);
                }
            }
        }

        // CS0619 can't be suppressed, so generated code can't name an error-obsolete symbol (the registration path skips
        // such a type the same way), unless the override sits in an obsolete type, where the compiler reports none.
        var obsolete = compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
        var errorObsolete = referenced.Where(s => RegistrationModel.IsErrorObsolete(s, obsolete)).Distinct(SymbolEqualityComparer.Default)
            .Select(s => $"'{s!.ToDisplayString()}'").ToList();
        var obsoleteContext = chain.Any(t => t.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, obsolete)));
        if (errorObsolete.Count > 0 && !obsoleteContext)
        {
            return Reported(RegistrationDiagnostics.ErrorObsolete, string.Join(", ", errorObsolete));
        }

        var registrations = cases.Select(c => string.Format(
            CultureInfo.InvariantCulture, kind.Registration, c.Case.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), c.Wrap("a")));
        return model with
        {
            Namespace = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString(),
            Declarations = new([.. chain.Select(t => $"partial {Keyword(t)} {t.ToDisplayString(_declaration)}")]),
            Registrations = new([.. registrations]),
            // An [Experimental] assembly or module marks every type it declares.
            Suppressed = new([.. RegistrationModel.SuppressedIds(referenced.SelectMany(s => new[] { s, s.ContainingAssembly, s.ContainingModule })
                    .OfType<ISymbol>().Distinct(SymbolEqualityComparer.Default), compilation)
                .Distinct().OrderBy(id => id, StringComparer.Ordinal)]),
        };
    }

    private static void Referenced(ITypeSymbol type, List<ISymbol> into)
    {
        if (type is IArrayTypeSymbol array)
        {
            Referenced(array.ElementType, into);
        }

        if (type is not INamedTypeSymbol named)
        {
            return;
        }

        into.Add(named);
        foreach (var argument in named.TypeArguments)
        {
            Referenced(argument, into);
        }

        if (named.ContainingType is { } containing)
        {
            Referenced(containing, into);
        }
    }

    private static string Keyword(INamedTypeSymbol type) =>
        (type.IsRecord ? "record " : string.Empty) + (type.TypeKind == TypeKind.Struct ? "struct" : type.TypeKind == TypeKind.Interface ? "interface" : "class");

    private sealed record Kind(string MetadataName, int ActionIndex, string Display, string Suffix, string Registration, bool UnionOnly = false);
}
