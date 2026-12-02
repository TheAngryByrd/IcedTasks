# Tail calls in cancellableTask

A tail `return!` of a `cancellableTask` value is a tail call in the `net10.0` and later builds. It exists only under `#if NET10_0_OR_GREATER` (state machine) and `#if NET11_0_OR_GREATER` (runtime async). The consumer must compile with F# 10 or later, because the compiler calls `ReturnFromFinal` only for a `return!` in tail position. Human docs: `docsSrc/Explanations/Tail-calls-in-cancellableTask.md`.

| File | Contents |
|---|---|
| `CancellableTaskTailCall.fs` | `TailCallableCancellableTask<'T>`, `CancellableTaskTailCallDepth` (setting, `Bind`, `HasStackRoom`), `TailCallFlow` (flow state of a step), `PendingTailCall` (internal), `CancellableTaskTailCall<'T>.Call` (the loop on each thread), `CancellableTaskSource<'T>` |
| `CancellableTaskBuilderBase.fs` | data fields `TailCallPromise`, `IsTailCall`, `TailDepth` |
| `CancellableTask.fs` | `Run`/`RunDynamic` return an object expression with `Invoke`, `InvokeAtDepth`, `StartTailCall`. `Source` returns the struct. The intrinsic extension `type CancellableTaskBuilder with` (same module and file) has `ReturnFromFinal`, `ReturnFrom`, `Bind`, `BindReturn`, `MergeSources` for the struct. |
| `RuntimeTailCall.fs` | `RuntimeTailCallable<'T>` (`Body` set once by `Run`), `RuntimeTailCallState` (per thread: `Owner`, `Depth`, `Driver`, `Step`, `Next`, `Calling`, `CallingStep`, `CallingScheduler`, `Handback`, `HandbackFlow`, internal `CallStep`), `RuntimeTailCallDriver<'T>` (`Drive`, `HandOver`, the loop), `RuntimeCancellableTaskSource<'T>` |
| `RuntimeCancellableTask.fs` | `RuntimeCancellableTaskBuilder.Run` and the intrinsic extension `type RuntimeCancellableTaskBuilder with` (`ReturnFromFinal` and the struct overloads) |

## Decision flow

```mermaid
flowchart TD
    rff["ReturnFromFinal(source)"] --> isCt{"callee is a cancellableTask from Run?"}
    isCt -- no --> bind["await, as ReturnFrom"]
    isCt -- yes --> cond{"already handed over, or TailDepth >= Bind, or stack low?"}
    cond -- no --> deeper["InvokeAtDepth(ct, depth + 1), await (frame kept)"]
    cond -- yes --> hand["promise = MethodBuilder copy, Call(callee, ct, promise)"]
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
    CancellableTaskTailCall<'T>.Call(callee, sm.Data.CancellationToken, sm.Data.TailCallPromise)
    false
| :? TailCallableCancellableTask<'T> as callee ->
    this.ReturnFrom(fun ct -> Awaitable.GetTaskAwaiter(callee.InvokeAtDepth(ct, sm.Data.TailDepth + 1))).Invoke(&sm)
| _ -> this.ReturnFrom(fun ct -> Awaitable.GetTaskAwaiter(source.CancellableTask ct)).Invoke(&sm)
```

## Invariants

