# Tail calls in cancellableTask

A tail `return!` of a `cancellableTask` value is a tail call in the `net10.0` and later builds. It exists only under `#if NET10_0_OR_GREATER` (state machine) and `#if NET11_0_OR_GREATER` (runtime async). The consumer must compile with F# 10 or later, because the compiler calls `ReturnFromFinal` only for a `return!` in tail position. Human docs: `docsSrc/Explanations/Tail-calls-in-cancellableTask.md`.

| File | Contents |
|---|---|
| `CancellableTaskTailCall.fs` | `TailCallableCancellableTask<'T>`, `CancellableTaskTailCallDepth` (setting, `Bind`, `HasStackRoom`), `TailCallFlow` (flow state of a step), `PendingTailCall` (internal), `CancellableTaskTailCall<'T>.Call` (the loop on each thread), `CancellableTaskSource<'T>` |
| `CancellableTaskBuilderBase.fs` | data fields `TailCallPromise`, `IsTailCall`, `TailDepth` |
| `CancellableTask.fs` | `Run`/`RunDynamic` return an object expression with `Invoke`, `InvokeAtDepth`, `StartTailCall`. `Source` returns the struct. The intrinsic extension `type CancellableTaskBuilder with` (same module and file) has `ReturnFromFinal`, `ReturnFrom`, `Bind`, `BindReturn`, `MergeSources` for the struct. |
| `RuntimeTailCall.fs` (compiles before `RuntimeTask.fs`, because `RuntimeAwait` calls `Suspending`) | `RuntimeTailCallable<'T>` (`Body` set once by `Run`), `RuntimeTailCallState` (per thread: `Owner`, `Depth`, `Driver`, `Step`, `Next`, `Calling`, `CallingStep`, `Handback`, `HandbackFlow`, `Suspended`, `Suspending`, internal `CallStep`), `RuntimeTailCallDriver<'T>` (`Drive`, `HandOver`, the loop), `RuntimeCancellableTaskSource<'T>` |
| `RuntimeTask.fs` | `RuntimeAwait` (`awaitAwaiter`, `awaitTask`, `awaitUnitTask`, `awaitValueTask`, `awaitUnitValueTask`, `usingAsync`): each await of every runtime builder goes through these helpers, which call `Suspending` when the operation is not complete |
| `RuntimeCancellableTask.fs` | `RuntimeCancellableTaskBuilder.Run`, and the intrinsic extension `type RuntimeCancellableTaskBuilder with` (`ReturnFromFinal` and the struct overloads) |

## Decision flow

```mermaid
flowchart TD
    rff["ReturnFromFinal(source)"] --> isCt{"callee is a cancellableTask from Run?"}
    isCt -- no --> bind["await, as ReturnFrom"]
    isCt -- yes --> cond{"already handed over, or TailDepth >= Bind, or stack low?"}
    cond -- no --> deeper["InvokeAtDepth(ct, depth + 1), await (frame kept)"]
    cond -- yes --> hand["promise = MethodBuilder copy, Call(callee, ct, promise, ResumptionPoint <> 0)"]
    hand --> loop["loop on the thread starts each next step"]
```

```fsharp
// src/IcedTasks/CancellableTask.fs (type CancellableTaskBuilder with, simplified)
match box source.CancellableTask with
| :? TailCallableCancellableTask<'T> as callee when
    sm.Data.IsTailCall || sm.Data.TailDepth >= CancellableTaskTailCallDepth.Bind
    || not (CancellableTaskTailCallDepth.HasStackRoom()) ->
    sm.Data.ThrowIfCancellationRequested()
    if not sm.Data.IsTailCall then
        sm.Data.MethodBuilder.Task |> ignore
        sm.Data.TailCallPromise <- sm.Data.MethodBuilder
    CancellableTaskTailCall<'T>.Call(callee, sm.Data.CancellationToken, sm.Data.TailCallPromise, sm.ResumptionPoint <> 0)
    false
| :? TailCallableCancellableTask<'T> as callee ->
    this.ReturnFrom(fun ct -> Awaitable.GetTaskAwaiter(callee.InvokeAtDepth(ct, sm.Data.TailDepth + 1))).Invoke(&sm)
| _ -> this.ReturnFrom(fun ct -> Awaitable.GetTaskAwaiter(source.CancellableTask ct)).Invoke(&sm)
```

## Invariants

