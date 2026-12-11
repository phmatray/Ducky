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

/// <summary>A [Persist] or [Prerender] (<see cref="Attribute"/>) on a type, symbol-free, for DUCKY022 at <see cref="Location"/>.</summary>
internal sealed record AttributeModel(string Attribute, string Display, bool IsSlice, Location Location)
{
    public static AttributeModel From(GeneratorAttributeSyntaxContext context, string attribute)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        return new(attribute, type.ToDisplayString(),
            RegistrationModel.Derives(type, context.SemanticModel.Compilation.GetTypeByMetadataName("Ducky.Slice")),
            ((TypeDeclarationSyntax)context.TargetNode).Identifier.GetLocation());
    }
}

/// <summary>
/// The compilation-wide inputs of GEN-02: the sanitized assembly name, which gated methods resolve, whether the language
/// version has extension blocks (C# 14) and the names a state property can't take (#332).
/// </summary>
internal sealed record RegistrationGates(string Assembly, bool Persist, bool Prerender, bool Reactive, bool Extensions = false, EquatableArray<string> Reserved = default)
{
    public const string PersistMethod = "Ducky.Blazor.DuckyBlazorBuilderExtensions.PersistAttributeDefaults<TSlice>(DuckyBuilder, Action<PersistOptions>)";
    public const string PrerenderMethod = "Ducky.Blazor.DuckyBlazorBuilderExtensions.Prerender<TSlice>(DuckyBuilder)";
    public const string ReactiveMethod = "Ducky.Reactive.DuckyReactiveExtensions.AddReactiveEffect<TEffect>(DuckyBuilder)";

    private const string Blazor = "Ducky.Blazor.DuckyBlazorBuilderExtensions";

    public static RegistrationGates From(Compilation compilation) => new(
        AssemblyNameSanitizer.Sanitize(compilation.AssemblyName),
        Resolves(compilation, Blazor, "Public PersistAttributeDefaults`1(Ducky.DuckyBuilder, System.Action<Ducky.Blazor.PersistOptions>)"),
        Resolves(compilation, Blazor, "Public Prerender`1(Ducky.DuckyBuilder)"),
        Resolves(compilation, "Ducky.Reactive.DuckyReactiveExtensions", "Public AddReactiveEffect`1(Ducky.DuckyBuilder)"),
        ((CSharpCompilation)compilation).LanguageVersion >= LanguageVersion.CSharp14,
        new([.. ReservedNames(compilation)]));

    // C# binds an accessible instance member before an extension property, so a state property named like a public
    // instance member of StateSnapshot (or of object) could never be read.
    private static ImmutableArray<string> Receivers => ["Ducky.StateSnapshot", "System.Object"];

    private static IEnumerable<string> ReservedNames(Compilation compilation) =>
        Receivers
            .Select(compilation.GetTypeByMetadataName)
            .OfType<INamedTypeSymbol>()
            .SelectMany(t => t.GetMembers())
            .Where(m => m.DeclaredAccessibility == Accessibility.Public && m.CanBeReferencedByName && !m.IsStatic)
            .Select(m => m.Name)
            .Distinct()
            .OrderBy(n => n, StringComparer.Ordinal);

    // Gated on the exact method symbol (accessibility, name, arity, parameter types), never on the extension type: no
    // reference, or a skewed or older package without the method, is DUCKY022 instead of CS0117 in generated code.
    private static bool Resolves(Compilation compilation, string type, string signature) =>
        compilation.GetTypeByMetadataName(type)?.GetMembers().OfType<IMethodSymbol>()
            .Any(m => $"{m.DeclaredAccessibility} {m.Name}`{m.Arity}({string.Join(", ", m.Parameters.Select(p => p.Type.ToDisplayString()))})" == signature) == true;
}

/// <summary>
/// One slice or effect GEN-02 registers (<see cref="Excluded"/> null) or reports as DUCKY023 (the reason), symbol-free.
/// <see cref="Suppressed"/> holds the DiagnosticIds of its [Obsolete] and [Experimental] attributes and those of its
/// containing types, which the generated registration has to suppress besides CS0612/CS0618 (GEN-06).
/// <see cref="Prerender"/> is true for a registered slice carrying [Prerender] (on any of its partial declarations), and
/// <see cref="Persist"/> holds the PersistAttributeDefaults&lt;T&gt; delegate of one carrying [Persist] (null without it).
/// <see cref="Reactive"/> is true for a <c>ReactiveEffect</c>, registered through AddReactiveEffect&lt;T&gt; (stage 16).
/// <see cref="Location"/> keeps its tree: it compares by tree reference and span, so the model stays equal while its file
/// is unchanged, and a diagnostic lands in that exact tree (never re-found by path: trees may share one, INV-25).
/// </summary>
internal sealed record RegistrationModel(string Type, string Display, bool IsSlice, string? Excluded, Location Location, EquatableArray<string> Suppressed = default, bool Prerender = false, string? Persist = null, bool Reactive = false, StateAccessor? State = null)
{
    public const string FileLocal = "it is file-local, so the generated registration can't reference it";
    public const string NoConstructor = "a slice needs a public parameterless constructor that new() can call (one marked [SetsRequiredMembers] when the slice has required members)";

