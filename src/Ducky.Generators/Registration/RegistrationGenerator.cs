using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Ducky.Generators.Registration;
using Ducky.Shared.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ducky.Generators;

/// <summary>GEN-02: emits <c>AddDuckyGenerated_{Asm}</c>, which registers the assembly's slices and effects (SPEC §16.1).</summary>
[Generator(LanguageNames.CSharp)]
public sealed class RegistrationGenerator : IIncrementalGenerator
{
    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // One semantic transform per class with a base list feeds both pipelines (#324).
        var classified = context.SyntaxProvider
            .CreateSyntaxProvider(static (node, _) => node is ClassDeclarationSyntax { BaseList: not null }, Classify);
        var types = classified.Select(static (c, _) => c.Registration).WithTrackingName("RegistrationTypes");
        var gates = context.CompilationProvider
            .Select(static (compilation, _) => RegistrationGates.From(compilation))
            .WithTrackingName("RegistrationGates");

        // Emit drops the Location (a tree reference), so an edit to a slice's file that leaves its registration as it was
        // doesn't regenerate it.
        var registered = types
            .Select(static (model, _) => model is { Excluded: null } ? model with { Location = Location.None } : null)
            .WithTrackingName("RegistrationEmit");
        context.RegisterSourceOutput(registered.Collect().Combine(gates), static (spc, input) => Emit(spc, input.Left, input.Right));

        // #332: the StateSnapshot extension properties, from the same location-free models.
        var states = registered.Select(static (model, _) => model?.State).WithTrackingName("RegistrationStateEmit");
        context.RegisterSourceOutput(states.Collect().Combine(gates), static (spc, input) => EmitStates(spc, input.Left, input.Right));

        // ADR-0051: one RegisterCases override per union slice or union effect group, from symbol-free models (Location dropped, as above); the
        // diagnostics read the located ones. A partial slice yields one model per declaration, hence Distinct.
        var unionSlices = classified.Select(static (c, _) => c.Union).WithTrackingName("RegistrationUnionSlices");
        context.RegisterSourceOutput(
            unionSlices.Select(static (model, _) => model is { Rule: null } ? model with { Location = Location.None } : null)
                .WithTrackingName("RegistrationUnionEmit")
                .Collect(),
            static (spc, models) => EmitUnionSlices(spc, models));
        context.RegisterSourceOutput(unionSlices.Collect(), static (spc, models) => ReportUnionSlices(spc, models));

