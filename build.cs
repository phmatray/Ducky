#!/usr/bin/env -S dotnet run --file
#:package Isotope.DotNet
#:package Markdig
#:package YamlDotNet
#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:property MinVerSkip=true
#:property NoWarn=$(NoWarn);CA1050;CA1822;IDE1006
#:include build/*.cs
#:include test/Ducky.E2E/JsBlockCoverage.cs
// The build (SPEC §19, ADR-0053): dotnet run build.cs -- <targets> [--options]; without a target it lists them.
// The targets are the [Target] methods of the partial class Build in build/. JsBlockCoverage.cs is the ducky.js
// block-coverage merge (SPEC §17.2), shared with the planted check of test/Ducky.E2E.
using Isotope;

return await new Build(args).Run();
