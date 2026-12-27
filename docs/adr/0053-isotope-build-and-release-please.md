# ADR-0053: Isotope build and release-please

- Status: Accepted, amended by ADR-0054 (the published packages target net10.0 too)
- Date: 2026-12-26
- Related: SPEC §18 to §21; supersedes ADR-0035; amends ADR-0036 and ADR-0049; portfolio ADRs 0001, 0003, 0039 and 0042
  (`docs/adr/portfolio/`)

## Context

The owner's portfolio decisions apply to every repository. Four of them contradicted this repository's own: the build is a
root `build.cs` on Isotope (0039) where ADR-0035 chose Fallout, release-please picks the version and the tag (0003) where
ADR-0036 chose git-cliff and a tag made by hand, the MSBuild directory files live at the root only (0042), and samples
target net11.0 (0001) where ADR-0049 kept the vendored legacy libraries on net10.0. The owner chose to migrate before
2.0.0-rc.6.

## Decision

- **Build.** `build.cs` at the root is a file-based app on `Isotope.DotNet`; the targets stay split by concern in
  `build/Build.*.cs`, with the names, checks and planted self-checks they had. `dotnet run build.cs -- <Targets>` replaces
  `./build.sh`. Isotope runs independent targets in parallel, and these share `bin/`, `obj/` and `artifacts/`, so their
  bodies take turns.
- **Workflows.** Hand-written YAML instead of generated: a job prepares its runner and runs one `build.cs` command.
  `VerifyWorkflows` no longer compares generated files; it checks unique job names, the required checks, the gates of
  `release.yml` and that no workflow runs mutation testing (ADR-0048).
- **Release.** release-please keeps a release PR on `dev`. Merging it writes `CHANGELOG.md`, creates the `v*` tag and the
  GitHub release, and the tag starts `release.yml`, whose `publish` job pushes to nuget.org and attaches the packages to the
  release. MinVer still reads the version from the tag. release-please runs with a token of the maintainer
  (`RELEASE_PLEASE_TOKEN`): a PR or a tag made with `GITHUB_TOKEN` starts no workflow, and the `release-tags` ruleset lets
  only the maintainer create a `v*` tag.
- **MSBuild files.** One `Directory.Build.props` and one `Directory.Packages.props`. The settings of the docs samples, the
  legacy fixtures and PackageSmoke are conditional groups of the root file.
- **Legacy fixtures.** They target net11.0 like every sample and carry no NuGet metadata, since they are never packed. Their
  C# and Razor sources stay verbatim.

## Consequences

- The local `Release` target and the `Changelog` target are gone; `Mutation --project` takes a comma-separated list.
- The mutation run of §21 happens before the release PR is merged, not before a tag is made by hand.
- An expired `RELEASE_PLEASE_TOKEN` fails the `release-please` workflow: nothing is released until it is renewed.
- The published packages stay net11.0 only (ADR-0049), although portfolio ADR 0001 asks libraries for net10.0 too.

## Alternatives considered

Keep Fallout and ask for an exception (rejected by the owner). release-please with `GITHUB_TOKEN`, a ruleset bypass for
GitHub Actions and a dispatched `release.yml` (rejected: it loosens two security settings, and the release PR would still
report no check).
