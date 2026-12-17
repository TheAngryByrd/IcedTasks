# Terminology

The repository has no glossary file. The terms below come from the code and from `docsSrc/Explanations/`.

- builder - a computation expression builder object, such as `cancellableTask`. The docs use "builder" for the keyword and its type.
- hot - the value is a started task when the expression is created. `Run` calls `MethodBuilder.Start` at once.
- cold - the value is a function. Each call makes a new state machine and starts it. `coldTask` and the cancellable builders are cold.
- multi-start - one cold value can be started more than once. Each start runs the body again.
- once-start - a hot value represents one started operation.
- ColdTask - `unit -> Task<'T>` (`src/IcedTasks/ColdTask.fs`).
- CancellableTask - `CancellationToken -> Task<'T>` (`src/IcedTasks/CancellableTask.fs`).
- CancellableValueTask - `CancellationToken -> ValueTask<'T>` (`src/IcedTasks/CancellableValueTask.fs`).
- ambient token - the `CancellationToken` that a cancellable builder keeps in its state machine data and gives to nested cancellable work.
- implicit cancellation - the builder checks the ambient token before each bind and before a start.
- static path - the compiled resumable state machine, used when `__useResumableCode` is true.
- dynamic path - `RunDynamic`, used when the compiler does not compile the state machine statically.
- resumable code - the F# 6 feature (FS-1087) that the builders use to make state machines.
- Source - a builder member that converts a bound value to an awaiter. It removes the need for one `Bind` overload for each type.
- awaiter - an SRTP shape with `IsCompleted`, `GetResult`, and `ICriticalNotifyCompletion` (`Awaiter<'Awaiter,'TResult>` in `src/IcedTasks/TaskLike.fs`).
- awaitable - an SRTP shape with `GetAwaiter` (`Awaitable` in `src/IcedTasks/TaskLike.fs`).
- LowPriority / HighPriority - AutoOpen modules of extension members that set which `Source` or `Bind` overload F# selects.
- MergeSources - the builder member behind `and!`.
- background builder - a builder variant that runs on the thread pool when a `SynchronizationContext` or a non-default `TaskScheduler` is present.
- unit builder - `taskUnit`, `backgroundTaskUnit`, `valueTaskUnit`. They return non-generic `Task` or `ValueTask`.
- pooling builder - `poolingValueTask` and `cancellablePoolingValueTask`. They use `PoolingAsyncValueTaskMethodBuilder` and exist only on `net6.0` and later.
- runtime async - the .NET 11 feature where the runtime suspends a method that has `MethodImplOptions.Async`. The builders in `IcedTasks.Polyfill.RuntimeTask` use it.
- return marker - `__runtimeAsyncReturn` or `__runtimeAsyncReturnValueTask`. The F# compiler makes the method that contains it runtime async.
- Started - the `Started<'T>` delegate that a runtime-async `Source` returns. `Bind` invokes it to await the operation.
- WithToken - the `WithToken<'Awaiter>` delegate that a runtime-async cancellable `Source` returns for a token-dependent, cold, or `Async` value. `Invoke` starts the operation with the token and returns its awaiter. `Bind` checks the token, invokes it, and awaits the awaiter.
- polyfill namespace - `IcedTasks.Polyfill.Task`, `IcedTasks.Polyfill.Async`, or `IcedTasks.Polyfill.RuntimeTask`. Opening one shadows the FSharp.Core `task`, `backgroundTask`, or `async` builder. `IcedTasks.Polyfill.RuntimeTask` also shadows the IcedTasks `valueTask`, cold, and cancellable builders.
- AsyncEx - the `asyncEx` builder. It keeps F# `Async` semantics and adds task interop.
- companion module - the module with the same name as a type alias, such as `CancellableTask.map`.
- TFM - target framework moniker, such as `netstandard2.0`.
- NS20 / NS21 - the test projects that test the `netstandard2.0` and `netstandard2.1` builds of the library.

```fsharp
// src/IcedTasks/CancellableTask.fs
/// CancellationToken -> Task<'T>
type CancellableTask<'T> = CancellationToken -> Task<'T>
/// CancellationToken -> Task
type CancellableTask = CancellationToken -> Task
```

```mermaid
flowchart TD
    value["builder value"] --> hot["hot: started Task or ValueTask"]
    value --> cold["cold: function"]
    cold --> coldTask["ColdTask: unit -> Task"]
    cold --> canc["CancellableTask: CancellationToken -> Task"]
```

Related: [builder catalog](builders/builder-catalog.md), [summary](summary.md).
- tail call - a `return!` in tail position where both steps use `tailCallCancellableTask`. F# 10 calls `ReturnFromFinal` for it.
- hand-over - a tail call that transfers responsibility for the result to the next step.
- promise - the method builder for the result of a chain. The state-machine caller shares its builder if it ran synchronously. A suspended caller awaits a separate promise. Only the last step supplies the result.
- depth limit - `CancellableTaskTailCallDepth.Bind`, the number of tail calls in a row that await before the chain hands over (default 64).
