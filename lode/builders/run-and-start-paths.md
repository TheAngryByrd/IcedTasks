# Run and start paths

Each resumable builder has a `Run` member with two paths. The base builders have no `Run`. Each derived builder adds `Run` and `RunDynamic`. See [and! and MergeSources](and-bang-merge-sources.md) for where `MergeSources` is defined.

- Static path: `Run` checks `if __useResumableCode then __stateMachine<...>(MoveNextMethodImpl)(SetStateMachineMethodImpl)(AfterCode)`. The compiler makes a struct state machine. A hot builder has its own `MoveNext` body. The cold builders use one body for each data type, and a builder supplies only `SetStateMachine` and the start in `AfterCode`:
  - `ColdTaskTrampolinedCode.moveNext` (`ColdTask.fs`) for `coldTask` and `backgroundColdTask`, and `CancellableTaskTrampolinedCode.moveNext` (`CancellableTaskBuilderBase.fs`) for the cancellable builders. Each body holds the trampoline hooks and the start and completion bounces. The two bodies are copies, because each data type keeps its 0.11.9 layout ([ADR 0016](../../adr/0016-keep-the-0-11-9-state-machine-data-types.md)). A change to one copy needs the same change to the other copy.
- Dynamic path: otherwise `Run` calls `static member RunDynamic`. A hot builder's `RunDynamic` makes a `...ResumptionDynamicInfo` object expression with `MoveNext` and `SetStateMachine`. The cold builders' `RunDynamic` keeps only the start code. A base class holds the shared `MoveNext`, and a builder overrides only the method builder calls:
  - `TrampolinedResumptionInfo<_>` (`Trampoline.fs`) for the cold builders (see [recursion and tail calls](../plans/recursion-and-tail-calls.md)). `ColdTaskTrampolinedCode.newResumptionInfo` and `CancellableTaskTrampolinedCode.newResumptionInfo` make it.