- The step that hands over completes nothing. The last step completes the promise with `SetResult` or `SetException`, so the caller sees one task with the original exception or `OperationCanceledException`.
- `Call` names the chain by the promise task, and records `TaskScheduler.Current` of its loop in `drivingScheduler`. A second `Call` for the same chain on the same thread and scheduler only records the callee in `pending`. A step that resumes inline inside the loop's call on another scheduler starts a nested loop, so its callee starts on that scheduler. A step that suspends ends the loop. Its tail call later makes a new loop on the thread where it resumes.
- A `Call` that starts a loop saves `driving`, `drivingScheduler`, and `pending`, clears `pending`, and restores all three at the end. Code can run between a step's return and the next turn of the loop (an `AsyncLocal` change callback when `Start` restores the context), and it can start another chain on the thread.
- The loop clears `pending` when it takes a step, so no token, callee, or context stays on the thread after the chain.
- `TailCallFlow.Capture` records the step's `ExecutionContext` (with `RestoreFlow` and `SuppressFlow` around the capture when flow is suppressed, because `Capture` returns null then), the suppression, and `SynchronizationContext.Current`. `Apply` makes them current before the next step. `AsyncMethodBuilderCore.Start` restores the thread's context and `SynchronizationContext` when a step returns, so without this the next step starts with the state from before the step. The loop applies the entry state at the end.
- `CancellableTaskTailCallDepth.Bind` is read one time: `AppContext` `IcedTasks.CancellableTask.TailCallBindDepth`, then the environment variable `IcedTasks__CancellableTask__TailCallBindDepth`, then 64. An incorrect value gives 64.
- Runtime async: `ReturnFromFinal` writes `RuntimeTailCallState.Current.Next`, and `Run` reads it in the same synchronous part of the same method. `Run` reads `RuntimeTailCallState.Current` again after the body, because the body can continue on another thread.
- Runtime async: a caller sets `Owner` to the callable whose `Body` it calls, with `Depth`, or with `Driver` and `Step`. A body reads `Depth`, `Driver`, and `Step` only when `Owner` is its own callable, then clears `Owner`, `Depth`, `Driver`, `Step`, and `Next`. So a body that is not from `Run` (an adapter) or a nested body cannot take the driver of another body, and a `ReturnFromFinal` outside `Run` leaves nothing for a body that ends without a suspension. The caller clears `Owner` and `Depth` (short path) or `Owner`, `Driver`, and `Step` (`CallStep`) in a `finally` after the `Body` call, because a body that is not from `Run` does not clear them, and it can throw.
- Runtime async: below the limit, `Run` binds `callee.Body ct` to a local and then awaits it. `AsyncHelpers.Await(f ())` with a method that is not async makes the runtime add a `TransparentAwait` line to the exception trace for each level.
- Runtime async: `RuntimeTailCallDriver` has an `AsyncTaskMethodBuilder<'T>` promise and an `int64` step counter `started`. The loop gives each step a new number. Around each `Body` call it sets `Calling` to itself, `CallingStep` to the number of the step, and `CallingScheduler` to `TaskScheduler.Current`. A driven step that makes a tail call calls `HandOver(callee, step)` with its own number:
  - When `Calling`, `CallingStep`, and `CallingScheduler` of its thread are this driver, this step, and the current scheduler, the step is in its own `Body` call on the loop's scheduler. It puts the callee and its `TailCallFlow` in `Handback`, and the loop applies the flow and runs the callee.
  - Otherwise the step resumed after a suspension. `HandOver` runs the loop on that thread, inside the step, as a direct call would. So the next step starts on the thread, the `SynchronizationContext`, and the `TaskScheduler` where the step resumed. No code outside the step decides where the next step runs.
  - The step number matters when a step resumes inline on a thread where the loop is in the `Body` call of an older step of the same chain (an `AsyncLocal` change callback can do that). The scheduler matters when a step resumes inline inside its own `Body` call on another scheduler. In both cases a handback would start the callee in the wrong place, or let the step's own observer complete the chain with the placeholder result.
- Runtime async: only the loop that started the newest step completes the promise. The counter is 64-bit: with 32 bits, the number of a pending step repeats after 2^32 later steps, and its observer then completes the chain with the placeholder result. When a step ends with no `Handback`, the loop calls `Complete` at once (completed task) or from a `ContinueWith` (pending task). `Complete` does nothing when `started` changed, because then the step handed over after it resumed. `GetResult` gives the original exception object to `SetException`.
- Runtime async: the loop saves `Calling`, `CallingStep`, `CallingScheduler`, `Handback`, and `HandbackFlow` before each `Body` call and restores them after it. Each restore is necessary: a step that resumes inline on another scheduler and then binds a synchronous chain past the limit runs an inner loop, and without the restore of `CallingScheduler` the step finds its own scheduler there and hands back (the D2 test with an inner chain fails). The state-machine `drivingScheduler` restore is necessary for the same reason, as the state-machine `Call` saves `driving` and `pending`. An `AsyncLocal` change callback can start another chain on the thread after a step sets `Handback` and before its loop reads it.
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
