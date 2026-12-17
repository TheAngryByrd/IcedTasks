# Tail calls in tailCallCancellableTask

A tail `return!` of a `tailCallCancellableTask` value is a tail call in the `net10.0` and later builds. It exists only under `#if NET10_0_OR_GREATER` (state machine) and `#if NET11_0_OR_GREATER` (runtime async). The consumer must compile with F# 10 or later, to select `ReturnFromFinal` for a tail `return!`. Human docs: `docsSrc/Explanations/Tail-calls-in-cancellableTask.md`.

| File | Contents |
|---|---|
| `CancellableTaskTailCall.fs` | `TailCallableCancellableTask<'T>`, `CancellableTaskTailCallDepth` (setting, `Bind`, `HasStackRoom`), `TailCallFlow` (flow state of a step), `TaskLoop<'T>` (private), `CancellableTaskTailCall<'T>.Call` (the loop on each thread), `CancellableTaskSource<'T>` |
| `TaskLike.fs` | `TailCallMethodBuilder` contains `Inner`, `TailCallPromise`, `IsTailCall`, `TailDepth`, and `ScopeDepth`. The typed awaiter path calls `Inner` directly. |
| `CancellableTask.fs` | `Run`/`RunDynamic` return an object expression with `Invoke`, `InvokeAtDepth`, `StartTailCall`. `Source` returns the struct. The intrinsic extension `type TailCallCancellableTaskBuilder with` (same module and file) has `ReturnFromFinal`, `ReturnFrom`, `Bind`, `BindReturn`, `MergeSources` for the struct. |
| `RuntimeTailCall.fs` | `RuntimeTailCallable<'T>` (`Body` set once by `Run`), `RuntimeTailCallState` (per thread), `RuntimeTailCallDriver<'T>` (`Drive`, `HandOver`, the loop), `RuntimeTailCallLoop` (internal) |
| `RuntimeTask.fs` | Plain builders await `Task` and `ValueTask` directly with `AsyncHelpers.Await`. They have no dependency on the tail-call driver. |
| `RuntimeCancellableTask.fs` | `RuntimeTailCallCancellableTaskBuilder.Run`, and the intrinsic extension `type RuntimeTailCallCancellableTaskBuilder with` (`ReturnFromFinal` and the struct overloads) |

`RuntimeTailCallable.InvokeStep` requires a non-null task from `Body`. If an adapter returns a null task, direct invocation throws `InvalidOperationException`. The bound caller and the driver publish that exception through the task of the chain.

The depth limit bounds the number of consecutive callers that await the next step. It does not bound the total allocation or the data that the computation keeps alive. For example, `return! loop (item :: items)` keeps the growing list alive.

## Decision flow

