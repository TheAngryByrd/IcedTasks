---
title: Check async code with analyzers
category: How To Guides
categoryindex: 2
index: 14
---

# How to check async code with analyzers

The `IcedTasks.Analyzers` package contains rules for defects that the F# compiler does not report. To install the package and run the rules, see [Check tail calls with an analyzer](Check-tail-calls-with-an-analyzer.html).

| Rule | Level | Finds |
|---|---|---|
| [`ICED001`](Check-tail-calls-with-an-analyzer.html) | Warning | A recursive call that `tailCallCancellableTask` possibly cannot hand over |
| [`ICED002`](#ICED002-a-ValueTask-is-consumed-more-than-one-time) | Warning | A `ValueTask` that the code can consume more than one time |
| [`ICED003`](#ICED003-a-token-does-not-reach-an-Async) | Info | An `Async` that does not receive the cancellation token in scope |
| [`ICED004`](#ICED004-the-code-ignores-a-cold-task) | Warning | A cold task that the code ignores and does not start |
| [`ICED005`](#ICED005-a-call-blocks-a-thread) | Warning | A blocking call in a computation expression |

To make the command fail for a rule, add its code to the `--treat-as-error` option, for example `--treat-as-error ICED001 ICED002 ICED004 ICED005`.

If the code is correct, put a comment on the line before the diagnostic:

```fsharp
// fsharpanalyzer: ignore-line-next ICED002
```

Each rule checks one file at a time. The rules skip a function that the F# compiler service cannot convert, for example a function with `use pointer = fixed data`.

## ICED002: a ValueTask is consumed more than one time

Code can consume a `ValueTask` only one time. A pooled source can reuse its storage after the first read. The second read can then throw an exception or return the result of a different operation.

This function causes `ICED002`:

```fsharp
let twice (source: unit -> ValueTask<int>) =
    task {
        let pending = source ()
        let! a = pending
        let! b = pending
        return a + b
    }
```

Convert the value one time. You can await a `Task` more than one time.

```fsharp
let twice (source: unit -> ValueTask<int>) =
    task {
        let pending = (source ()).AsTask()
        let! a = pending
        let! b = pending
        return a + b
    }
```

These operations consume the value: `let!`, `do!`, `return!`, `and!`, `.Result`, `.AsTask()`, `.GetAwaiter()`, and `.Preserve()`. `.ConfigureAwait()` does not consume the value until the code awaits its result. You can consume the result of `.Preserve()` more than one time.

The rule also reports a consumption in a loop if the value comes from outside the loop. A function that you pass to a `List`, `Seq`, `Array`, `Map`, or `Set` function counts as a loop. The rule accepts one consumption in each branch of an `if` or a `match`.

### Limits

- The rule checks one function at a time. It does not follow a value through a second name, a field, a collection, or another function. A constructor parameter that a member uses is a field.
- The rule does not know if a local function runs, or if a cold computation runs that the code does not bind directly. It does not count a consumption there against the code after it.
- The rule does not know how many times a loop runs. It also reports a loop that always stops after the first consumption.
- The rule does not check a `mutable` value for repeated consumption by a loop.
- The rule does not compare conditions. It reports a consumption in `if flag` and another in a later `if not flag`.
- The rule knows that `raise`, `reraise`, `failwith`, `invalidArg`, `invalidOp`, and `nullArg` do not return. It does not know this about other functions, such as `failwithf`, or about a computation that throws, such as `do! task { failwith "closed" }`.
- The rule can miss a repeated consumption if a `finally` block consumes a `mutable` value and then replaces it, and the `try` block returns the initial value.

## ICED003: a token does not reach an Async

`task`, `backgroundTask`, `valueTask`, `coldTask`, and their pooling and unit variants do not have a cancellation token. An `Async` that they bind runs with `Async.DefaultCancellationToken`. A cancellation of your token does not stop it.

This function causes `ICED003`:

```fsharp
let load (work: Async<int>) (ct: CancellationToken) =
    task {
        let! value = work
        return value
    }
```

Use `cancellableTask`, which gives its token to the `Async`:

```fsharp
let load (work: Async<int>) : CancellableTask<int> =
    cancellableTask {
        let! value = work
        return value
    }
```

If the function must return a `Task`, start the `Async` with the token:

```fsharp
let load (work: Async<int>) (ct: CancellationToken) =
    task {
        let! value = Async.StartAsTask(work, cancellationToken = ct)
        return value
    }
```

The level is `Info`, because some code ignores the token intentionally. For example, cleanup work must often run after a cancellation.

### Limits

- The rule reports only an `Async`. It does not report a .NET method that has an overload with a token.
- The rule needs a `CancellationToken` parameter of the function, or of a function around it. It ignores a token in a field or in a local value.
- If a function has a tuple parameter such as `(pair: int * CancellationToken)`, the rule always finds the token. In a local function or a lambda, it finds the token only if the code takes the tuple apart.
- The rule does not know how the code made the `Async`. It also reports an `Async` that already uses the token, for example `Async.AwaitTask (load ct)`.

## ICED004: the code ignores a cold task

An `Async`, a `ColdTask`, a `CancellableTask`, or a `CancellableValueTask` does no work until code starts it. The compiler gives no message if you ignore one.

If you use `Ionide.Analyzers`, its rule `IONIDE-003` also reports some of these cases.

This function causes `ICED004`:

```fsharp
let handle item =
    task {
        save item |> ignore
        return ()
    }
```

If `save` returns a `CancellableTask`, bind it in a `cancellableTask` expression:

```fsharp
let handle item =
    cancellableTask {
        do! save item
        return ()
    }
```

To start the work and not wait for it, give it a token: `save item ct |> ignore`. The rule accepts this code, because the work starts. An exception in this work has no observer, so handle exceptions in the work itself.

The rule reports a direct use of `ignore`, `let _ =`, and an expression statement. It does not know if other code starts the same value. It compares function types and not type names. A function of type `unit -> Task` is thus a `ColdTask`, and a function of type `CancellationToken -> Task` is a `CancellableTask`.

## ICED005: a call blocks a thread

A blocking call holds a thread until other work completes. It can use all threads of the thread pool. It can also cause a deadlock if the other work must continue on the blocked `SynchronizationContext`.

This function causes `ICED005`:

```fsharp
let total (first: Task<int>) =
    cancellableTask {
        let value = first.Result
        return value + 1
    }
```

Await the task:

```fsharp
let total (first: Task<int>) =
    cancellableTask {
        let! value = first
        return value + 1
    }
```

The rule reports these calls in a computation expression that makes a `Task`, a `ValueTask`, an `Async`, or a cold task:

- `.Result` of a `Task` or a `ValueTask`
- `.Wait()`, `Task.WaitAll`, and `Task.WaitAny`
- `.GetAwaiter().GetResult()`
- `Async.RunSynchronously`

A function in the computation expression counts as part of it, also if the function runs later.

The rule does not report a call on a value that is complete:

- in a branch of an `if` that checks `IsCompleted`, `IsCompletedSuccessfully`, `IsFaulted`, or `IsCanceled` of the same value
- in the code that follows `let!` or `do!` on the value, also with `ConfigureAwait` or `Async.AwaitTask`. These wrappers have no effect on the other cases in this list.
- in the code that follows `Task.WhenAll`, for each value that you list as an argument
- on the result of `Task.WhenAny`
- in a branch of an `if` that compares the value with a complete task, for example `obj.ReferenceEquals(winner, work)` after `let! winner = Task.WhenAny(work, timeout)`
- on the parameter of a `ContinueWith` function

The rule also accepts `Wait 0`, because this call does not wait.

### Limits

- The rule does not report a blocking call outside a computation expression.
- The rule does not follow a value through a field or a collection. After `let! _ = Task.WhenAll items`, it reports `.Result` of an element of `items`.
- An `if` or a `try` around an await ends its effect. The rule reports `.Result` after `if not work.IsCompleted then do! work`.
- The rule does not read a check in a `match`, in a `while` condition, or of the `Status` property.
- A comparison with the other task has no effect. After `let! winner = Task.WhenAny(work, timeout)`, the rule reports `work.Result` in the `else` branch of `if obj.ReferenceEquals(winner, timeout)`. Compare `winner` with `work`.
- A `mutable` value never counts as complete after an await or a check, because an assignment can replace it.
- The rule reports `Task.WaitAll` and `Task.WaitAny` also if all tasks are complete, and it reports `Wait TimeSpan.Zero`.