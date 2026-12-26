# Vendored legacy libraries

Copies of the libraries the Bustand, TheBlazorState and BlazorMVU guides migrate from (SPEC §22.2 to §22.4). None of them
was published to nuget.org, so the "before" sample apps reference these projects. Nothing else does, and none is packed.

Source: `Atypical-Consulting/blazor-state` (MIT) at `b5c07bd5`, from `libs/bustand/src/Bustand`,
`libs/the-blazor-state/TheBlazorState{,.Generators}` and `libs/mvu/src/BlazorMVU.Core`. The C# and Razor sources are
verbatim. Left out: `bin`, `obj`, READMEs, `.DotSettings`, and the NuGet metadata of the csproj files. The projects target
net11.0 like every sample, where upstream targets net10.0.

Each library keeps its upstream MIT notice: `LICENSE` here (the monorepo's, which covers Bustand), and the `LICENSE` in
`BlazorMVU.Core`, `TheBlazorState` and `TheBlazorState.Generators`.

Third-party code: the root `Directory.Build.props` turns the repository's analyzers and code style off for this folder
(`DuckyIsLegacyFixture`), and the `Directory.Build.targets` and `.editorconfig` here stop the repository's.