- The dynamic `MoveNext` uses `MethodBuilder.AwaitOnCompleted` with the awaiter as `ICriticalNotifyCompletion`. The static `Bind` members of `TaskBuilderBase` and `CancellableTaskBuilderBase` call `MethodBuilder.AwaitUnsafeOnCompletedTyped`. See [Suspension and the awaiter type](#suspension-and-the-awaiter-type).

```fsharp
// src/IcedTasks/CancellableTask.fs (CancellableTaskBuilder.Run, static path)
                    (MoveNextMethodImpl<_>(fun sm ->
                        __resumeAt sm.ResumptionPoint
                        let __stack_fin = CancellableTaskTrampolinedCode.moveNext(code).Invoke(&sm)

                        __stack_fin
                        |> ignore
                    ))
```

Rules for the helpers:

- The `MoveNextMethodImpl` lambda and `__resumeAt` stay in `Run`. A helper that returns the whole lambda fails with FS3402: `__stateMachine` must see the lambda at the call site, and `__resumeAt` is not valid in a function of its own.
- Bind the helper result to a `__stack_` local, then ignore the local. `CancellableTaskTrampolinedCode.moveNext(code).Invoke(&sm) |> ignore` does not compile statically: each `Run` that the library itself uses (the `MergeSources` members) fails with FS3401 and FS0073.
- The helpers return `bool` for the same reason that `Trampoline.exited` does: `MoveNext` must not end with a call to a unit function (see [recursion and tail calls](../plans/recursion-and-tail-calls.md)).
- A helper has no hoisted local, only `__stack_` locals. The compiler clears a hoisted local at the end of its `let` scope. In a helper that scope ends before `MoveNext` returns, so the clear also runs when `MoveNext` suspends. The clear erases the value that the resumption needs, and it writes to the state machine after `exited ()`. So the state that crosses a bounce is in data fields: `Error` and `NoBounce` on `ColdTaskStateMachineData` and `CancellableTaskBaseStateMachineData`. Check: in the IL of a consuming assembly, no `stfld` comes after the last `call exited` in a `MoveNext`.

## Hot and cold

A hot builder calls `MethodBuilder.Start` in `AfterCode` and returns the task. A cold builder returns a function from `AfterCode`. Each call of the function copies the state machine, makes a new method builder, and starts it:

```fsharp
// src/IcedTasks/ColdTask.fs (ColdTaskBuilder.Run, static path)
                    (AfterCode<_, _>(fun sm ->
                        let sm = sm

                        fun () ->
                            let mutable sm = sm
                            sm.Data.MethodBuilder <- AsyncTaskMethodBuilder<'T>.Create()
                            sm.Data.MethodBuilder.Start(&sm)
                            sm.Data.MethodBuilder.Task
                    ))
```

Each cold builder's value is a `TrampolinedStart`. The static `Run` and `RunDynamic` both make it with `TrampolinedStart.create`. A call from user code is an immediate start, and a `Source` bind is a nested start. See [recursion and tail calls](../plans/recursion-and-tail-calls.md).

## Multi-start invariant

Each start of a cold value must use its own state machine and its own resumption info. The dynamic `Bind` stores the continuation of the running start in the resumption info. If two starts share it, the second start resumes the first start and does not run the body again (PR #67, issue #65). `RunDynamic` thus makes both objects inside the start function. The initial resumption function stays outside it, so a start allocates no delegate. `newResumptionInfo` thus takes that function as an argument:

```fsharp
// src/IcedTasks/ColdTask.fs (ColdTaskBuilder.RunDynamic)
            fun () ->
                let mutable sm = ColdTaskStateMachine<'T>()
                sm.ResumptionDynamicInfo <- ColdTaskTrampolinedCode.newResumptionInfo initialResumptionFunc
                sm.Data.MethodBuilder <- AsyncTaskMethodBuilder<'T>.Create()
                sm.Data.MethodBuilder.Start(&sm)
                sm.Data.MethodBuilder.Task
```

The background static branches also copy the state machine for each start. The same rule applies to `cancellableTask`, `cancellableValueTask`, and `cancellablePoolingValueTask`.

```mermaid
sequenceDiagram
    participant Caller
    participant Value as cold value (function)
    participant SM as new state machine
    Caller->>Value: start 1
    Value->>SM: copy or create SM 1, Start
    SM-->>Caller: Task 1
    Caller->>Value: start 2
    Value->>SM: copy or create SM 2, Start
    SM-->>Caller: Task 2 (body runs again)
```

## Suspension and the awaiter type

The .NET method builders have fast paths for `TaskAwaiter`, `ValueTaskAwaiter`, `ConfiguredTaskAwaiter`, and `YieldAwaiter`. They use them only when `AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>` gets the concrete awaiter type. With `ICriticalNotifyCompletion` as `TAwaiter`, each suspension on a struct awaiter boxes the awaiter, and the builder calls `UnsafeOnCompleted(Action)`.

The base builders reach the method builder through an SRTP constraint on `'Builder`, and that constraint can name one awaiter type. A member that is generic in `'Builder` and binds two awaiter types (`Using` for `IAsyncDisposable`, `For` over `IAsyncEnumerable`, `MergeSources`) needs one constraint. So does a generic user function with two binds in a cancellable builder, because the two `Bind` overloads delay the inference of `'Builder` (`CancellableTask.zip`, `apply`, and `bind` fail to compile with a concrete awaiter in the constraint). The constraint therefore keeps `byref<ICriticalNotifyCompletion>`.

`MethodBuilder.AwaitUnsafeOnCompletedTyped` (`src/IcedTasks/TaskLike.fs`) keeps that constraint. The helper is `inline internal`: the public `Bind` members inline it into consumer code, and code outside IcedTasks cannot call it. `'TOverall` cannot be inferred from the arguments, so each internal caller must pass it. Without it, the call compiles and silently takes the cast path. On `net6.0` and later it compares `typeof<'Builder>` with the eight .NET method builders (`AsyncTaskMethodBuilder`, `AsyncValueTaskMethodBuilder`, and `PoolingAsyncValueTaskMethodBuilder`, each generic and non-generic, and `AsyncVoidMethodBuilder` and `AsyncIteratorMethodBuilder`) and calls the generic method of that builder with the concrete awaiter. IcedTasks uses five of them. The other three are for builders that derive from the public base builders. In optimized code (Tier 1 and full optimization) the JIT removes the comparisons, because each builder is a struct. Tier 0 code can keep them. Other builders and the `netstandard` builds pass the awaiter as `ICriticalNotifyCompletion`. The helper is inlined into the consumer, so a library that is compiled against the `netstandard` build keeps the cast also when it runs on .NET 11. The dynamic `BindDynamic` also keeps the awaiter as `ICriticalNotifyCompletion`.

```fsharp
// src/IcedTasks/TaskLike.fs (MethodBuilder.AwaitUnsafeOnCompletedTyped)
        if System.Type.op_Equality (typeof<'Builder>, typeof<AsyncTaskMethodBuilder<'TOverall>>) then
            let typed = &Unsafe.As<'Builder, AsyncTaskMethodBuilder<'TOverall>>(&builder)
            typed.AwaitUnsafeOnCompleted(&awaiter, &stateMachine)
```

- Invariant: the call must use the method builder field by reference (`let typed = &Unsafe.As ...`). A copy loses the task that `AwaitUnsafeOnCompleted` stores in the builder, and the result never completes.
- `coldTask` has its own `Bind` that calls `sm.Data.MethodBuilder.AwaitUnsafeOnCompleted` on the concrete `AsyncTaskMethodBuilder<'T>`, so it does not use the helper.
- `tests/IcedTasks.Tests/SuspensionAllocationTests.fs` checks each builder on the two bases, three test builders (`PoolingValueTaskUnitTestBuilder`, `AsyncVoidTestBuilder`, `AsyncIteratorTestBuilder`) for the method builders that IcedTasks does not use, and `use` of an `IAsyncDisposable` whose `DisposeAsync` is pending (the `BindNoCancellation` path of the cancellable builders, through `ValueTaskAwaiter`). A struct awaiter or an `IValueTaskSource` runs the continuation at once on the measuring thread, and `GC.GetAllocatedBytesForCurrentThread` must show the same bytes for ten extra suspensions as for ten extra binds of a completed awaiter. The measurement runs on a new thread, which has no `SynchronizationContext` and uses the default `TaskScheduler`, so the background builders start inline. The disposal fixture must count one registration for each pending `DisposeAsync`. The runs use 12 and 22 binds, because `AsyncTaskMethodBuilder` caches the `Task<int>` of results up to 8. The file is not linked into the `netstandard` test projects, which use the fallback.

Lesson: on the static path, a cold or cancellable `Run` returns a function whose closure holds the whole state machine struct (fields for its awaiters and for the bound values that later steps use). Moving `__stateMachine` inside that function does not work. With `if __useResumableCode` outside the function, the compiler takes `RunDynamic` and gives no FS3511 warning. With the check inside the function, the compiler compiles static code but also captures `code` for the dynamic branch: three objects for each call and 35 helper classes instead of 2 for one expression.

## When the dynamic path runs

Debug and Release builds take the static path when the compiler can compile the state machine. With SDK 10.0.404 and 11.0.100, a Debug build makes the same struct state machines as a Release build. The dynamic path runs when the compiler cannot compile the state machine (FS3511). The tests force the dynamic path with test builders whose `Run` calls `RunDynamic`. See [test helpers](../tests/expect-helpers.md).

## Exceptions

Both paths save the exception and call `SetException` after the `try ... with` block. See [practices](../practices.md).

Related: [background builders](background-builders.md), [cancellation flow](cancellation-flow.md), [builder catalog](builder-catalog.md).
