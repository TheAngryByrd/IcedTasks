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

In the `net10.0` and later builds of IcedTasks, `cancellableTask` makes a tail `return!` of another `cancellableTask` a tail call. The stack and the heap of a tail loop then stay the same size at any depth.

## Requirements

A tail call occurs only when all of these conditions are true:

- The project loads the `net10.0` or later build of IcedTasks.
- The project compiles with F# 10 or later (`LangVersion` 10.0 or later). The builder members are inline, so the language version of your project decides.
- The `return!` is in tail position. F# 10 calls the builder method `ReturnFromFinal` for a `return!` in tail position, for example the last expression or a branch of an `if` or a `match`. A `return!` in the body of a `try`, or inside `use`, `for`, or `while`, is not in tail position.
- The callee is a `cancellableTask` value that has not started, for example `countDown (n - 1)`.

In other cases, `return!` awaits the callee, as in earlier versions.

## The depth limit

A tail call that hands over its task does not await the callee. An async stack trace shows only the methods that await, so a step that hands over adds no line to the trace.

To keep complete stack traces for short chains, a tail `return!` awaits its callee for the first 64 tail calls in a row. From the 65th tail call, the chain hands over. An exception trace then shows the step that throws and the first 64 callers. A short chain, such as `handle` that calls `return! save x`, has the same trace as before.

The builder also hands over before the limit when `RuntimeHelpers.TryEnsureSufficientExecutionStack()` returns false. This check protects a thread with a small stack.

### Change the depth limit

The library reads the limit one time, when it first uses it. It uses the first value that it finds:

1. The `AppContext` setting `IcedTasks.CancellableTask.TailCallBindDepth`.
2. The environment variable `IcedTasks__CancellableTask__TailCallBindDepth`.
3. The default, 64.

The value must be an integer of 0 or more. The library ignores an incorrect value and uses 64.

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
2. At the hand-over, the first step makes its task and copies its method builder. This copy is the promise of the chain.
3. The step starts the callee with the promise. The callee completes the promise, not its own task.
4. A loop on each thread starts the next step. A step that makes a tail call in the same chain inside the call of that loop, on the `TaskScheduler` of that loop, records the callee and returns. The loop starts the callee when the call returns. A step that makes its tail call in any other place starts a new loop, so its callee starts on the thread and the `TaskScheduler` where the step resumed.
5. At each hand-over, the loop captures the flow state of the step: its `ExecutionContext` (also when the step suppressed its flow), the flow suppression, and its `SynchronizationContext`. It applies this state before it starts the next step, so `AsyncLocal` values and the `SynchronizationContext` flow as in a normal call.
6. The last step sets the result or the exception on the promise. A cancellation keeps the original `OperationCanceledException`.

The runtime-async `cancellableTask` in `IcedTasks.Polyfill.RuntimeTask` (`net11.0`) cannot give its task to another step, because the runtime owns that task. Its `Run` method reads the callee that `ReturnFromFinal` stores for the current thread. Below the depth limit, `Run` awaits the callee. At the limit, a driver loop runs the remaining steps:

1. A step that makes its tail call inside its `Body` call from the loop, on the `TaskScheduler` of the loop, gives the callee back to the loop. The loop applies the flow state of the step and starts the callee when the call returns.
2. A step that makes its tail call in any other place, after it resumes, runs the loop itself, inside the step. The callee then starts on the thread, the `SynchronizationContext`, and the `TaskScheduler` where the step resumed, as in a direct call.
3. The loop that started the last step sets the result or the exception on the task of the chain.

## Limits

- A callee that the builder cannot recognize is awaited as before. Examples are a curried call such as `return! f n ct`, and a callee inside a wrapper such as `CancellableTask.map`. Write `return! f n` to make a tail call.
- A `Task` or a `ValueTask` has already started when the builder gets it, so a `return!` of a `Task` awaits it.
- Above the depth limit, a step can resume inline inside the call of its loop, on the same thread and `TaskScheduler`. An example is an `AsyncLocal` change callback that completes the awaited task. The callee of that step then starts when the call of the loop returns, after the code that completed the task. Below the limit, the callee starts before that code returns.
- The other builders, such as `cancellableValueTask`, `backgroundCancellableTask`, and `coldTask`, do not have tail calls.
- Only the computation expression must call `ReturnFromFinal`. A direct call of `cancellableTask.ReturnFromFinal` outside the tail position of a computation expression is not supported. In the runtime-async builder, it can change the result of the next body that ends on that thread.
- The `[<TailCall>]` attribute (warning FS3569) cannot check these builders. It reports a warning on each `return!` of an inline builder, also on a correct tail call.

## Cost

A single non-recursive `return!` of a `cancellableTask` costs about 1 to 2 ns more than in earlier versions, with no allocation. A `let! ... and! ...` of two `cancellableTask` values costs about 12 ns and 32 B more.

The state machine data of the cancellable builders has three new fields. In the `net10.0` build, a start that suspends allocates about 16 B more in `cancellableTask` and `backgroundCancellableTask`, and about 24 B more in `cancellableValueTask`. These numbers come from one measurement of a start with one suspended `let!` on 2026-11-30.

In the runtime-async `cancellableTask`, a call costs about 2 to 5 ns more, and `return!` and `let!` of a `cancellableTask` allocate nothing. A chain that passes the depth limit allocates a driver, and one continuation for each step that the loop finds incomplete when its `Body` call returns. A synchronous tail recursion of depth 100 took 3.8 to 4.5 µs, against 2.4 µs before. A tail loop of depth 100 that yields at each step took 53 to 63 µs and allocated 42.7 KB, against 47 µs and 26 KB before. These numbers come from two measurements on 2026-12-01.
