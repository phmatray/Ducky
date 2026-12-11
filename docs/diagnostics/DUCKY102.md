# DUCKY102: Containing type of a `[Draftable]` record is not partial

**Package:** Ducky.Draft (generator `Ducky.Draft.Generators`). **Surface:** build error on the record's name (SPEC §13.3).

## What happened

The `[Draftable]` record is nested, and the generated part must repeat every containing type declaration. The type named
in the message is not `partial`, so the generated declaration would be a second, conflicting type. Nothing is emitted for
the record.

For example, this code is reported:

[!code-csharp[](../../test/Ducky.Draft.Generators.Tests/Docs/DiagnosticExamplesTests.cs#DUCKY102)]

## How to fix it

Add `partial` to every containing type (`public static partial class Features { [Draftable] public partial record ... }`),
or move the record to namespace level.

A code fix does it for you: on the record's name, the IDE offers **Make 'X', 'Y' partial**, which adds `partial` to every
containing type that lacks it (Visual Studio 17.7 and later offer fixes on a generator's diagnostics; other editors are
not verified).
