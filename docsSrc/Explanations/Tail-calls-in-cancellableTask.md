---
title: Tail calls in cancellableTask
category: Explanations
categoryindex: 3
index: 8
---

# Tail calls in cancellableTask

F# developers often write a loop as a recursive function:

```fsharp
let rec countDown (n: int) : CancellableTask<int> =
    cancellableTask {
        if n = 0 then
            return 0
        else
            return! countDown (n - 1)
    }
```

Without tail calls, each `return!` awaits the next call. Each level then stays alive until the level below it completes:

- If the calls complete synchronously, each level adds frames to the stack. A deep loop can cause a `StackOverflowException`, and the process stops.
- If the calls wait, each level keeps a task on the heap until the loop ends.

In the `net10.0` and later builds of IcedTasks, `cancellableTask` makes a tail `return!` of another `cancellableTask` a tail call. The stack and the heap of a tail loop then stay the same size at any depth, with the exceptions in [Limits](#limits).

## Requirements

A tail call occurs only when all of these conditions are true:

- The project loads the `net10.0` or later build of IcedTasks.
- The project compiles with F# 10 or later (`LangVersion` 10.0 or later). The builder members are inline, so the language version of your project decides.
- The `return!` is in tail position. F# 10 calls the builder method `ReturnFromFinal` for a `return!` in tail position, for example the last expression or a branch of an `if` or a `match`. A `return!` in the body of a `try`, or inside `use`, `for`, or `while`, is not in tail position.
- The callee is a `cancellableTask` value that has not started, for example `countDown (n - 1)`.

In other cases, `return!` awaits the callee, as in earlier versions.

## Migrate a derived builder

This breaking change affects builders that inherit `CancellableTaskBuilder` or `RuntimeCancellableTaskBuilder` and define a custom `ReturnFrom`.
The built-in `cancellableTask` needs no change. Existing binaries continue to work.

For a tail `return!`, F# 10 and later call the inherited `ReturnFromFinal` unless the derived builder supplies a matching overload.
This can bypass your custom `ReturnFrom` and change the result without a warning.
If no overload accepts the value from `Source`, compilation can fail with `FS0041`.

Check the type that `Source` returns for each custom `ReturnFrom` overload.

### If the source type stays the same

Add a matching `ReturnFromFinal` member that calls your custom `ReturnFrom`.
For example, if `Source` returns `TaskAwaiter<int>`, add this member to the derived builder.

```fsharp
member inline this.ReturnFromFinal(x: System.Runtime.CompilerServices.TaskAwaiter<int>) =
    this.ReturnFrom(x)
```

### If the builder inherits Source for a cancellable task

On .NET 10 and later, the inherited `Source` for `CancellableTask<'T>` returns a struct in all F# language versions.
This change can also bypass your custom `ReturnFrom` when `return!` is inside `try/finally`.
Add both members below to the derived builder. Replace `int` with the result type of your computation.

For a state-machine builder with a custom `ReturnFrom` that takes `CancellationToken -> TaskAwaiter<int>`, use `SourceAwaiter`.

```fsharp
member inline this.ReturnFrom(x: CancellableTaskSource<int>) =
    this.ReturnFrom(this.SourceAwaiter(x.CancellableTask))

member inline this.ReturnFromFinal(x: CancellableTaskSource<int>) =
    this.ReturnFrom(x)
```

For a runtime-async builder with a custom `ReturnFrom` that takes `WithToken<TaskAwaiter<int>>`, use `SourceWithToken`.

```fsharp
member inline this.ReturnFrom(x: RuntimeCancellableTaskSource<int>) =
    this.ReturnFrom(this.SourceWithToken(x.CancellableTask))

member inline this.ReturnFromFinal(x: RuntimeCancellableTaskSource<int>) =
    this.ReturnFrom(x)
```

After either migration, recompile the consumer. Check the result of a tail `return!` and a `return!` inside `try/finally`.

## Migrate direct calls to Source

On `net10.0` and later, a direct F# call to `cancellableTask.Source(f)` for a `CancellableTask<'T>` returns a struct. If your code needs the previous return type, change the call before you compile it again.

- For the state-machine builder, use `cancellableTask.SourceAwaiter(f)`.
- For the runtime-async builder, use `cancellableTask.SourceWithToken(f)`.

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

The state-machine `cancellableTask`:

1. `Source` keeps the callee in the struct `CancellableTaskSource<'T>`, so that `ReturnFromFinal` can find out if the callee is a `cancellableTask`.
2. At hand-over, the first step shares its task with the chain if it ran synchronously. If it suspended, it awaits a separate promise with `ConfigureAwait(false)`. Its task can finish on a different thread after the last step returns.
3. Each later step passes the same promise to the next step. A step that suspends completes its private task when it hands over or finishes. This lets the debugger remove the task from its list of active tasks.
4. A loop on each thread starts the next step. A step that did not suspend makes its tail call inside the call of that loop. It records the callee and returns, and the loop starts the callee when the call returns. A step that suspended starts a new loop at its tail call, so its callee starts on the thread and the `TaskScheduler` where the step resumed. When the stack is low, a step that resumed inside the call of the loop records the callee and returns, as a step that did not suspend.
5. At each hand-over, the loop captures the flow state of the step: its `ExecutionContext` (also when the step suppressed its flow), the flow suppression, and its `SynchronizationContext`. It applies this state before it starts the next step, so `AsyncLocal` values and the `SynchronizationContext` flow as in a normal call.
6. The last step sets the result or the exception on the promise. A cancellation keeps the original `OperationCanceledException`.

The runtime-async `cancellableTask` in `IcedTasks.Polyfill.RuntimeTask` (`net11.0`) cannot give its task to another step, because the runtime owns that task. Its `Run` method reads the callee that `ReturnFromFinal` stores for the current thread. Below the depth limit, `Run` awaits the callee. At the limit, a driver loop runs the remaining steps:

1. A step that did not suspend makes its tail call inside its `Body` call from the loop. It gives the callee back to the loop. The loop applies the flow state of the step and starts the callee when the call returns.
2. The driver checks the chain, the step number, and the location of the step number in the stack frame. A step can resume on the same thread before the original call returns. The resumed step has a different frame. It starts the callee immediately on the thread and scheduler where it resumed. If the stack is low, the original loop can take the call instead.
3. Only the last step supplies the result or exception for the chain.

The driver checks the frame at the tail call. This check includes inline helpers that call `AsyncHelpers.Await` directly. A separate task can suspend without changing the decision.

The check depends on how the runtime stores the local variable. If an inline continuation uses the original location, the callee can start after the callback returns. If the location changes without a suspension, the driver can start nested loops until the stack guard applies.

## AsyncLocal callbacks

When a synchronous step returns to the loop, the runtime restores the previous execution context. This can cause an `AsyncLocal` change callback to run before the callee starts. The callee gets the correct `AsyncLocal` value, but it can see changes that the callback made to other data.

If the callee must start before that callback, replace `return! next` with these two lines.

```fsharp
let! result = next
return result
```

This call keeps the caller alive until the callee completes. If you use this pattern at each step of a deep recursive loop, the stack or heap can grow with the depth.

## Limits

- A builder that inherits `RuntimeCancellableTaskBuilder` awaits its callee. Its `Run` method can use a different implementation. Use the built-in runtime-async `cancellableTask` for deep tail recursion.
- A callee that the builder cannot recognize is awaited as before. Examples are a curried call such as `return! f n ct`, and a callee inside a wrapper such as `CancellableTask.map`. Write `return! f n` to make a tail call.
- A `Task` or a `ValueTask` has already started when the builder gets it, so a `return!` of a `Task` awaits it.
- A step that resumes inline inside the code that made it suspend, for example at an awaiter that calls the continuation in `UnsafeOnCompleted`, starts one nested loop. A tail loop of such steps uses more stack at each step, until the stack is low. After that, each step gives its callee back to the loop, and the stack stops growing. Its callee then starts after the code that resumed the step returns.
- The other builders, such as `cancellableValueTask`, `backgroundCancellableTask`, and `coldTask`, do not have tail calls.
- Only the computation expression should call `ReturnFromFinal`. A direct call can leave a callee on the thread. A new body clears it at entry. A body that resumes on that thread can take the wrong callee.
- The `[<TailCall>]` attribute (warning FS3569) cannot check these builders. It reports a warning on each `return!` of an inline builder, also on a correct tail call.

## Cost

Use a `while` loop when you can express the same work in either form. A tail call limits stack use, but each step can still allocate memory.

In a .NET 11 Release benchmark on 16 December 2026, both loops computed the sum of 128 integers without suspension.
The state-machine `while` loop allocated 216 B per sum. Tail recursion allocated 19,128 B.
With runtime async, the `while` loop allocated 128 B and tail recursion allocated 13,120 B.
These figures measure total allocation. They do not show how much memory stays in use at one time.
See the [benchmarks for both builders](https://github.com/TheAngryByrd/IcedTasks/pull/90) for the workload and comparison with earlier code.

The state machine data of the cancellable builders has three new fields. In the `net10.0` build, a start that suspends allocates about 16 B more in `cancellableTask` and `backgroundCancellableTask`, and about 24 B more in `cancellableValueTask`. These numbers come from one measurement of a start with one suspended `let!` on 2026-11-30.

The runtime-async `cancellableTask` allocates a driver when the chain passes the depth limit. The driver adds a continuation for each step that still waits when its `Body` call returns.

In a separate .NET 11 Release benchmark on 16 December 2026, each invocation created and ran the outer runtime-async computation.
It used `return!` with a stored, synchronous `cancellableTask<int>` that returned 42.
The complete invocation allocated 200 B on this branch and 176 B on `master` at `090b846`.
