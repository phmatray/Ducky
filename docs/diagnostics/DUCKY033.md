# DUCKY033: Dispatch reported as blocking

**Package:** Ducky (suppressor `Ducky.Generators`). **Surface:** none of its own: it suppresses CA1849 and VSTHRD103 on a
`Dispatch` call (SPEC §16.2, #365).

## What happened

CA1849 (`AnalysisMode=All`, or enabled in `.editorconfig`) and VSTHRD103 (Microsoft.VisualStudio.Threading.Analyzers)
report a synchronous method called in async code when it has an `...Async` sibling. `Dispatch` has one, `DispatchAsync`,
so both rules report every `Dispatch` in an async effect handler, though `Dispatch` only enqueues the action and returns:
it never blocks. With warnings as errors, the documented idiom fails the build.

DUCKY033 suppresses both diagnostics when the called method is `Dispatch` of `Ducky.IDispatcher` or of a type that
implements it: `IStore`, `EffectContext`, Ducky.Testing's `TestStore`, or your own dispatcher. Any other diagnostic of
the two rules is kept, including one on a `Dispatch` method of an unrelated type and one inside a `Dispatch` argument
(`context.Dispatch(task.Result)` still reports `.Result`).

For example, both rules report this `Dispatch`, and DUCKY033 suppresses it:

[!code-csharp[](../../test/Ducky.Generators.Tests/Usage/DispatchSuppressorTests.cs#DUCKY033)]

## How to fix it

Nothing to fix: keep `context.Dispatch(...)`. `await context.DispatchAsync(...)` waits until the action is reduced, which
the handler rarely needs.