    /// <summary>
    /// Classifies <paramref name="type"/>: null unless it is a non-abstract, non-generic slice, effect or reactive effect
    /// (a <c>Ducky.Reactive.ReactiveEffect</c>, when that type resolves) that generated code may reference (accessible from
    /// the assembly, neither it nor a containing type error-obsolete), and an effect or reactive effect without a public
    /// constructor is skipped (SPEC §16.1). DUCKY016 counts the registered ones (no reason).
    /// </summary>
    public static RegistrationModel? Classify(INamedTypeSymbol type, Compilation compilation)
    {
        var isSlice = Derives(type, compilation.GetTypeByMetadataName("Ducky.Slice"));
        var isEffect = Derives(type, compilation.GetTypeByMetadataName("Ducky.Effect"));
        var isReactive = Derives(type, compilation.GetTypeByMetadataName("Ducky.Reactive.ReactiveEffect"));
        var containing = Chain(type, t => t.ContainingType).ToList();
        var obsolete = compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
        if (!(isSlice || isEffect || isReactive) || type.IsAbstract || type.IsGenericType ||
            containing.Any(t => IsErrorObsolete(t, obsolete)))
        {
            return null;
        }

        var name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var display = type.ToDisplayString();
        var location = type.Locations[0];

        // Accessibility doesn't model `file`, so the outermost type's IsFileLocal is checked first.
        if (containing[containing.Count - 1].IsFileLocal)
        {
            return new(name, display, isSlice, FileLocal, location, Reactive: isReactive);
        }

        var constructors = type.InstanceConstructors.Where(c => c.DeclaredAccessibility == Accessibility.Public).ToList();
        if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly) || !(isSlice || constructors.Count > 0))
        {
            return null;
        }

        // new() ignores a constructor that leaves a required member unset (CS9040).
        var required = Chain(type, t => t.BaseType).SelectMany(t => t.GetMembers()).Any(m => m is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true });
        var setsRequired = compilation.GetTypeByMetadataName("System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute");
        if (isSlice && !constructors.Any(c => c.Parameters.IsEmpty && (!required || Has(c, setsRequired))))
        {
            return new(name, display, isSlice, NoConstructor, location);
        }

        var suppressed = SuppressedIds(containing, compilation);
        var persistAttribute = compilation.GetTypeByMetadataName("Ducky.PersistAttribute");
        var persist = isSlice ? type.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, persistAttribute)) : null;
        return new(name, display, isSlice, null, location, new([.. suppressed]),
            isSlice && Has(type, compilation.GetTypeByMetadataName("Ducky.PrerenderAttribute")),
            persist is null ? null : PersistDefaults(persist), isReactive, isSlice ? StateAccessor.From(type, compilation) : null);
    }

    // Only the named arguments written in [Persist(...)], in written order, never a default (SPEC §16.1): `o => { }` for a
    // bare [Persist].
    private static string PersistDefaults(AttributeData persist) =>
        "o => { " + string.Concat(persist.NamedArguments.Select(a => $"o.{a.Key} = {Literal(a.Value)}; ")) + "}";

    // An enum value is cast from its underlying constant: no member lookup, and it still parses when negative.
    private static string Literal(TypedConstant value) => value.Kind == TypedConstantKind.Enum
        ? $"({value.Type!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})({Convert.ToString(value.Value, CultureInfo.InvariantCulture)})"
        : value.ToCSharpString();

    /// <summary>
    /// The DiagnosticIds generated code referencing <paramref name="types"/> has to suppress besides CS0612/CS0618 (GEN-06):
    /// <c>[Obsolete(DiagnosticId = "X")]</c> reports X instead of CS0618 (an empty id keeps CS0618), <c>[Experimental("X")]</c> X.
    /// </summary>
    public static IEnumerable<string> SuppressedIds(IEnumerable<ISymbol> types, Compilation compilation)
    {
        var obsolete = compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
        var experimental = compilation.GetTypeByMetadataName("System.Diagnostics.CodeAnalysis.ExperimentalAttribute");
        return types.SelectMany(t => t.GetAttributes()).SelectMany(a =>
                SymbolEqualityComparer.Default.Equals(a.AttributeClass, experimental) ? a.ConstructorArguments.Select(c => c.Value) :
                SymbolEqualityComparer.Default.Equals(a.AttributeClass, obsolete) ? a.NamedArguments.Where(n => n.Key == "DiagnosticId").Select(n => n.Value.Value) :
                [])
            .OfType<string>().Where(id => id.Length > 0);
    }

    /// <summary>Whether <paramref name="symbol"/> carries <c>[Obsolete(…, true)]</c>, which generated code can't reference (CS0619).</summary>
    public static bool IsErrorObsolete(ISymbol symbol, INamedTypeSymbol? obsolete) =>
        symbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, obsolete) && a.ConstructorArguments.Any(c => true.Equals(c.Value)));

    /// <summary>Whether <paramref name="type"/> derives from <paramref name="baseType"/>.</summary>
    public static bool Derives(INamedTypeSymbol type, INamedTypeSymbol? baseType) =>
        Chain(type.BaseType, t => t.BaseType).Contains(baseType, SymbolEqualityComparer.Default);

    private static bool Has(ISymbol symbol, INamedTypeSymbol? attribute) =>
        symbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attribute));

    internal static IEnumerable<INamedTypeSymbol> Chain(INamedTypeSymbol? type, Func<INamedTypeSymbol, INamedTypeSymbol?> next)
    {
        for (; type is not null; type = next(type))
        {
            yield return type;
        }
    }
}

