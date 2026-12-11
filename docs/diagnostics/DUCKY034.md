# DUCKY034: State property not generated

**Package:** Ducky (generator `Ducky.Generators`). **Surface:** build warning on the slice's name (SPEC §16.1, GEN-02).

## What happened

For each slice it registers, the generator adds a property to `StateSnapshot` that reads the slice's state:
`store.State.Basket` is `store.State.Get<BasketState>()`. The property is named after the state type, without a trailing
`State`. This state type gets no property, because its name is taken:

- `StateSnapshot` or `object` already has a public instance member with that name (`Version`, `Keys`, `Get`, `TryGet`,
  `WasRestored`, `Equals`, `GetHashCode`, `GetType`, `ToString`). C# binds the member before an extension property, so
  the property could never be read;
- another state type of the same namespace derives the same name, such as `Cart` and `CartState`. Both are reported and
  neither gets a property.

For example, this code is reported:

[!code-csharp[](../../test/Ducky.Generators.Tests/Docs/DiagnosticExamplesTests.cs#DUCKY034)]

## How to fix it

Read that state with `Get<T>()`, which always works: `store.State.Get<VersionState>()`. To get the property, rename the
state type (`AppVersionState` gets `AppVersion`), or move one of two same-named state types to another namespace. The
warning is reported on the slice's name, so `#pragma warning disable DUCKY034` around the slice declaration silences it
there.
