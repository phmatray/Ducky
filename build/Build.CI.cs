using System.Reflection;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

// SPEC §20.1: the checks of the hand-written workflows. Their steps only prepare the runner and run build.cs. No workflow
// runs mutation testing (ADR-0048): VerifyWorkflows fails on one that does (MutationWorkflowViolations).
internal sealed partial class Build
{
    private static readonly Regex RequiredChecks = new(@"checks: \[\(([^)]*)\)");

    // A workflow command line that runs a Mutation target through build.cs (Isotope takes Mutation, MutationPr and
    // mutation-pr) or Stryker itself; a target name inside another word (Ducky.Mutation, --no-mutation) does not count.
    private static readonly Regex MutationBuildCommand = new(@"\bbuild\.cs\b.*?(?<![\w.-])mutation(?:-?pr)?(?![\w.-])", RegexOptions.IgnoreCase);

    private static readonly Regex StrykerCommand = new("stryker", RegexOptions.IgnoreCase);

    private AbsolutePath Workflows => RootDirectory / ".github" / "workflows";

    [Target]
    private void VerifyWorkflows()
    {
        using var turn = Turn();
        // The fake-gh test of the branch protection script (idempotence, payload); bash and jq are on the Linux runner.
        if (!OperatingSystem.IsWindows())
        {
            Tool.Run("bash", "build/protect-branch.test.sh", RootDirectory).AssertZeroExitCode();
        }

        var violations = WorkflowViolations(ReadYaml(Workflows))
            .Concat(RequiredCheckViolations(ReadYaml(Workflows), (RootDirectory / "build" / "protect-branch.sh").ReadAllText()))
            .Concat(WorkflowSelfCheck())
            .Concat(ReleaseWorkflowViolations((Workflows / "release.yml").ReadAllText()).Select(v => $"release.yml: {v}"))
            .Concat(ReleaseSelfCheck())
            .Concat(MutationWorkflowViolations(ReadYaml(Workflows)))
            .Concat(MutationSelfCheck())
            .ToList();
        FailOnViolations("VerifyWorkflows", violations);
    }

    private static Dictionary<string, string> ReadYaml(AbsolutePath directory) =>
        directory.GlobFiles("*.yml", "*.yaml").ToDictionary(f => f.Name, f => f.ReadAllText());

    // Every file of .github/workflows is YAML, and job names are unique across all of them (the required checks of §20.2).
    private static IEnumerable<string> WorkflowViolations(Dictionary<string, string> committed)
    {
        var jobs = new List<(string File, string Name)>();
        var invalid = new List<string>();
        foreach (var (file, text) in committed.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            try
            {
                jobs.AddRange(Jobs(text).Select(j => (file, j.Name)));
            }
            catch (YamlException e)
            {
                invalid.Add($"{file}: not valid YAML: {e.Message}");
            }
        }

        foreach (var violation in invalid)
        {
            yield return violation;
        }

        foreach (var shared in jobs.GroupBy(j => j.Name).Where(g => g.Count() > 1))
        {
            yield return $"job name '{shared.Key}' is not unique: {string.Join(", ", shared.Select(j => j.File))}";
        }
    }