- The step that hands over completes nothing. The last step completes the promise with `SetResult` or `SetException`, so the caller sees one task with the original exception or `OperationCanceledException`.
- `Call` names the chain by the promise task. A second `Call` for the same chain on the same thread only records the callee in `pending`, and only when the step did not suspend or `HasStackRoom()` is false. The stack check bounds the stack of a loop whose steps resume inline inside `AwaitUnsafeOnCompleted` (an awaiter that calls the continuation at once): each such step nests one loop, and at a low stack the steps hand back instead. A step that suspended always starts a new loop at its tail call, also when it resumes inline inside the call of the chain's loop (an `AsyncLocal` change callback that completes the awaited task, a lock that the resuming code holds). So its callee starts inside the code that resumed it, on its thread and scheduler, as a direct call would.
- `sm.ResumptionPoint <> 0` means that the step suspended: a static state machine sets it at each suspension and never resets it, and a fresh state machine starts at 0. The dynamic `MoveNext` in `RunDynamic` sets it to 1 before `AwaitOnCompleted`, because the dynamic path does not use it. Both writes happen before the state machine is boxed or resumed.
- A `Call` that starts a loop saves `driving` and `pending`, clears `pending`, and restores both at the end. Code can run between a step's return and the next turn of the loop (an `AsyncLocal` change callback when `Start` restores the context), and it can start another chain on the thread.
- The loop clears `pending` when it takes a step, so no token, callee, or context stays on the thread after the chain.
- `TailCallFlow.Capture` records the step's `ExecutionContext` (with `RestoreFlow` and `SuppressFlow` around the capture when flow is suppressed, because `Capture` returns null then), the suppression, and `SynchronizationContext.Current`. `Apply` makes them current before the next step. `AsyncMethodBuilderCore.Start` restores the thread's context and `SynchronizationContext` when a step returns, so without this the next step starts with the state from before the step. The loop applies the entry state at the end.
- `CancellableTaskTailCallDepth.Bind` is read one time: `AppContext` `IcedTasks.CancellableTask.TailCallBindDepth`, then the environment variable `IcedTasks__CancellableTask__TailCallBindDepth`, then 64. An incorrect value gives 64.
- Runtime async: `ReturnFromFinal` writes `RuntimeTailCallState.Current.Next`, and `Run` reads it in the same synchronous part of the same method. `Run` reads `RuntimeTailCallState.Current` again after the body, because the body can continue on another thread.
- Runtime async: a caller sets `Owner` to the callable whose `Body` it calls, with `Depth`, or with `Driver` and `Step`. A body reads `Depth`, `Driver`, and `Step` only when `Owner` is its own callable, then clears `Owner`, `Depth`, `Driver`, `Step`, and `Next`. So a body that is not from `Run` (an adapter) or a nested body cannot take the driver of another body, and a `ReturnFromFinal` outside `Run` leaves nothing for a body that ends without a suspension. The caller clears `Owner` and `Depth` (short path) or `Owner`, `Driver`, and `Step` (`CallStep`) in a `finally` after the `Body` call, because a body that is not from `Run` does not clear them, and it can throw.
- Runtime async: below the limit, `Run` binds `callee.Body ct` to a local and then awaits it. `AsyncHelpers.Await(f ())` with a method that is not async makes the runtime add a `TransparentAwait` line to the exception trace for each level.
- Runtime async: `RuntimeTailCallDriver` has an `AsyncTaskMethodBuilder<'T>` promise and an `int64` step counter `started`. The loop gives each step a new number. Around each `Body` call it sets `Calling` to itself, `CallingStep` to the number of the step, and `Suspended` to false. Each await of the runtime builders (`RuntimeAwait.awaitAwaiter`: `let!`, `do!`, `and!`, `return!`, `use`, `for`, and the `Started<'T>` of each `Source`) calls `RuntimeTailCallState.Suspending()` when the awaiter is not complete, and that sets `Suspended`. The `Task` and `ValueTask` helpers check `IsCompleted` and then call `AsyncHelpers.Await`, which checks the completion again. An operation that completes between the two checks sets `Suspended` with no suspension, and the step runs one nested loop at its tail call. The awaiter form (`awaitAwaiter (task.GetAwaiter())`) has one check, but a suspended await took 4 to 14% more time (2026-12-08, 6 runs), so the helpers keep `AsyncHelpers.Await`, and the stack check bounds the nesting. A `Source` extension that returns the `Started<'T>` of the plain `task.Source` also sets it. `RuntimeTailCallable.Invoke` (each start of a runtime `cancellableTask` that is not a call of the loop) saves `Suspended` before the `Body` call and writes it back after the call, so a computation that the step starts and does not await does not mark the step. A driven step that makes a tail call calls `HandOver(callee, step)` with its own number:
  - When `Calling` and `CallingStep` of its thread are this driver and this step, the step is in its own `Body` call. When `Suspended` is false, or `HasStackRoom()` is false, it puts the callee and its `TailCallFlow` in `Handback`, and the loop applies the flow and runs the callee.
  - Otherwise the step suspended. `HandOver` runs the loop on that thread, inside the step, as a direct call would. So the next step starts inside the code that resumed the step, on the thread, the `SynchronizationContext`, and the `TaskScheduler` where the step resumed. No code outside the step decides where the next step runs.
  - The marker covers a step that resumes inline inside its own `Body` call, on any scheduler. The step number covers a step that resumes inline on a thread where the loop is in the `Body` call of an older step of the same chain, before that step suspends, because the marker of the resumed step was written on another thread or in another `Body` call. In both cases a handback would start the callee in the wrong place, or let the step's own observer complete the chain with the placeholder result.
  - A suspension in code that the step calls without `Invoke` (the `and!` helper method, a `backgroundCancellableTask`, `cancellableValueTask`, or plain runtime `task` that the step starts) also sets `Suspended`. The step then runs a nested loop. Each such step adds about four frames, until `HasStackRoom()` is false and the steps hand back. The "Stack" tests check the started `cancellableTask` (constant frames), the started `backgroundCancellableTask`, and the inline awaiter (depth 5000 on a 1 MB stack).
