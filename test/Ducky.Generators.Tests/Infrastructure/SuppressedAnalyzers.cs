using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ducky.Generators.Tests.Infrastructure;

// The real analyzers behind the diagnostics DUCKY033 suppresses: CA1849 (the SDK's NetAnalyzers) and VSTHRD103
// (Microsoft.VisualStudio.Threading.Analyzers), copied to suppressed-analyzers/ by the project file. GEN-06: no stubs.
internal static class SuppressedAnalyzers
{
    public static ImmutableArray<DiagnosticAnalyzer> All { get; } = Load();

    // Every file loads before any analyzer is created: the C# assemblies resolve the shared ones from the default context.
    private static ImmutableArray<DiagnosticAnalyzer> Load()
    {
        var paths = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "suppressed-analyzers"), "*.dll");
        foreach (var path in paths)
        {
            AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        }

        return
        [
            .. paths.SelectMany(path => new AnalyzerFileReference(path, new Loader()).GetAnalyzers(LanguageNames.CSharp))
                .Where(analyzer => analyzer.SupportedDiagnostics.Any(d => d.Id is "CA1849" or "VSTHRD103")),
        ];
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);
    }
}