    // Each job's key and the name GitHub reports for it (its name:, else its key).
    private static List<(string Key, string Name)> Jobs(string workflow)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(workflow));
        if (stream.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root ||
            !root.Children.TryGetValue("jobs", out var jobsNode) || jobsNode is not YamlMappingNode jobs)
        {
            return [];
        }

        return [.. jobs.Children.Select(job => (
            Key: ((YamlScalarNode)job.Key).Value!,
            Name: job.Value is YamlMappingNode body && body.Children.TryGetValue("name", out var name) ? ((YamlScalarNode)name).Value! : ((YamlScalarNode)job.Key).Value!))];
    }

    // §20.2: the required checks in build/protect-branch.sh are exactly the job names that report on a pull request.
    // The checks list is the jq array `checks: [("ci", ...)`; a workflow that is not YAML is reported by WorkflowViolations.
    private static IEnumerable<string> RequiredCheckViolations(Dictionary<string, string> committed, string protectScript)
    {
        var list = RequiredChecks.Match(protectScript);
        if (!list.Success)
        {
            return ["build/protect-branch.sh: no required checks list `checks: [(\"...\", ...)` found"];
        }

        var required = Regex.Matches(list.Groups[1].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var onPullRequest = committed.Where(c => OnPullRequest(c.Value)).SelectMany(c => ReportingJobs(c.Value, required)).ToHashSet(StringComparer.Ordinal);
        return [
            .. onPullRequest.Except(required).Order(StringComparer.Ordinal)
                .Select(j => $"job '{j}' runs on pull requests but is not a required check in build/protect-branch.sh (§20.2)"),
            .. required.Except(onPullRequest).Order(StringComparer.Ordinal)
                .Select(c => $"build/protect-branch.sh requires check '{c}', which no pull-request job reports (§20.2)"),
        ];
    }

    // The job names a pull-request workflow reports on their own: every job, minus those that a required job with
    // `if: always()` needs, directly or through other needed jobs (a matrix reports through its required aggregate). Without always() a failed needed job skips the required one, which branch protection counts as passing.
    private static IEnumerable<string> ReportingJobs(string workflow, HashSet<string> required)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(workflow));
        var root = stream.Documents.FirstOrDefault()?.RootNode;
        var jobs = Jobs(workflow);
        var covered = jobs.Where(j => required.Contains(j.Name) && YamlScalars(YamlAt(root, "jobs", j.Key, "if")) is ["always()"])
            .Select(j => j.Key).ToHashSet(StringComparer.Ordinal);
        var pending = new Stack<string>(covered);
        while (pending.TryPop(out var key))
        {
            foreach (var need in YamlScalars(YamlAt(root, "jobs", key, "needs")).Where(covered.Add))
            {
                pending.Push(need);
            }
        }
        return jobs.Where(j => required.Contains(j.Name) || !covered.Contains(j.Key)).Select(j => j.Name);
    }

    // True when the workflow's on: names pull_request or pull_request_target, in any of its shapes (scalar, list, mapping).
    private static bool OnPullRequest(string workflow)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(workflow));
        }
        catch (YamlException)
        {
            return false;
        }

        if (stream.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root || !root.Children.TryGetValue("on", out var on))
        {
            return false;
        }

        var events = on switch
        {
            YamlScalarNode e => [e],
            YamlSequenceNode list => list.Children.OfType<YamlScalarNode>(),
            YamlMappingNode map => map.Children.Keys.OfType<YamlScalarNode>(),
            _ => [],
        };
        return events.Any(e => e.Value is "pull_request" or "pull_request_target");
    }

    // ADR-0048: mutation testing runs only locally (dotnet run build.cs -- Mutation, or the same command under act) before a release.
    // A step that runs a Mutation* target or Stryker (run:), or a Stryker action (uses:), in any committed workflow would
    // bring back a check that cannot finish on a hosted runner: with coverage-analysis off (spike S-6) every mutant runs
    // every test of all eight test projects. A workflow that is not YAML is reported by WorkflowViolations.
    private static IEnumerable<string> MutationWorkflowViolations(Dictionary<string, string> committed)
    {
        foreach (var (file, text) in committed.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            var stream = new YamlStream();
            try
            {
                stream.Load(new StringReader(text));
            }
            catch (YamlException)
            {
                continue;
            }
            var root = stream.Documents.FirstOrDefault()?.RootNode;
            foreach (var (key, _) in Jobs(text))
            {
                var steps = (YamlAt(root, "jobs", key, "steps") as YamlSequenceNode)?.Children ?? [];
                var commands = steps.SelectMany(s => YamlScalars(YamlAt(s, "run")).SelectMany(r => r.Split('\n'))
                        .Where(l => MutationBuildCommand.IsMatch(l) || StrykerCommand.IsMatch(l))
                        .Concat(YamlScalars(YamlAt(s, "uses")).Where(u => StrykerCommand.IsMatch(u))))
                    .Concat(YamlScalars(YamlAt(root, "jobs", key, "uses")).Where(u => StrykerCommand.IsMatch(u)));
                foreach (var command in commands)
                {
                    yield return $"{file}: job '{key}' runs mutation testing ({command.Trim()}): it runs only locally before a release, never in GitHub Actions (ADR-0048)";
                }
            }
        }
    }

    // The acceptance checks of M0-11 and CI-MUTATION-LOCAL, planted on miniature workflows.
    private static IEnumerable<string> WorkflowSelfCheck()
    {
        static string Workflow(string name, string jobName) =>
            $"name: {name}\non: [push]\njobs:\n  {name}:\n    name: {jobName}\n    runs-on: ubuntu-latest\n";
        static Dictionary<string, string> Committed(string file, string text) =>
            new() { ["ci.yml"] = Workflow("ci", "ci"), ["aot.yml"] = Workflow("aot", "aot"), [file] = text };
        // Every trigger shape GitHub accepts (scalar, inline list, block mapping); a job without name: reports its key.
        static string Pr(string on, string job) => $"name: {job}\non: {on}\njobs:\n  {job}:\n    runs-on: ubuntu-latest\n";
        var prWorkflows = new Dictionary<string, string>
        {
            ["ci.yml"] = Pr("[push, pull_request]", "ci"),
            ["pr-title.yml"] = Pr("\n  pull_request_target:\n    types: [opened]", "pr-title"),
            ["e2e.yml"] = Pr("pull_request", "e2e"),
            ["nightly.yml"] = Pr("\n  schedule:\n    - cron: '0 2 * * *'", "nightly"),
            ["broken.yml"] = "jobs: [\n",
            // A matrix behind one required aggregate: the jobs it needs, directly or not, report through it.
            ["suite.yml"] = "name: suite\non: pull_request\njobs:\n  suite-plan:\n    runs-on: ubuntu-latest\n  suite-shard:\n" +
                "    name: suite-shard-${{ matrix.shard }}\n    needs: suite-plan\n  suite:\n    needs: [suite-shard]\n    if: always()\n",
        };
        // CI-MUTATION-LOCAL (ADR-0048): steps that build, test or mention mutation without running it pass; any step that runs it fails.
        static string Steps(params string[] steps) =>
            "name: nightly\non: [push]\njobs:\n  nightly:\n    runs-on: ubuntu-latest\n    steps:\n" + string.Concat(steps.Select(step => $"      - {step}\n"));
        var quietSteps = new Dictionary<string, string>
        {
            ["nightly.yml"] = Steps("uses: actions/checkout@v7", "name: 'Run: Ci (mutation runs locally, ADR-0048)'\n        run: dotnet run build.cs -- Ci",
                "run: dotnet run build.cs -- PropertyLong --project Ducky.Mutation.Fixtures", "run: dotnet run build.cs -- Ci --no-mutation-hint"),
        };
        static Dictionary<string, string> Planted(string step) => new() { ["nightly.yml"] = Steps("uses: actions/checkout@v7", step) };
        (string Case, List<string> Violations, string Expected)[] mutationSteps =
        [
            ("a workflow running the Mutation target", [.. MutationWorkflowViolations(Planted("run: dotnet run build.cs -- Mutation --project Ducky"))],
                "nightly.yml: job 'nightly' runs mutation testing (dotnet run build.cs -- Mutation --project Ducky)"),
            ("a workflow running MutationPr in kebab case", [.. MutationWorkflowViolations(Planted("run: dotnet run build.cs -- mutation-pr"))], "runs mutation testing (dotnet run build.cs -- mutation-pr)"),
            ("a Windows workflow running the Mutation target", [.. MutationWorkflowViolations(Planted("run: dotnet run .\\build.cs -- Ci Mutation --strict-stages"))],
                "runs mutation testing (dotnet run .\\build.cs -- Ci Mutation --strict-stages)"),
            ("a multi-line step running Stryker", [.. MutationWorkflowViolations(Planted("run: |\n          cd src/Ducky\n          dotnet stryker --test-runner mtp"))],
                "runs mutation testing (dotnet stryker --test-runner mtp)"),
            ("a Stryker action", [.. MutationWorkflowViolations(Planted("uses: stryker-mutator/github-action@v1"))], "runs mutation testing (stryker-mutator/github-action@v1)"),
        ];
        static string ProtectScript(params string[] checks) =>
            $"jq -n '{{\n    checks: [({string.Join(", ", checks.Select(c => $"\"{c}\""))})\n      | {{context: ., app_id: 15368}}]\n}}'\n";
        (string Case, List<string> Violations, string Expected)[] planted =
        [
            ("a workflow reusing the job name ci", [.. WorkflowViolations(Committed("pr-title.yml", Workflow("pr-title", "ci")))],
                "job name 'ci' is not unique: ci.yml, pr-title.yml"),
            ("a pull-request job missing from the required checks", [.. RequiredCheckViolations(prWorkflows, ProtectScript("ci", "pr-title", "suite"))],
                "job 'e2e' runs on pull requests but is not a required check in build/protect-branch.sh"),
            ("a required check no pull-request job reports", [.. RequiredCheckViolations(prWorkflows, ProtectScript("ci", "pr-title", "e2e", "suite", "nightly"))],
                "build/protect-branch.sh requires check 'nightly', which no pull-request job reports"),
            ("a matrix job that no required job needs", [.. RequiredCheckViolations(new(prWorkflows) { ["suite.yml"] = prWorkflows["suite.yml"].Replace("    needs: [suite-shard]\n", "", StringComparison.Ordinal) },
                ProtectScript("ci", "pr-title", "e2e", "suite"))], "job 'suite-shard-${{ matrix.shard }}' runs on pull requests but is not a required check"),
            // A required job without if: always() is skipped, which branch protection counts as passing, when a job it needs fails.
            ("a required job that a failed job it needs would skip", [.. RequiredCheckViolations(new(prWorkflows) { ["suite.yml"] = prWorkflows["suite.yml"].Replace("    if: always()\n", "", StringComparison.Ordinal) },
                ProtectScript("ci", "pr-title", "e2e", "suite"))], "job 'suite-plan' runs on pull requests but is not a required check"),
            ("a protect-branch.sh without a checks list", [.. RequiredCheckViolations(prWorkflows, "echo hi\n")],
                "build/protect-branch.sh: no required checks list"),
            ("a committed workflow that is not YAML", [.. WorkflowViolations(Committed("broken.yml", "jobs: [\n"))],
                "broken.yml: not valid YAML"),
        ];
        foreach (var violation in WorkflowViolations(Committed("pr-title.yml", Workflow("pr-title", "pr-title"))))
        {
            yield return $"WorkflowSelfCheck: the unplanted workflows must pass, got: {violation}";
        }
        foreach (var violation in RequiredCheckViolations(prWorkflows, ProtectScript("ci", "pr-title", "e2e", "suite")))
        {
            yield return $"WorkflowSelfCheck: the unplanted required checks must pass, got: {violation}";
        }
        foreach (var violation in MutationWorkflowViolations(quietSteps))
        {
            yield return $"WorkflowSelfCheck: steps that do not run mutation testing must pass, got: {violation}";
        }
        foreach (var (plantedCase, violations, expected) in planted.Concat(mutationSteps).Where(p => !p.Violations.Any(v => v.Contains(p.Expected, StringComparison.Ordinal))))
        {
            yield return $"WorkflowSelfCheck: {plantedCase} must report '{expected}', got [{string.Join("; ", violations)}]";
        }
    }
}
