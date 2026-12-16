# Tail calls in cancellableTask

A tail `return!` of a `cancellableTask` value is a tail call in the `net10.0` and later builds. It exists only under `#if NET10_0_OR_GREATER` (state machine) and `#if NET11_0_OR_GREATER` (runtime async). The consumer must compile with F# 10 or later, because the compiler calls `ReturnFromFinal` only for a `return!` in tail position. Human docs: `docsSrc/Explanations/Tail-calls-in-cancellableTask.md`.

| File | Contents |
|---|---|
| `CancellableTaskTailCall.fs` | `TailCallableCancellableTask<'T>`, `CancellableTaskTailCallDepth` (setting, `Bind`, `HasStackRoom`), `TailCallFlow` (flow state of a step), `PendingTailCall` (internal), `CancellableTaskTailCall<'T>.Call` (the loop on each thread), `CancellableTaskSource<'T>` |
| `CancellableTaskBuilderBase.fs` | data fields `TailCallPromise`, `IsTailCall`, `TailDepth` |
| `CancellableTask.fs` | `Run`/`RunDynamic` return an object expression with `Invoke`, `InvokeAtDepth`, `StartTailCall`. `Source` returns the struct. The intrinsic extension `type CancellableTaskBuilder with` (same module and file) has `ReturnFromFinal`, `ReturnFrom`, `Bind`, `BindReturn`, `MergeSources` for the struct. |
| `RuntimeTailCall.fs` | `RuntimeTailCallable<'T>` (`Body` set once by `Run`), `RuntimeTailCallState` (per thread), `RuntimeTailCallDriver<'T>` (`Drive`, `HandOver`, the loop), `RuntimeCancellableTaskSource<'T>` |
| `RuntimeTask.fs` | Plain builders await `Task` and `ValueTask` directly with `AsyncHelpers.Await`. They have no dependency on the tail-call driver. |
| `RuntimeCancellableTask.fs` | `RuntimeCancellableTaskBuilder.Run`, and the intrinsic extension `type RuntimeCancellableTaskBuilder with` (`ReturnFromFinal` and the struct overloads) |

## Decision flow

```mermaid
flowchart TD
    rff["ReturnFromFinal(source)"] --> isCt{"callee is a cancellableTask from Run?"}
    isCt -- no --> bind["await, as ReturnFrom"]
    isCt -- yes --> cond{"already handed over, or TailDepth >= Bind, or stack low?"}
    cond -- no --> deeper["InvokeAtDepth(ct, depth + 1), await (frame kept)"]
    cond -- yes --> first{"First hand-over after suspension?"}
    first -- yes --> wait["Await a separate promise with ConfigureAwait(false)"]
    first -- no --> hand["Use the existing promise or share the synchronous caller's task"]
    wait --> loop["Call starts the next step"]
    hand --> loop
```

```fsharp
// CancellableTask.fs, ReturnFromFinal, inside the first suspended caller's ReturnFrom
let mutable promise = AsyncTaskMethodBuilder<'T>.Create()
let task = promise.Task
CancellableTaskTailCall<'T>.Call(callee, ct, promise, true)
task.ConfigureAwait(false).GetAwaiter()
```

## Invariants

