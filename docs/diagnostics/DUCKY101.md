# DUCKY101: `[Draftable]` type is not a partial record class

**Package:** Ducky.Draft (generator `Ducky.Draft.Generators`). **Surface:** build error on the type's name (SPEC §13.3).

## What happened

The Draft generator adds `Produce`, `CreateDraft` and a nested `Draft` class to the `[Draftable]` type itself, which only
works for a `partial record class` that is not file-local. It emits nothing for this type, because it is:

- not `partial`, so the generated part can't join it;
- a `record struct` (the compiler also reports CS0592): a struct has no reference identity, so a no-op recipe can't
  return "the same instance";
- a plain class, not a record: the draft's `Build` relies on `with`;
- `file`-local, or nested in a `file`-local type: a file-local type can't take a partial part from another file, so the
  generated part would declare a different type.

A parent record with a member of this type still gets its draft; that member is a plain get/set.

For example, this code is reported:

[!code-csharp[](../../test/Ducky.Draft.Generators.Tests/Docs/DiagnosticExamplesTests.cs#DUCKY101)]

## How to fix it

Declare the type as `[Draftable] public partial record MyState(...)`. For a record struct, make it a `record class`, or
keep editing it with `with`. For a file-local type, drop `file` (an `internal` type stays out of the public API).

When `partial` is all that is missing (a non-partial `record class` that is not file-local), a code fix does it for you:
on the type's name, the IDE offers **Make 'X' partial**, which also adds `partial` to each containing type that lacks it,
so no DUCKY102 follows. A record struct, a plain class or a file-local type gets no fix (Visual Studio 17.7 and later
offer fixes on a generator's diagnostics; other editors are not verified).
