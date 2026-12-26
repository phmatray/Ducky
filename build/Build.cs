using System.Collections;

// SPEC §19 (ADR-0053): every target is a thin dotnet CLI wrapper around its gates.
internal sealed partial class Build(string[] args) : IsotopeBuild(args)
{
    // Isotope runs the independent targets of a level at once; these share bin/, obj/ and artifacts/, so each takes a turn.
    private static readonly SemaphoreSlim Turns = new(1);

    // The folder of build.cs, whatever the current directory.
    public static AbsolutePath RootDirectory { get; } = (AbsolutePath)(string)AppContext.GetData("EntryPointFileDirectoryPath")!;

    private SolutionFile Solution => field ??= new SolutionFile(RootDirectory / "Ducky.slnx");

    // --release-branch: the branch releases come from, the default branch (§21).
    private string ReleaseBranch => Option("dev");

    // --base-ref: MutationPr's base for Stryker --since (HEAD scores the uncommitted work); default origin/{ReleaseBranch}.
    private string? BaseRef => Option("") is { Length: > 0 } value ? value : null;

    // --release-version: the version (no v) of ShipPublicApi's analyzer release; default MinVerVersion.
    private string? ReleaseVersion => Option("") is { Length: > 0 } value ? value : null;

    private AbsolutePath Artifacts => RootDirectory / "artifacts";

    [Target]
    private void Clean()
    {
        using var turn = Turn();
        foreach (var directory in RootDirectory.GlobDirectories("src/**/bin", "src/**/obj", "test/**/bin", "test/**/obj", "samples/**/bin", "samples/**/obj"))
        {
            directory.DeleteDirectory();
        }
        Artifacts.DeleteDirectory();
    }

    // Always locked, locally too: a stale packages.lock.json fails here, not only in CI.
    [Target, RunsAfter(nameof(Clean))]
    private void Restore()
    {
        using var turn = Turn();
        DotNet($"tool restore");
        DotNet($"restore {Solution} --locked-mode");
    }

    [Target, After(nameof(Restore))]
    private void Format()
    {
        using var turn = Turn();
        DotNet($"format {Solution} --verify-no-changes --no-restore");
    }

    // Warnings are errors via Directory.Build.props; Directory.Build.targets fails a packable net11.0 src project
    // without IsAotCompatible (§3) and loads PublicApiAnalyzers in every src project, whose RS0016/RS0017 .globalconfig
    // raises to errors. PublicApiSelfCheck proves it on a planted fixture and checks each src project takes it (M0-10).
    [Target, After(nameof(Restore))]
    private void Compile()
    {
        using var turn = Turn();
        DotNet($"build {Solution} -c Release --no-restore");
        FailOnViolations("Compile", PublicApiSelfCheck().ToList());
    }

    // §19; Test runs through CoverageGate, Pack through PackageSmoke.
    [Target, After(nameof(Format), nameof(ExclusionGate), nameof(CoverageGate), nameof(ConcurrencyTest), nameof(SpecTraceGate), nameof(PackageSmoke), nameof(VerifyWorkflows), nameof(Docs))]
    private void Ci()
    {
        // Its dependencies are the gate.
    }

    private static Releaser Turn()
    {
        Turns.Wait();
        return new Releaser();
    }

    private sealed class Releaser : IDisposable
    {
        public void Dispose() => Turns.Release();
    }

    // A copy of the process environment, to change for one tool.
    private static Dictionary<string, string> EnvironmentVariables =>
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "", StringComparer.Ordinal);

    // Runs dotnet and returns its output. A non-zero exit code fails the target unless the caller reads it in exitHandler.
    private static IReadOnlyList<Output> DotNet(Arguments arguments, string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null,
        bool logOutput = true, bool logInvocation = true, Action<ToolResult>? exitHandler = null)
    {
        var process = Tool.Run("dotnet", arguments, workingDirectory, environment, logOutput, logInvocation);
        if (exitHandler is null)
        {
            return process.AssertZeroExitCode().Output;
        }
        exitHandler(process);
        return process.Output;
    }
}