- Runtime async: only the loop that started the newest step completes the promise. The counter is 64-bit: with 32 bits, the number of a pending step repeats after 2^32 later steps, and its observer then completes the chain with the placeholder result. When a step ends with no `Handback`, the loop calls `Complete` at once (completed task) or from a `ContinueWith` (pending task). `Complete` does nothing when `started` changed, because then the step handed over after it resumed. `GetResult` gives the original exception object to `SetException`.
- Runtime async: the loop saves `Calling`, `CallingStep`, `Suspended`, `Handback`, and `HandbackFlow` before each `Body` call and restores them after it. An `AsyncLocal` change callback can start another chain on the thread after a step sets `Handback` and before its loop reads it.
- Runtime async: a direct call of `ReturnFromFinal` outside a `Run` body leaves `Next` on the thread, and the next body that ends there runs it. Only the computation expression must call `ReturnFromFinal`.
- Runtime async: `Run` is one closure with one parameter, and its whole body is one `__runtimeAsyncReturn` block. A block inside an `if`, a delegate, or an object expression makes F# allocate a closure on each call.

## API and binary compatibility

- The F# member `Source(CancellationToken -> Task<'T>)` returns `CancellableTaskSource<'T>` and has the compiled name `SourceCancellableTask`. A second member `SourceAwaiter` with `[<CompiledName("Source")>]` keeps the 0.11.9 IL method `Source(...) : FSharpFunc<CancellationToken,TaskAwaiter<i>>`. Debug consumers compiled against 0.11.9 call that IL method from each `let!` (MissingMethodException without it). The computation expression calls the F# name `Source`, so it never calls `SourceAwaiter`. Code can call `SourceAwaiter` by name. A member reference includes the name and the return type, so each compiled consumer binds to the method that it was compiled against. C# sees one `Source` method, so a C# call compiles without CS0121.
- The runtime-async `Source` has the compiled name `SourceCancellableTask`. `SourceWithToken` with `[<CompiledName("Source")>]` keeps the 0.12.0-beta002 IL method `Source(...) : WithToken<TaskAwaiter<T>>` for compiled callers such as a C# method group. Both have `[<NoDynamicInvocation>]`, so F# consumers inline them.
- Direct F# callers of `cancellableTask.Source(f)` get the struct now. That is a source change for code that used the result as an awaiter function.
- The new overloads are in a type extension in the same module and file as the builder type (an intrinsic extension), so a caller that opens only `CancellableTaskBase` and qualifies the builder sees them. As members inside the type definition they make the existing `MergeSources` bodies fail with FS0041. The runtime-async builder uses the same layout.

## Lessons

- `[<TailCall>]` (FS3569) checks the code after inline expansion. Each inline builder member wraps the callee in a lambda, so it warns on each `return!`.
- A curried or wrapped callee (`return! f n ct`, `CancellableTask.map`) is not a `TailCallableCancellableTask`, so it awaits.
- Hot `Task` sources have started, so they cannot hand over.

## Tests

`tests/IcedTasks.Tests/CancellableTaskTailCallTests.fs` runs in `IcedTasks.Tests` (state machine, net10.0 and net11.0) and in `IcedTasks.Tests.RuntimeAsync` (`TEST_RUNTIME_ASYNC`). Frame-count tests run on a 64 MB stack, and each deep run first checks that the stack is bounded, so a regression fails the test and does not crash the host.

Related: [run and start paths](run-and-start-paths.md), [runtime task](runtime-task.md), [cancellation flow](cancellation-flow.md), [namespaces and TFMs](namespaces-and-tfms.md).