- The first hand-over shares the original method builder only if the caller never suspended. A suspended caller awaits the separate promise and finishes in its own `MoveNext`. Completing the original task later from another step can retain the saved state of the caller while an application holds the completed task.
- A driven step (`IsTailCall`) that suspended completes its private method builder with `SetResult` on hand-over, success, failure or cancellation. The debugger can then remove its task. A synchronous step has no private task to complete. Only the last step publishes a value or exception to `TailCallPromise`. See the [cleanup model](../../.agents/skills/tail-call-cleanup/SKILL.md).
- `Call` names the chain by the promise task. A second `Call` for the same chain on the same thread only records the callee in `pending`, and only when the step did not suspend or `HasStackRoom()` is false. The stack check bounds the stack of a loop whose steps resume inline inside `AwaitUnsafeOnCompleted` (an awaiter that calls the continuation at once): each such step nests one loop, and at a low stack the steps hand back instead. With sufficient stack space, a step that suspended starts a new loop at its tail call, also when it resumes inline inside the call of the chain's loop (an `AsyncLocal` change callback that completes the awaited task, a lock that the resuming code holds). So its callee starts inside the code that resumed it, on its thread and scheduler, as a direct call would.
- `sm.ResumptionPoint <> 0` means that the step suspended: a static state machine sets it at each suspension and never resets it, and a fresh state machine starts at 0. The dynamic `MoveNext` in `RunDynamic` sets it to 1 before `AwaitOnCompleted`, because the dynamic path does not use it. Both writes happen before the state machine is boxed or resumed.
- A `Call` that starts a loop saves `driving` and `pending`, clears `pending`, and restores both at the end. Code can run between a step's return and the next turn of the loop (an `AsyncLocal` change callback when `Start` restores the context), and it can start another chain on the thread.
- The loop clears `pending` when it takes a step, so no token, callee, or context stays on the thread after the chain.
- `TailCallFlow.Capture` records the step's `ExecutionContext` (with `RestoreFlow` and `SuppressFlow` around the capture when flow is suppressed, because `Capture` returns null then), the suppression, and `SynchronizationContext.Current`. `Apply` makes them current before the next step. `AsyncMethodBuilderCore.Start` restores the thread's context and `SynchronizationContext` when a step returns, so without this the next step starts with the state from before the step. The loop applies the entry state at the end.
- `CancellableTaskTailCallDepth.Bind` is read one time: `AppContext` `IcedTasks.CancellableTask.TailCallBindDepth`, then the environment variable `IcedTasks__CancellableTask__TailCallBindDepth`, then 64. An incorrect value gives 64.
- Runtime async: a derived builder can supply its own `Run` that does not read the slot. It awaits the callee directly. On the built-in builder, `ReturnFromFinal` writes `RuntimeTailCallState.Current.Next`, and `Run` reads it in the same synchronous part of the same method. `Run` reads `RuntimeTailCallState.Current` again after the body, because the body can continue on another thread.
- Runtime async: a caller sets `Owner` to the callable whose `Body` it calls, with `Depth`, or with `Driver` and `Step`. A body reads `Depth`, `Driver`, and `Step` only when `Owner` is its own callable, then clears `Owner`, `Depth`, `Driver`, `Step`, and `Next`. So a body that is not from `Run` (an adapter) or a nested body cannot take the driver of another body, and a `ReturnFromFinal` outside `Run` leaves nothing for a body that ends without a suspension. The caller clears `Owner` and `Depth` (short path) or `Owner`, `Driver`, and `Step` (`CallStep`) in a `finally` after the `Body` call, because a body that is not from `Run` does not clear them, and it can throw.
- Runtime async: below the limit, `Run` binds `callee.Body ct` to a local and then awaits it. `AsyncHelpers.Await(f ())` with a method that is not async makes the runtime add a `TransparentAwait` line to the exception trace for each level.
- Runtime async: `RuntimeTailCallDriver` owns an `AsyncTaskMethodBuilder<'T>` promise and an `int64` step counter. Each call of `Body` has a driver (`Calling`), number (`CallingStep`), and frame (`CallingFrame`) on that thread.
  - `Run` passes the same mutable local to `EnterStep(&step)` and `HandOver(callee, &step)`. The first call gives the local its number. It records the numerical address in the thread state. No byref crosses an await. The driver only compares addresses and never reads memory through the saved address.
  - The driver compares the location only for the same driver and step on the same thread. A synchronous tail call in the original frame gives the callee and its `TailCallFlow` back to the loop. A resumed step starts the callee where it resumed. A low stack overrides the frame check only if the same loop still calls this step.
  - This relies on the .NET 11 runtime restoring the local in a different frame on inline reentry. The original call is still active. A different step can resume inside an older call of the same chain. The step number prevents that older call from taking the new step's callee. If a runtime reuses the same location on inline reentry, the callee can start after the callback returns. If the location changes without suspension, the driver nests loops until the stack guard applies.
  - Check the frame at the tail call. An incomplete await in an unrelated computation says nothing about the current step. The tests cover an independent pending task per step, an inline `AsyncHelpers.Await`, and a `Source` extension that uses `task.Source`.