/// <summary>
/// The <c>StateSnapshot</c> extension property of a registered slice's state type (#332), symbol-free: the fully qualified
/// <see cref="Type"/>, its <see cref="Display"/> name, its <see cref="Namespace"/> (null for the global one), the property
/// <see cref="Name"/> (the type's name without a trailing <c>State</c>), whether it is <see cref="Public"/> (else internal),
/// and the DiagnosticIds of the [Obsolete]/[Experimental] attributes of the type and its containing types (GEN-06).
/// </summary>
internal sealed record StateAccessor(string Type, string Display, string? Namespace, string Name, bool Public, EquatableArray<string> Suppressed)
{
    private static readonly SymbolDisplayFormat _namespaceFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);

    /// <summary>
    /// The accessor of <paramref name="slice"/>'s <c>TState</c>, or null (no property, no diagnostic) when generated code in
    /// its namespace can't name it: a generic, array, file-local, inaccessible or error-obsolete type, or one declared in
    /// another assembly, which generates its own properties.
    /// </summary>
    public static StateAccessor? From(INamedTypeSymbol slice, Compilation compilation)
    {
        var definition = compilation.GetTypeByMetadataName("Ducky.Slice`1");
        var argument = RegistrationModel.Chain(slice.BaseType, t => t.BaseType)
            .First(t => SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, definition)).TypeArguments[0];
        if (argument is not INamedTypeSymbol { IsGenericType: false } state ||
            !SymbolEqualityComparer.Default.Equals(state.ContainingAssembly, compilation.Assembly))
        {
            return null;
        }

        var containing = RegistrationModel.Chain(state, t => t.ContainingType).ToList();
        var obsolete = compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
        if (containing[containing.Count - 1].IsFileLocal || !compilation.IsSymbolAccessibleWithin(state, compilation.Assembly) ||
            containing.Any(t => RegistrationModel.IsErrorObsolete(t, obsolete)))
        {
            return null;
        }

        var name = state.Name.Length > "State".Length && state.Name.EndsWith("State", StringComparison.Ordinal)
            ? state.Name.Substring(0, state.Name.Length - "State".Length)
            : state.Name;
        return new(
            state.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            state.ToDisplayString(),
            state.ContainingNamespace.IsGlobalNamespace ? null : state.ContainingNamespace.ToDisplayString(_namespaceFormat),
            name,
            containing.All(t => t.DeclaredAccessibility == Accessibility.Public),
            new([.. RegistrationModel.SuppressedIds(containing, compilation)]));
    }

    /// <summary>The property name as an identifier: a keyword is escaped.</summary>
    public string Identifier => SyntaxFacts.GetKeywordKind(Name) == SyntaxKind.None ? Name : "@" + Name;
}
