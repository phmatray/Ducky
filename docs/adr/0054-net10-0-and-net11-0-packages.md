# ADR-0054: net10.0 and net11.0 packages

- Status: Accepted
- Date: 2026-12-27
- Related: SPEC §3, §17.9; amends ADR-0049; portfolio ADR 0001 (`docs/adr/portfolio/0001-target-net-11.md`)

## Context

ADR-0049 shipped the packages for net11.0 only and rejected net10.0 for three reasons: the 11.x Microsoft packages have no
`lib/net10.0`, C# unions need net11.0, and the support window gains nothing. Portfolio ADR 0001 asks libraries for
`net10.0;net11.0`, and an app that stays on .NET 10 could not use Ducky 2.x at all.

Measured on 2.0.0-rc.6: the only type the libraries miss on net10.0 is `System.Runtime.CompilerServices.IUnion`, and the
rest is package versions.

## Decision

- The five libraries target `net10.0;net11.0`, with one public API. The generators stay netstandard2.0 on Roslyn 5.0.0.
- On net10.0 the Microsoft packages come from the 10.0.x line (a conditional group of `Directory.Packages.props`), and
  Ducky and Ducky.Blazor depend on the `Microsoft.Extensions` abstractions that only the net11.0 framework has in-box.
  Renovate keeps them below 11.0.
- An internal `IUnion` stands in on net10.0, so the union guards compile and never match. Unions stay a net11.0 feature.
- The unit test projects of the five libraries run on both targets. The generator, concurrency, docs and E2E tests, the
  samples, the benchmarks and mutation testing stay on net11.0.
- PackageSmoke builds its consumers for both targets, publishes the WebAssembly and Server ones for each, and checks the
  dependencies of each target.

## Consequences

- On net10.0 a WebAssembly host runs no hosted service, so `BlazorOptions.InitializeOnStart` has no effect there: the app
  renders `<DuckyInitializer>`.
- `Test` and `PackageSmoke` take longer, and CI installs the .NET 10 runtime.
- The browser behaviour on net10.0 is covered by the bUnit tests and the published consumers, not by the E2E suite.
- When net10.0 leaves support (2028-11-14), removing it drops the conditional groups and the stand-in.

## Alternatives considered

net11.0 only (ADR-0049; rejected by the owner). Running the whole matrix, E2E included, on both targets (rejected: it
doubles the slowest jobs for the same sources).