- Runtime async: only the loop that started the newest step completes the promise. The counter is 64-bit: with 32 bits, the number of a pending step repeats after 2^32 later steps, and its observer then completes the chain with the placeholder result. When a step ends with no `Handback`, the loop calls `Complete` at once (completed task) or from a `ContinueWith` (pending task). `Complete` does nothing when `started` changed, because then the step handed over after it resumed. `GetResult` gives the original exception object to `SetException`.
- Runtime async: the loop saves `Calling`, `CallingStep`, `CallingFrame`, `Handback`, and `HandbackFlow` before each `Body` call and restores them after it. An `AsyncLocal` change callback can start another chain on the thread after a step sets `Handback` and before its loop reads it.
- Runtime async: a direct call of `ReturnFromFinal` outside `Run` can leave a callee in `Next`. A new body clears it at entry. A body that already started and resumes there can read the stale callee. Only the computation expression must call `ReturnFromFinal`.
- Runtime async: `Run` is one closure with one parameter, and its whole body is one `__runtimeAsyncReturn` block. A block inside an `if`, a delegate, or an object expression makes F# allocate a closure on each call.

## API and binary compatibility

- When the inherited `Source` now returns a struct, the derived builder also needs a `ReturnFrom` overload for the struct. Convert `x.CancellableTask` with `SourceAwaiter` or `SourceWithToken` and call the existing overload. Check `return!` inside `try/finally` as well as in tail position.
- Derived builders that customize `ReturnFrom` must supply a matching `ReturnFromFinal` to preserve their behavior after recompilation. F# 10 can select the inherited member for a tail `return!`. It can bypass the custom overload or fail with `FS0041` for a custom source type. This is an accepted source break. For example, use `member inline this.ReturnFromFinal(x: TaskAwaiter<int>) = this.ReturnFrom(x)` when `Source` returns `TaskAwaiter<int>`. See the [migration guide](../../docsSrc/Explanations/Tail-calls-in-cancellableTask.md#migrate-a-derived-builder).

- The F# member `Source(CancellationToken -> Task<'T>)` returns `CancellableTaskSource<'T>` and has the compiled name `SourceCancellableTask`. A second member `SourceAwaiter` with `[<CompiledName("Source")>]` keeps the 0.11.9 IL method `Source(...) : FSharpFunc<CancellationToken,TaskAwaiter<i>>`. Debug consumers compiled against 0.11.9 call that IL method from each `let!` (MissingMethodException without it). The computation expression calls the F# name `Source`, so it never calls `SourceAwaiter`. Code can call `SourceAwaiter` by name. A member reference includes the name and the return type, so each compiled consumer binds to the method that it was compiled against. C# sees one `Source` method, so a C# call compiles without CS0121.
- The runtime-async `Source` has the compiled name `SourceCancellableTask`. `SourceWithToken` with `[<CompiledName("Source")>]` keeps the 0.12.0-beta002 IL method `Source(...) : WithToken<TaskAwaiter<T>>` for compiled callers such as a C# method group. Both have `[<NoDynamicInvocation>]`, so F# consumers inline them.
- Direct F# callers of `cancellableTask.Source(f)` get the struct now. That is a source change for code that used the result as an awaiter function.
- The new overloads are in a type extension in the same module and file as the builder type (an intrinsic extension), so a caller that opens only `CancellableTaskBase` and qualifies the builder sees them. As members inside the type definition they make the existing `MergeSources` bodies fail with FS0041. The runtime-async builder uses the same layout.

## Lessons

- `[<TailCall>]` (FS3569) checks the code after inline expansion. Each inline builder member wraps the callee in a lambda, so it warns on each `return!`.
- A curried or wrapped callee (`return! f n ct`, `CancellableTask.map`) is not a `TailCallableCancellableTask`, so it awaits.
- Hot `Task` sources have started, so they cannot hand over.

## Tests

`tests/IcedTasks.Tests/CancellableTaskTailCallTests.fs` runs in `IcedTasks.Tests` (state machine, net10.0 and net11.0) and in `IcedTasks.Tests.RuntimeAsync` (`TEST_RUNTIME_ASYNC`). The tests that call `requireBoundedStack` first compare frame counts on a 64 MB stack. The inline resumption and pending `backgroundCancellableTask` tests each run on a 1 MB stack in a child process. Each depth setting test starts a fresh process because the builder caches the limit.

`checkCallbackOrder` detects synchronous hand-over at depth zero and above the default limit. Context restoration can run an `AsyncLocal` callback before the loop starts the callee. A `let!` followed by `return` starts the callee first and keeps the caller alive.

Related: [run and start paths](run-and-start-paths.md), [runtime task](runtime-task.md), [cancellation flow](cancellation-flow.md), [namespaces and TFMs](namespaces-and-tfms.md).