```mermaid
flowchart TD
    rff["ReturnFromFinal(source)"] --> exact{"Built-in state-machine builder?"}
    exact -- no --> bind["await, as ReturnFrom"]
    exact -- yes --> scope{"ScopeDepth = 0?"}
    scope -- no --> bind
    scope -- yes --> isCt{"callee is a state-machine tailCallCancellableTask from Run?"}
    isCt -- no --> bind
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
- `Call` identifies the chain by the promise task. A synchronous step gives its callee to the current loop. With enough stack space, a resumed step starts its callee inside the code that resumed it. With little stack space, it searches the active loops on its thread for the nearest matching promise. Another chain can sit above this loop. If no loop matches, the step starts a loop.
- `sm.ResumptionPoint <> 0` means that the step suspended: a static state machine sets it at each suspension and never resets it, and a fresh state machine starts at 0. The dynamic `MoveNext` in `RunDynamic` sets it to 1 before `AwaitOnCompleted`, because the dynamic path does not use it. Both writes happen before the state machine is boxed or resumed.
- Each `TaskLoop` owns its callee, token and flow state. The thread holds the newest loop in `driving`. Each loop links to its parent. The `finally` restores the parent before it restores the entry context.
- The loop clears `Next` before it applies the pending flow. An `AsyncLocal` callback can start another chain during that call.
- `TailCallFlow.Capture` captures the execution context without changing flow. Public `Capture` returns null under suppression. Only this path binds the internal .NET `CaptureForRestore` method by reflection. If it is absent, fail with `PlatformNotSupportedException`. Never enable flow for the restore. An `AsyncLocal` callback can queue work before the loop can suppress flow again. `Apply` sets the synchronization context before it restores the execution context. The loop restores its entry context on exit.
- `CancellableTaskTailCallDepth.Bind` is read one time: `AppContext` `IcedTasks.CancellableTask.TailCallBindDepth`, then the environment variable `IcedTasks__CancellableTask__TailCallBindDepth`, then 64. An incorrect value gives 64.
- Both implementations check the actual builder type in `ReturnFromFinal`. A subclass awaits each callee. A custom `Run` can wrap the step in `TryFinally`. A state-machine hand-over returns `false` without scheduling a resumption, so that wrapper would never run its cleanup. A custom runtime-async `Run` can omit the slot read. Use the built-in builder for recursion and put cleanup around the loop.
- Runtime async: on the built-in builder, `ReturnFromFinal` writes `RuntimeTailCallState.Current.Next`, and `Run` reads it in the same synchronous part of the same method. `Run` reads `RuntimeTailCallState.Current` again after the body, because the body can continue on another thread.
- Runtime async: a caller sets `Owner` to the callable whose `Body` it calls, with `Depth`, or with `Driver` and `Step`. A body reads `Depth`, `Driver`, and `Step` only when `Owner` is its own callable, then clears `Owner`, `Depth`, `Driver`, `Step`, and `Next`. So a body that is not from `Run` (an adapter) or a nested body cannot take the driver of another body, and a `ReturnFromFinal` outside `Run` leaves nothing for a body that ends without a suspension. The caller clears `Owner` and `Depth` (short path) or `Owner`, `Driver`, and `Step` (`CallStep`) in a `finally` after the `Body` call, because a body that is not from `Run` does not clear them, and it can throw.
- Runtime async: `BindOrDrive` returns the task in a one-field value tuple. This prevents the .NET 11 runtime from adding `TransparentAwait` and helper frames for each bound call in Release. A pre-cancelled call through `Invoke` or `CallStep` returns `Task.FromCanceled` before it enters `Body`.
- Runtime async: `RuntimeTailCallDriver` owns an `AsyncTaskMethodBuilder<'T>` promise and an `int64` step counter. Each call of `Body` has a driver, step number and frame in `RuntimeTailCallLoop` on that thread.
  - `Run` passes the same mutable local to `EnterStep(callable, &step)` and `HandOver(callee, &step)`. The first call gives the local its number. It records the numerical address in the thread state. No byref crosses an await. The driver only compares addresses and never reads memory through the saved address.
  - The driver compares the location only for the same driver and step on the same thread. A synchronous tail call in the original frame gives the callee and its `TailCallFlow` back to the loop. A resumed step with enough stack starts the callee where it resumed. A low stack overrides the frame check only if the same loop still calls this step.
  - This relies on the .NET 11 runtime restoring the local in a different frame on inline reentry. The original call is still active. A different step can resume inside an older call of the same chain. The step number prevents that older call from taking the new step's callee. If a runtime reuses the same location on inline reentry, the callee can start after the callback returns. If the location changes without suspension, the driver nests loops until the stack guard applies.
  - Check the frame at the tail call. An incomplete await in an unrelated computation says nothing about the current step. The tests cover an independent pending task per step, an inline `AsyncHelpers.Await`, and a `Source` extension that uses `task.Source`.
- Runtime async: only the loop that started the newest step can publish a step result. The counter is 64-bit: with 32 bits, the number of a pending step repeats after 2^32 later steps, and its observer then completes the chain with the placeholder result. When a step ends with no `Handback`, the loop calls `Complete` at once (completed task) or from `ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted` (pending task). The observer must not capture the previous execution context. A pending step can clear a large `AsyncLocal` value before it suspends. `Complete` does nothing when `started` changed, because then the step handed over after it resumed. `GetResult` gives the original exception object to `SetException`.
- Runtime async: the thread points to the active loop during `CallStep`. A nested loop links to its parent and restores that link in `finally`. With little stack space, `HandOver` searches these loops for both the driver and the step. Only that loop receives the callee and its flow. An unrelated loop keeps its pending work.
- Runtime async: if no active loop owns the step and stack space is low, `Queue` captures `TailCallFlow` and reserves a number in `started` before queueing. The earlier observer can run before the worker. Its step number must already be stale. The worker applies the captured flow, starts `Loop` with a new number, and restores its own flow on exit. The task scheduler can change. If the queue rejects the call or the worker fails before it starts a step, the driver faults the promise. The worker can report a setup error only while it owns the reservation. A later error on worker exit cannot replace a pending result. The loop assumes that the runtime can restore a captured context. If memory exhaustion prevents a handback from restoring it, the promise can stay pending. An older active loop for the same chain cannot take the call. Two custom awaiters on alternating threads can each hold such a loop.

