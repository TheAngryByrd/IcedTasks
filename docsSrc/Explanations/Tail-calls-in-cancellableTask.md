---
title: Tail calls in tailCallCancellableTask
category: Explanations
categoryindex: 3
index: 8
---

# Tail calls in tailCallCancellableTask

Use `cancellableTask` for ordinary operations. Use `tailCallCancellableTask` for each recursive step that must run with limited stack space. Both builders return `CancellableTask<'T>`. Use the same implementation for all steps in a cycle, even across assemblies. The state-machine and runtime-async builders have the same name, but a call between them uses an ordinary await. A caller outside the cycle can use either builder to await the result.

For example, this function counts down without keeping one frame per call.

```fsharp
open IcedTasks

let rec countDown (n: int) : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            return! countDown (n - 1)
    }
```

Without tail calls, each `return!` awaits the next call. Each level then stays alive until the level below it completes:

- If the calls complete synchronously, each level adds frames to the stack. A deep loop can cause a `StackOverflowException`, and the process stops.
- If the calls wait, each level keeps a task on the heap until the loop ends.

In the `net10.0` and later builds of IcedTasks, `tailCallCancellableTask` makes a tail `return!` of another `tailCallCancellableTask` a tail call. The builder limits the number of callers that wait for the result. After hand-over, the loop can run more steps without keeping a stack frame or a waiting task for each step.

