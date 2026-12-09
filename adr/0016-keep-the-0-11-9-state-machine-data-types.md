# 0016. Keep the 0.11.9 state machine data types in the trampolined builders

- Status: accepted
- Date: 2026-11-26
- Source: https://github.com/TheAngryByrd/IcedTasks/pull/54
- Reason source: branch author decision, after the merge of [0014](0014-restore-autoopen-modules-in-icedtasks-namespace.md) into the `trampoline` branch

The trampoline ([recursion and tail calls](../lode/plans/recursion-and-tail-calls.md)) adds two fields to the state machine data of the cold builders: `Error: exn` and `NoBounce: bool`.
A first design made `ColdTaskStateMachineData<'T>` and `CancellableTaskBaseStateMachineData<'T, 'Builder>` abbreviations of one struct, `TrampolinedData<'Context, 'T, 'Builder>`.
Then one `MoveNext` body and one resumption info served all cold builders.

An F# type abbreviation does not exist in the compiled metadata.
Each public member that uses the abbreviation, for example each `Bind`, `Combine`, `For`, `Using`, and `Run` of the cancellable builders, got `TrampolinedData` in its signature.
The 0.11.9 fields `CancellationToken`, `Result`, and `MethodBuilder` of the two types also went away.
So code compiled against 0.11.9 fails with the current `IcedTasks.dll`, and `PublicApiTests.fs` reports 42 missing 0.11.9 entries on each target framework.

We keep each data type as its own struct, with its 0.11.9 fields first, and we add the two trampoline fields:

```fsharp
// src/IcedTasks/ColdTask.fs
    [<Struct; NoComparison; NoEquality>]
    type ColdTaskStateMachineData<'T> =
        [<DefaultValue(false)>]
        val mutable Result: 'T

        [<DefaultValue(false)>]
        val mutable MethodBuilder: AsyncTaskMethodBuilder<'T>

        [<DefaultValue(false)>]
        val mutable Error: exn

        [<DefaultValue(false)>]
        val mutable NoBounce: bool
```

- `CancellableTaskBaseStateMachineData<'T, 'Builder>` keeps `CancellationToken`, `Result`, `MethodBuilder`, and `ThrowIfCancellationRequested()`.
- Each data type has its own copy of `awaitTrampoline`, `moveNext`, and `newResumptionInfo`: `ColdTaskTrampolinedCode` in `ColdTask.fs` and `CancellableTaskTrampolinedCode` in `CancellableTaskBuilderBase.fs`.
- `TrampolinedCode` in `Trampoline.fs` keeps the yield and bounce functions. These functions are generic in the data type and do not read its fields.
- New fields on a public struct do not break compiled code, because the IL refers to each field by name.

## Consequences

- No 0.11.9 entry is missing from the public API on any target framework. `additions-<tfm>.txt` lists the trampoline types, the two new fields on each data type, and the two new modules.
- The `BinaryCompat` FAKE target passes. A program compiled against 0.11.9 gives the same results with the current build.
- Code compiled against 0.11.9 keeps its inlined 0.11.9 `Run` and `Bind` bodies. That code does not use the trampoline, but it runs correctly.
- The `MoveNext` body and the resumption info exist two times. A change to one copy needs the same change to the other copy.

## Considered options

- Accept the break and publish it in 0.12. 0.12 is a beta, so a break is possible. But [0014](0014-restore-autoopen-modules-in-icedtasks-namespace.md) and the `BinaryCompat` fixture keep 0.11.9 binaries working, and a break needs a maintainer decision that supersedes 0014.
- One shared `moveNext` that is generic in the data type. An SRTP constraint cannot name a field. An interface member cannot contain the SRTP calls on `'Builder` that the method builder calls need. Both options need a different access to the method builder, which can copy the builder and lose its task.
