using Ducky.Generators.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Verifier = Ducky.Generators.Tests.Infrastructure.AnalyzerVerifier<Ducky.Generators.DispatchSuppressor>;

namespace Ducky.Generators.Tests.Usage;

// DUCKY033 (SPEC §16.2, #365): CA1849 and VSTHRD103 pair Dispatch with DispatchAsync and report it in async code, though it
// never blocks. Each case runs the real analyzers twice: without the suppressor (the diagnostic is reported) and with it
// (the same diagnostic, suppressed only on a Ducky Dispatch).
public sealed class DispatchSuppressorTests
{
    private static string Source(string body) => $$"""
        using System.Threading.Tasks;
        using Ducky;
        using Ducky.Testing;

        public sealed record Tick;
        public sealed class Bus
        {
            public void Dispatch(object action) { }
            public Task DispatchAsync(object action) => Task.CompletedTask;
            public void Publish(object action) { }
            public Task PublishAsync(object action) => Task.CompletedTask;
        }

        public static class Calls
        {
            public static async Task Run(IStore store, IDispatcher dispatcher, EffectContext context, TestStore testStore, Bus bus,
                Task<int> number, Task<IStore> storeTask)
            {
                await Task.Yield();
                {{body}}
            }
        }
        """;

    private static DiagnosticResult Ca1849(int location) => new DiagnosticResult("CA1849", DiagnosticSeverity.Warning).WithLocation(location);

    private static DiagnosticResult Vsthrd103(int location) => new DiagnosticResult("VSTHRD103", DiagnosticSeverity.Warning).WithLocation(location);

    // Runs CA1849 (enabled: it is off by default) and VSTHRD103, with or without DUCKY033.
    private static Task VerifyAsync(string source, bool withSuppressor, params DiagnosticResult[] expected)
    {
        var test = Verifier.Test<SuppressorTest>(source);
        test.WithSuppressor = withSuppressor;
        test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", "is_global = true\ndotnet_diagnostic.CA1849.severity = warning\n"));
        test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, "Ducky.Testing.dll")));
        test.ExpectedDiagnostics.AddRange(expected);
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    public static TheoryData<string> DuckyDispatch =>
    [
        "{|#0:context.{|#1:Dispatch|}(new Tick())|};",
        "{|#0:store.{|#1:Dispatch|}(new Tick())|};",
        "{|#0:dispatcher.{|#1:Dispatch|}(new Tick())|};",
        "{|#0:testStore.{|#1:Dispatch|}(new Tick())|};",
    ];

    [Theory]
    [MemberData(nameof(DuckyDispatch))]
    public async Task Ducky033_DuckyDispatchInAsyncCode_Suppressed(string body)
    {
        await VerifyAsync(Source(body), withSuppressor: false, Ca1849(0).WithIsSuppressed(false), Vsthrd103(1).WithIsSuppressed(false));
        await VerifyAsync(Source(body), withSuppressor: true, Ca1849(0).WithIsSuppressed(true), Vsthrd103(1).WithIsSuppressed(true));
    }

    // Not Ducky's Dispatch (a Bus with DispatchAsync, as in #365's analyzers), another method with an async sibling, and a
    // blocking member next to a Ducky Dispatch, in its argument or its receiver: still reported, never suppressed.
    public static TheoryData<string, int[], int[]> NotSuppressed => new()
    {
        { "{|#0:bus.{|#1:Dispatch|}(new Tick())|};", [], [0, 1] },
        { "{|#0:bus.{|#1:Publish|}(new Tick())|};", [], [0, 1] },
        { "{|#0:context.{|#1:Dispatch|}({|#2:number.{|#3:Result|}|})|};", [0, 1], [2, 3] },
        { "{|#0:{|#2:storeTask.{|#3:Result|}|}.{|#1:Dispatch|}(new Tick())|};", [0, 1], [2, 3] },
    };

    // Locations are CA1849 (even) and VSTHRD103 (odd): the invocation or member access, then its name.
    [Theory]
    [MemberData(nameof(NotSuppressed))]
    public Task Ducky033_OtherDiagnostics_NotSuppressed(string body, int[] suppressed, int[] reported) =>
        VerifyAsync(
            Source(body),
            withSuppressor: true,
            [
                .. suppressed.Select(location => (location % 2 == 0 ? Ca1849(location) : Vsthrd103(location)).WithIsSuppressed(true)),
                .. reported.Select(location => (location % 2 == 0 ? Ca1849(location) : Vsthrd103(location)).WithIsSuppressed(false)),
            ]);

    // Neither analyzer reports a component's protected Dispatch helper in an async handler, so DUCKY033 doesn't cover it.
    [Theory]
    [InlineData("Ducky.Blazor.DuckyComponent")]
    [InlineData("Ducky.Blazor.DuckyLayout")]
    public Task Ducky033_ComponentDispatchHelper_NotReported(string baseType) =>
        VerifyAsync(
            $$"""
            using System.Threading.Tasks;

            public sealed record Tick;
            public sealed class Counter : {{baseType}}
            {
                public async Task Increment()
                {
                    await Task.Yield();
                    Dispatch(new Tick());
                }
            }
            """,
            withSuppressor: false);

    // The docs page's example (docs/diagnostics/DUCKY033.md), the effect of #365: reported without DUCKY033, suppressed with it.
    #region DUCKY033
    private const string Ducky033 = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Ducky;

        public sealed record Tick;

        public sealed class Poll : Effect<Tick>
        {
            public override async Task Handle(Tick action, EffectContext context, CancellationToken cancellationToken)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), context.Time, cancellationToken);
                {|#0:context.{|#1:Dispatch|}(new Tick())|};
            }
        }
        """;
    #endregion

    [Fact]
    public async Task Ducky033_DocsExample_Suppressed()
    {
        await VerifyAsync(Ducky033, withSuppressor: false, Ca1849(0).WithIsSuppressed(false), Vsthrd103(1).WithIsSuppressed(false));
        await VerifyAsync(Ducky033, withSuppressor: true, Ca1849(0).WithIsSuppressed(true), Vsthrd103(1).WithIsSuppressed(true));
    }

    // Descriptors_MatchCatalogue (SPEC §16.2) for the suppression: one ID, the two rules, one justification.
    [Fact]
    public void Descriptors_MatchCatalogue() =>
        new DispatchSuppressor().SupportedSuppressions.Select(d => (d.Id, d.SuppressedDiagnosticId, d.Justification.ToString(null))).ShouldBe(
        [
            ("DUCKY033", "CA1849", "Dispatch enqueues the action and returns: it never blocks, so it needs no DispatchAsync in async code"),
            ("DUCKY033", "VSTHRD103", "Dispatch enqueues the action and returns: it never blocks, so it needs no DispatchAsync in async code"),
        ]);

    internal sealed class SuppressorTest : CSharpAnalyzerTest<DispatchSuppressor, DefaultVerifier>
    {
        public bool WithSuppressor { get; set; }

        protected override IEnumerable<DiagnosticAnalyzer> GetDiagnosticAnalyzers() =>
            WithSuppressor ? [.. SuppressedAnalyzers.All, new DispatchSuppressor()] : SuppressedAnalyzers.All;
    }
}