Each step can still allocate memory. For example, if each step adds an item to a list and passes it to the next step, the list grows with the number of calls. See [Limits](#limits).

## Requirements

A tail call occurs only when all of these conditions are true:

- The project loads the `net10.0` or later build of IcedTasks. The `net9.0` build does not include this builder, even if your project uses F# 10.
- The project compiles with F# 10 or later (`LangVersion` 10.0 or later). The builder members are inline, so the language version of your project decides. For [runtime async](../How-To-Guides/Use-runtime-async-task-builders.html) on .NET 11, set `<LangVersion>preview</LangVersion>`.
- The `return!` is in tail position. For example, put `return!` at the end of the function or in the final branch of an `if` or a `match`. The builder awaits the callee in the body of a `try`, in a `use` or `use!` scope, and in a `for` or `while` loop.
- Pass the cold `tailCallCancellableTask` function to `return!`, for example `return! countDown (n - 1)`. You can reuse the function. If you supply the token first, as in `return! work ct`, the builder gets a task and awaits it.

If the caller or callee uses `cancellableTask`, the caller awaits the callee. In a mutual recursion, use `tailCallCancellableTask` in all functions in the cycle.

## Add cleanup around a recursive loop

Use the built-in `tailCallCancellableTask` for each recursive step. Put cleanup for the whole operation in an outer `cancellableTask`. After the loop starts, `cleanup` runs once on success, failure, or cancellation.

```fsharp
let runCountDown n (cleanup: unit -> unit) =
    cancellableTask {
        try
            return! countDown n
        finally
            cleanup ()
    }
```

Some F# 10 compilers, including the one in SDK `10.0.115`, [select `ReturnFromFinal` inside `use`, `use!`, and `for`](https://github.com/dotnet/fsharp/pull/19403). The state-machine builder still awaits the callee. This lets the step dispose the resource or continue the loop.

If you need cleanup after each step, use a `while` loop with `try/finally` inside the loop.

A subclass of `TailCallCancellableTaskBuilder` or `RuntimeTailCallCancellableTaskBuilder` awaits each callee. A custom `Run` can have cleanup that must run after the callee finishes. A hand-over would skip that cleanup. Deep recursion in a subclass can exhaust the stack, even if the subclass inherits `Run`.

## The depth limit

A step that hands over its task does not await the callee. If the first state-machine caller has already suspended, it awaits the result of the chain. This lets the runtime release the saved local variables of that caller.

To keep complete stack traces for short chains, a tail `return!` awaits its callee for the first 64 tail calls in a row. From the 65th tail call, the chain hands over. An exception trace can also show the caller that awaits the result of the chain. A short chain, such as `handle` that calls `return! save x`, has the same trace as before.

The builder also hands over before the limit when `RuntimeHelpers.TryEnsureSufficientExecutionStack()` returns false. This check protects a thread with a small stack.

### Change the depth limit

The library reads the limit one time, when it first uses it. It uses the first value that it finds:

1. The `AppContext` setting `IcedTasks.CancellableTask.TailCallBindDepth`.
2. The environment variable `IcedTasks__CancellableTask__TailCallBindDepth`.
3. The default, 64.

The value must be an integer of 0 or more. Set it to 0 to hand over at the first eligible tail call. An invalid value selects 64. If the `AppContext` value is invalid, the library does not read the environment variable.

A larger limit can keep more waiting tasks alive. If each step suspends, the stack can have space for the next call while the chain keeps one waiting task per step up to the limit.

To set the `AppContext` setting in your project file:

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="IcedTasks.CancellableTask.TailCallBindDepth" Value="200" />
</ItemGroup>
```

To set the environment variable in a shell:

```sh
export IcedTasks__CancellableTask__TailCallBindDepth=200
```

A large limit keeps full stack traces for debugging. The stack check still makes the chain hand over before the stack overflows.

## How a tail call works

The state-machine `tailCallCancellableTask`:

1. `Source` keeps the callee in the struct `CancellableTaskSource<'T>`, so that `ReturnFromFinal` can find out if the callee is a `tailCallCancellableTask`.
2. At hand-over, the first step shares its task with the chain if it ran synchronously. If it suspended, it awaits a separate promise with `ConfigureAwait(false)`. Its task can finish on a different thread after the last step returns.
3. Each later step passes the same promise to the next step. A step that suspends completes its private task when it hands over or finishes. This lets the debugger remove the task from its list of active tasks.
4. A loop on each thread starts the next step. A step that did not suspend makes its tail call inside the call of that loop. It records the callee and returns, and the loop starts the callee when the call returns. A step that suspended starts a new loop at its tail call, so its callee starts on the thread and the `TaskScheduler` where the step resumed. When the stack is low, a step that resumed inside the call of the loop records the callee and returns, as a step that did not suspend.
5. At each hand-over, the loop captures the flow state of the step: its `ExecutionContext` (also when the step suppressed its flow), the flow suppression, and its `SynchronizationContext`. It applies this state before it starts the next step, so `AsyncLocal` values and the `SynchronizationContext` flow as in a normal call.
6. The last step sets the result or the exception on the promise. A cancellation keeps the original `OperationCanceledException`.

The runtime-async `tailCallCancellableTask` in `IcedTasks.Polyfill.RuntimeTask` (`net11.0`) cannot give its task to another step, because the runtime owns that task. Its `Run` method reads the callee that `ReturnFromFinal` stores for the current thread. Below the depth limit, `Run` awaits the callee. At the limit, a driver loop runs the remaining steps:

1. A step that did not suspend makes its tail call inside its `Body` call from the loop. It gives the callee back to the loop. The loop applies the flow state of the step and starts the callee when the call returns.
2. The driver checks the chain, the step number, and the location of the step number in the stack frame. A step can resume on the same thread before the original call returns. The resumed step has a different frame. With enough stack space, it starts the callee immediately on the thread and scheduler where it resumed.
3. With little stack space, the driver looks for the loop that started this step on the current thread. If the driver finds that loop, it gives the callee back to the loop.
4. If no loop matches, a thread pool worker starts the callee with the cancellation token and flow state of the step. For example, two threads can alternate callbacks before each awaiter finishes registration. An older step on the current thread cannot take the call. This can change the thread and the task scheduler. The worker sets `SynchronizationContext.Current` to the context of the step. This does not put the worker on the UI thread. If the callee needs the UI thread, post the work to that thread first.
5. Only the last step supplies the result or exception for the chain. If the thread pool rejects the work, the driver faults the chain.

The driver checks the frame at the tail call. This check includes inline helpers that call `AsyncHelpers.Await` directly. A separate task can suspend without changing the decision.

The check depends on how the runtime stores the local variable. If an inline continuation uses the original location, the callee can start after the callback returns. If the location changes without a suspension, the driver can start nested loops until the stack guard applies.

## AsyncLocal callbacks

When a synchronous step returns to the loop, the runtime restores the previous execution context. This can cause an `AsyncLocal` change callback to run before the callee starts. The callee gets the correct `AsyncLocal` value, but it can see changes that the callback made to other data.

Before the loop restores the execution context, it sets the synchronization context of the step. A callback that runs during this restore sees the flow suppression of the step. If the step suppressed flow, a task that the callback starts with `Task.Run` does not inherit the step's `AsyncLocal` values.

When flow is suppressed, `ExecutionContext.Capture()` returns `null`. For this case, the loop uses the internal .NET method `ExecutionContext.CaptureForRestore`. If the runtime or a trimmed application does not supply this method, a hand-over with suppressed flow fails with `PlatformNotSupportedException`.

If the callee must start before that callback, replace `return! next` with these two lines.

```fsharp
let! result = next
return result
```

This call keeps the caller alive until the callee completes. If you use this pattern at each step of a deep recursive loop, the stack or heap can grow with the depth.

## Limits

- A callee that the builder cannot recognize is awaited as before. For example, `return! countDown n` passes the function that the builder created. If you define `let f n ct = countDown n ct`, then `return! f n` passes a wrapper. The builder awaits that wrapper. The same limit applies to `CancellableTask.map`.
- A `Task` or a `ValueTask` does not contain a tail-call step. The builder awaits it.
- A step that resumes inline inside the code that made it suspend, for example at an awaiter that calls the continuation in `UnsafeOnCompleted`, starts one nested loop. A tail loop of such steps uses more stack at each step, until the stack is low. With little stack space, a step can give its callee back to its active loop. It can do this even when another chain on the same thread resumed the step. Its callee then starts after the code that resumed the step returns. The callee can then see the scheduler of the loop. Do not block that code on the chain result. The loop cannot start the callee until the code returns. In runtime async, a thread pool worker takes the call if no loop on this thread owns the step. Await the chain. If all workers block on the result, the queued callee cannot start.
- The other builders, such as `cancellableTask`, `cancellableValueTask`, `backgroundCancellableTask`, and `coldTask`, do not have tail calls.
- Only the computation expression should call `ReturnFromFinal`. A direct call can leave a callee on the thread. A new body clears it at entry. A body that resumes on that thread can take the wrong callee.
- The `[<TailCall>]` attribute (warning FS3569) cannot check these builders. It reports a warning on each `return!` of an inline builder, also on a correct tail call.

## Check a recursive cycle

The optional [IcedTasks analyzer](https://github.com/TheAngryByrd/IcedTasks/tree/master/analyzers) reports `ICED001` when it cannot verify a recursive call in a `tailCallCancellableTask` expression. It checks the builder methods that F# selected. It can find pending work after a call and a change of builder in a mutually recursive cycle.

The analyzer checks one file at a time. Calls through function values or other assemblies can hide a cycle. Test deep recursion in a separate process.

## Cost

Use a `while` loop when you can express the same work in either form. A tail call limits stack use, but each step can still allocate memory.

The state-machine version of `tailCallCancellableTask` stores the current step, the promise for the chain, and the depth in `TailCallMethodBuilder`. The runtime-async version creates a callable and checks the thread state. Both versions pay this cost even if the body has no tail calls.

The ordinary builders use their original state and entry points. The [benchmarks](https://github.com/TheAngryByrd/IcedTasks/tree/master/benchmarks/FSharpBenchmarks) compare a `while` loop in `cancellableTask` with recursion in `tailCallCancellableTask`.