## Inline binary contract, version 1

F# copies builder code into the consumer. Preserve these meanings for binaries that use version 1. If they must change, add new entry points and keep the old ones for those consumers. Before changing this protocol, run a consumer compiled against version 1 with the new DLL. The 0.11.9 binary check covers ordinary builders only.

- Both implementations require the exact built-in builder type for a tail call. A subclass uses an ordinary await even if it inherits `Run` or the caller upcasts it. This starts the callee at depth zero. Check both rules with a precompiled consumer before changing either one. Replacing the DLL cannot change a rule that the compiler copied into the caller.
- State-machine consumers use `ScopeDepth` to count open resource and enumerator scopes. Each `Using` increments it on entry and decrements it in compensation. Both forms of `For` use this rule. Some F# 10 compilers select `ReturnFromFinal` inside those scopes (dotnet/fsharp#19403). Nonzero depth forces an ordinary await even in a driven step. The next eligible call after scope exit uses the original tail depth.
- State machine: inline code uses `TailCallMethodBuilder.Inner` by reference. `TailDepth` counts bound calls. When `IsTailCall` is true, `TailCallPromise` owns the chain result. Both `StartTailCall` implementations copy the promise before they set this flag. The first caller materializes the task of `Inner` or the separate promise before it passes the builder by value. Pass that promise, the token and the suspension flag to `CancellableTaskTailCall.Call`. Complete the private task of a suspended step once.
- Runtime async: `EnterStep` consumes the owner, depth, driver and step before the body runs. Only a loop with its `Active` link installed can supply a non-null driver to `CallStep`. Pass the same step local by reference to `HandOver`. `SetNext` and `TakeNext` transfer one callee on the current thread. `BindOrDrive` starts the initial chain or binds the callee. These helpers own the internal fields. A new consumer must not read those fields directly.
- Runtime async: a direct call of `ReturnFromFinal` outside `Run` can leave a callee in `Next`. A new body clears it at entry. A body that already started and resumes there can read the stale callee. Only the computation expression must call `ReturnFromFinal`.
- Runtime async: `Run` is one closure with one parameter, and its whole body is one `__runtimeAsyncReturn` block. A block inside an `if`, a delegate, or an object expression makes F# allocate a closure on each call.

## Builder selection

- Only `tailCallCancellableTask` implements the hand-over protocol. Its state-machine and runtime-async types both inherit the corresponding builder base. The original builders keep their `Run`, `Source`, and `ReturnFrom` methods. They do not inherit `ReturnFromFinal`.
- A call across the builder boundary awaits the result. A recursive cycle must use the same tail-call builder at each step. A caller outside the cycle can use either builder.
- The new overloads are in a type extension in the same module and file as the builder type (an intrinsic extension), so a caller that opens only `CancellableTaskBase` and qualifies the builder sees them. As members inside the type definition they make the existing `MergeSources` bodies fail with FS0041. The runtime-async builder uses the same layout.

## Lessons

- `[<TailCall>]` (FS3569) checks the code after inline expansion. Each inline builder member wraps the callee in a lambda, so it warns on each `return!`.
- A curried or wrapped callee (`return! f n ct`, `CancellableTask.map`) is not a `TailCallableCancellableTask`, so it awaits.
- Hot `Task` sources have started, so they cannot hand over.

## Tests

`tests/IcedTasks.Tests/CancellableTaskTailCallTests.fs` runs in `IcedTasks.Tests` (state machine, net10.0 and net11.0) and in `IcedTasks.Tests.RuntimeAsync` (`TEST_RUNTIME_ASYNC`). The tests that call `requireBoundedStack` first compare frame counts at depths 1000 and 5000 on a 64 MB stack. They stop the deep run if the count grows by 100 or more. A decrease in frame count does not indicate stack growth. The million-call static, dynamic and mutual recursion tests each run in a child process on a 1 MB stack. The inline resumption, foreign chain, stack guard and pending `backgroundCancellableTask` tests each run on a 1 MB stack in a child process. Each depth setting test starts a fresh process because the builder caches the limit.

`checkCallbackOrder` detects synchronous hand-over at depth zero and above the default limit. Context restoration can run an `AsyncLocal` callback before the loop starts the callee. A `let!` followed by `return` starts the callee first and keeps the caller alive. On .NET 11, both directions between the two builders must start the callee before the callback.

Related: [run and start paths](run-and-start-paths.md), [runtime task](runtime-task.md), [cancellation flow](cancellation-flow.md), [namespaces and TFMs](namespaces-and-tfms.md).