        var attributes = Attributed(context, "Persist").Collect().Combine(Attributed(context, "Prerender").Collect());
        context.RegisterSourceOutput(
            types.Collect().Combine(attributes).Combine(gates),
            static (spc, input) => Report(spc, input.Left.Left, input.Left.Right.Left.AddRange(input.Left.Right.Right), input.Right));
    }

    // A file-local union-first type is DUCKY030, which replaces the DUCKY023 of its registration.
    private static (RegistrationModel? Registration, UnionSliceModel? Union) Classify(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        var type = (INamedTypeSymbol)context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken)!;
        var compilation = context.SemanticModel.Compilation;
        var union = UnionSliceModel.Classify(type, compilation, cancellationToken);
        return (union?.Rule == RegistrationDiagnostics.FileLocal ? null : RegistrationModel.Classify(type, compilation), union);
    }

    // Only type declarations (INV-25): FAWMN ignores AttributeUsage, so an enum, delegate, method or field carrying the
    // attribute (already CS0592) would otherwise reach AttributeModel.From's casts and crash the generator (CS8785).
    private static IncrementalValuesProvider<AttributeModel> Attributed(IncrementalGeneratorInitializationContext context, string attribute) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName($"Ducky.{attribute}Attribute", static (node, _) => node is TypeDeclarationSyntax, (c, _) => AttributeModel.From(c, attribute))
            .WithTrackingName($"Registration{attribute}");

    // Middleware is never registered: its order matters (MW-01). A partial class with several base lists yields one
    // model per declaration, hence Distinct.
    private static void Emit(SourceProductionContext context, ImmutableArray<RegistrationModel?> models, RegistrationGates gates)
    {
        var registered = models.OfType<RegistrationModel>().Distinct().ToList();
        var suppressed = string.Join(", ", registered.SelectMany(m => m.Suppressed.Items).Distinct().OrderBy(id => id, StringComparer.Ordinal));
        var writer = new CodeWriter()
            .Line("namespace Ducky.Generated;")
            .Line()
            .Line("/// <summary>The slices and effects of this assembly, registered by the Ducky generator.</summary>")
            .Open($"public static class {gates.Assembly}_DuckyRegistrations")
            .Line("""
                /// <summary>Registers every slice and effect of this assembly (never middleware, whose order matters).</summary>
                /// <param name="b">The Ducky builder.</param>
                /// <returns>The same builder.</returns>
                """)
            .Open($"public static global::Ducky.DuckyBuilder AddDuckyGenerated_{gates.Assembly}(this global::Ducky.DuckyBuilder b)")
            .Line("#pragma warning disable CS0612, CS0618 // justification: generated code references user [Obsolete] members (GEN-06)");
        if (suppressed.Length > 0)
        {
            writer.Line($"#pragma warning disable {suppressed} // justification: generated code references user [Obsolete]/[Experimental] members (GEN-06)");
        }

        foreach (var model in registered.Where(m => !m.Reactive))
        {
            writer.Line(model.IsSlice ? $"b.AddSlice<{model.Type}>();" : $"b.AddEffect<{model.Type}>();");
        }

        // A reactive effect is neither an AddEffect<T> nor in DI: Ducky.Reactive's own call, only while it resolves.
        foreach (var model in registered.Where(m => m.Reactive && gates.Reactive))
        {
            writer.Line($"global::Ducky.Reactive.DuckyReactiveExtensions.AddReactiveEffect<{model.Type}>(b);");
        }

        // After every AddSlice (Persist<T>/Prerender<T> on a slice not added is DUCKY310), only while the exact method
        // resolves.
        foreach (var model in registered.Where(m => m.Persist is not null && gates.Persist))
        {
            writer.Line($"global::Ducky.Blazor.DuckyBlazorBuilderExtensions.PersistAttributeDefaults<{model.Type}>(b, {model.Persist});");
        }

        foreach (var model in registered.Where(m => m.Prerender && gates.Prerender))
        {
            writer.Line($"global::Ducky.Blazor.DuckyBlazorBuilderExtensions.Prerender<{model.Type}>(b);");
        }

        if (suppressed.Length > 0)
        {
            writer.Line($"#pragma warning restore {suppressed}");
        }

        writer.Line("#pragma warning restore CS0612, CS0618").Line("return b;").Close().Close();
        context.AddSource("DuckyRegistrations.g.cs", writer.ToString());
    }

    // One static class per state namespace holding one C# 14 extension block: a property per state type that DUCKY034
    // doesn't skip, as public as the state type (internal otherwise), in the namespace where the state is in scope.
    private static void EmitStates(SourceProductionContext context, ImmutableArray<StateAccessor?> states, RegistrationGates gates)
    {
        var emitted = StateProperties(states, gates).Where(p => p.Collision is null).Select(p => p.State).ToList();
        if (!gates.Extensions || emitted.Count == 0)
        {
            return;
        }

        var suppressed = string.Join(", ", emitted.SelectMany(s => s.Suppressed.Items).Distinct().OrderBy(id => id, StringComparer.Ordinal));
        var writer = new CodeWriter()
            .Line("#pragma warning disable CS0612, CS0618 // justification: generated code references user [Obsolete] state types (GEN-06)");
        if (suppressed.Length > 0)
        {
            writer.Line($"#pragma warning disable {suppressed} // justification: generated code references user [Obsolete]/[Experimental] state types (GEN-06)");
        }

        foreach (var group in emitted.GroupBy(s => s.Namespace).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (group.Key is not null)
            {
                writer.Open($"namespace {group.Key}");
            }

            writer.Line("/// <summary>The state of each slice of this assembly whose state type is in this namespace, generated by Ducky.</summary>")
                .Open($"{(group.Any(s => s.Public) ? "public" : "internal")} static class {gates.Assembly}_DuckyStateExtensions")
                .Line("/// <param name=\"snapshot\">The state snapshot to read.</param>")
                .Open("extension(global::Ducky.StateSnapshot snapshot)");
            foreach (var state in group.OrderBy(s => s.Name, StringComparer.Ordinal))
            {
                writer.Line($"/// <summary>Gets the <see cref=\"{state.Type}\"/> state, as <c>Get</c> does.</summary>")
                    .Line($"{(state.Public ? "public" : "internal")} {state.Type} {state.Identifier} => snapshot.Get<{state.Type}>();");
            }

            writer.Close().Close();
            if (group.Key is not null)
            {
                writer.Close();
            }
        }

        if (suppressed.Length > 0)
        {
            writer.Line($"#pragma warning restore {suppressed}");
        }

        writer.Line("#pragma warning restore CS0612, CS0618");
        context.AddSource("DuckyStateExtensions.g.cs", writer.ToString());
    }

    // Each distinct state type once, with the reason it gets DUCKY034 instead of a property (null when it gets one).
    private static IEnumerable<(StateAccessor State, string? Collision)> StateProperties(IEnumerable<StateAccessor?> states, RegistrationGates gates)
    {
        var distinct = states.OfType<StateAccessor>().Distinct().ToList();
        var reserved = new HashSet<string>(gates.Reserved.Items);
        return distinct.Select(s => (s,
            reserved.Contains(s.Name) ? "StateSnapshot already has a public member with that name"
            : distinct.Any(o => o != s && o.Namespace == s.Namespace && o.Name == s.Name) ? "another state type of the same namespace derives the same name"
            : null));
    }

    private static void EmitUnionSlices(SourceProductionContext context, ImmutableArray<UnionSliceModel?> models)
    {
        foreach (var model in models.OfType<UnionSliceModel>().Distinct())
        {
            var writer = new CodeWriter();
            if (model.Namespace is not null)
            {
                writer.Line($"namespace {model.Namespace};").Line();
            }

            foreach (var declaration in model.Declarations.Items)
            {
                writer.Open(declaration);
            }

            writer.Line("/// <inheritdoc />").Open("protected override void RegisterCases()")
                .Line("#pragma warning disable CS0612, CS0618 // justification: generated code references user [Obsolete] cases (GEN-06)");
            var suppressed = string.Join(", ", model.Suppressed.Items);
            if (suppressed.Length > 0)
            {
                writer.Line($"#pragma warning disable {suppressed} // justification: generated code references user [Obsolete]/[Experimental] cases (GEN-06)");
            }

            foreach (var registration in model.Registrations.Items)
            {
                writer.Line(registration);
            }

            if (suppressed.Length > 0)
            {
                writer.Line($"#pragma warning restore {suppressed}");
            }

            writer.Line("#pragma warning restore CS0612, CS0618");

            for (var i = 0; i <= model.Declarations.Items.Length; i++)
            {
                writer.Close();
            }

            context.AddSource(model.HintName + ".g.cs", writer.ToString());
        }
    }

    // A union slice or effect group with a Rule (DUCKY026, 027, 029, 030, 031 or 032) gets that diagnostic and no RegisterCases
    // override.
    private static void ReportUnionSlices(SourceProductionContext context, ImmutableArray<UnionSliceModel?> models)
    {
        foreach (var model in models.OfType<UnionSliceModel>().Distinct().Where(m => m.Rule is not null))
        {
            context.ReportDiagnostic(Diagnostic.Create(model.Rule!, model.Location, model.Partial.Items.Select(s => s.Location), [.. model.Arguments.Items]));
        }
    }

    // DUCKY023 for each excluded type; DUCKY022 for [Persist]/[Prerender] on a non-slice, or on any slice (registered or
    // not) while its gated method doesn't resolve, and for any reactive effect while AddReactiveEffect<T> doesn't. Emit
    // writes PersistAttributeDefaults<T> for a resolved [Persist], Prerender<T> for a resolved [Prerender] and
    // AddReactiveEffect<T> for a reactive effect when it resolves.
    private static void Report(SourceProductionContext context, ImmutableArray<RegistrationModel?> models, ImmutableArray<AttributeModel> attributes, RegistrationGates gates)
    {
        var distinct = models.OfType<RegistrationModel>().Distinct().ToList();
        foreach (var model in distinct.Where(m => m.Excluded is not null))
        {
            context.ReportDiagnostic(Diagnostic.Create(RegistrationDiagnostics.Excluded, model.Location, model.Display, model.Excluded));
        }

        foreach (var model in distinct.Where(m => m.Reactive && !gates.Reactive))
        {
            context.ReportDiagnostic(Diagnostic.Create(RegistrationDiagnostics.Unresolved, model.Location, "ReactiveEffect", model.Display,
                $"'{RegistrationGates.ReactiveMethod}' does not resolve (reference a Ducky.Reactive version that declares it)"));
        }

        // DUCKY034 once per state type, on the first slice holding it; nothing without C# 14, where no property is emitted.
        if (gates.Extensions)
        {
            foreach (var (state, collision) in StateProperties(distinct.Select(m => m.State), gates).Where(p => p.Collision is not null))
            {
                context.ReportDiagnostic(Diagnostic.Create(RegistrationDiagnostics.StateProperty, distinct.First(m => m.State == state).Location, state.Display, state.Name, collision));
            }
        }

        foreach (var attribute in attributes)
        {
            var persist = attribute.Attribute == "Persist";
            var reason = !attribute.IsSlice ? "it is not a slice"
                : (persist ? gates.Persist : gates.Prerender) ? null
                : $"'{(persist ? RegistrationGates.PersistMethod : RegistrationGates.PrerenderMethod)}' does not resolve (reference a Ducky.Blazor version that declares it)";
            if (reason is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(RegistrationDiagnostics.Unresolved, attribute.Location, $"[{attribute.Attribute}]", attribute.Display, reason));
            }
        }
    }
}
