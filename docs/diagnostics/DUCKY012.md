# DUCKY012: Persisted slice relies on its derived key

**Package:** Ducky (analyzer `Ducky.Generators`). **Surface:** build info on the `[Persist]` attribute and on a
`Persist<T>()` call of Ducky.Blazor (SPEC §16.2).

## What happened

A slice marked `[Persist]`, or passed to `Persist<T>()`, neither overrides `Key` nor inherits an override of it, so it
is stored under the key derived from its type name (ADR-0031: `CartSlice` gives `cart`). Renaming the class, or moving
it into another class, changes that key, and the data users already stored under the old key is silently orphaned.
Hiding `Key` with `new` does not change the key the store uses.

For example, this code is reported:

[!code-csharp[](../../test/Ducky.Generators.Tests/Docs/DiagnosticExamplesTests.cs#DUCKY012)]

## How to fix it

Pin the key by overriding it in the slice, as in `public override string Key => "cart";`, keeping the derived value
when data was already stored under it.

A code fix does it for you: on the `[Persist]` attribute or the `Persist<T>()` call, the IDE offers **Pin key 'x'**,
which inserts the override as the slice's first member with the exact key the slice has today, so nothing stored under
it is lost. It is not offered for a generic slice (which must override `Key` anyway), nor for a slice declared in a
referenced assembly or by a source generator.

Pinned keys follow the same rules as derived ones: unique in the store (DUCKY304), and `@ducky/` is reserved for library slices.
