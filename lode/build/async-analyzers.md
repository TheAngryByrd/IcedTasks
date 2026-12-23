# Async code analyzers

The `IcedTasks.Analyzers` package has four rules for async code, in addition to the [tail-call rule](formatting-and-analyzers.md#tail-calls-in-consumer-code). Each rule reads the typed tree of one file.

| Rule | File in `src/IcedTasks.Analyzers` | Level | Finds |
|---|---|---|---|
| `ICED002` | `ValueTasks.fs` | Warning | A `ValueTask` that one execution path can consume more than one time |
| `ICED003` | `CancellationTokens.fs` | Info | An `Async` that a builder without a token binds, with a `CancellationToken` parameter in scope |
| `ICED004` | `ColdTasks.fs` | Warning | A cold value that `ignore` or `let _ =` discards |
| `ICED005` | `BlockingCalls.fs` | Warning | A blocking call in a computation expression that makes a task-like value |

`TypedTree.fs` has the shared parts: the list of bodies, the type checks, and the `BuilderCall` and `PipeRight` patterns. FSharp.Compiler.Service converts an expression when code reads it, and the conversion throws for `use pointer = fixed data`. `bodies` thus reads each body completely first and skips a body that throws. `TailCalls.fs` uses the same check.

## Typed-tree shapes

- A computation expression is `Application(Lambda(builder@, body), [ builder ])`. A call on the value `builder@` is thus a call that the compiler makes for the expression.
- The builders of FSharp.Core pass the operand to `Bind` or `ReturnFrom`. The IcedTasks builders pass it to `Source` first. The runtime-async builders do the same.
- An extension member has a compiled name with a prefix, such as `TaskBuilderBase.Bind`.
- The range of a `Bind` call is the code after the bind. Report the range of the operand.
- `value |> ignore` becomes a lambda with a parameter that the compiler generates. The rule reports the range of `ignore`.
- `operand |> callee` becomes `op_PipeRight operand (fun parameter -> callee parameter)`. Use `PipeRight`, and check that the call receives the parameter.
- `items |> List.map f` becomes `let mapping = f in fun list -> List.map mapping list`. The compiler generates the name `mapping`.
- `left && right` becomes `if left then right else false`, and `left || right` becomes `if left then true else right`.
- `while!` puts its operand in the tree two times. `inspectBodies` keeps one diagnostic for each range.
- `let _ = value` becomes `Sequential` in a function and `InitAction` at the top level.

```fsharp
let twice (pending: ValueTask<int>) =
    task {
        let! a = pending
        let! b = pending // ICED002: pending
        return a + b
    }
```

## ICED002 walk

```mermaid
flowchart TD
    Visit[Visit an expression] --> Consume{Does it consume a ValueTask?}
    Consume -->|No| Children[Visit the children in execution order]
    Consume -->|Yes| Before{Consumed on this path, or bound outside this loop?}
    Before -->|Yes| Report[ICED002]
    Before -->|No| Mark[Mark as consumed]
    Mark --> Children
    Children --> Branch{Branches?}
    Branch -->|Yes| Join[Run each branch from its start, then join the results of the branches only]
```

- The walk uses an explicit stack, so a long function does not exhaust the stack.
- A lambda, a delegate, a member of an object expression, and a cold computation can run later or never. The `Isolate` step gives them the state at that point, and then restores it. A cold computation that a bind consumes directly runs there, so its consumptions count.
- The lambdas of a builder call run in order, so their consumptions count. The arguments of `While` and the body of `For` count as loops.
- The function argument of a `List`, `Seq`, `Array`, `Map`, or `Set` function counts as a loop.
- Each target of a `match` starts from the states at its own exits of the decision, so a guard affects only the targets after it.
- The state has the consumed values and the values from `Preserve()`, which permit more than one consumption. An assignment to a `mutable` value replaces both facts. The loop check ignores `mutable` values.
- `savedStates` holds the state of each open construct. `MergeSaved` joins the current state into it, and `RestoreSaved` continues from it. Branches, loops, and handlers all use these two steps, because a branch, a loop body, and a handler can be skipped.
- An exception can occur at each point of a `try` body. `ReachedConsumed` and `ReachedPreserved` combine the states at all points, and a handler or a finalizer starts from them. The walk visits a finalizer one time if the exit of the body has the same state. If not, it visits the finalizer for each of the two states.
- A call such as `raise` makes the state unreachable, and `join` ignores an unreachable state. The walk skips each expression in an unreachable state. A computation puts the exception in its task, so `LeaveComputation` continues from the reached states.
- An assignment such as `value <- if flag then other else value` can keep the old value. `State.Source` thus holds the facts about the assigned value on each path. The expressions that give the value set it, `join` combines it, and `Bind` copies it to the symbol after the branches join. `RestoreSource` keeps it through a finalizer.
- The compiler copies a struct receiver, for example in `(if flag then first else second).Result`. `consumesCopy` counts a consumption of the copy as a consumption of the initial value.
- `ConfigureAwait` passes the consumption through: only an await or `GetAwaiter` of its result consumes the value.
- A function that `Return` or `Yield` receives is a result and not a continuation, so the walk isolates it.

## Decisions for the other rules

- `ICED003` uses only parameters: of a function, a lambda, a member, or a member of an object expression. The parameter of a builder continuation is a local value.
- `ICED003` uses a list of builder base types that have no token. A builder that is not in the list gets no message. Add a new builder base without a token to `buildersWithoutToken`.
- `ICED004` compares function types and not the names of the abbreviations, because type inference does not always keep an abbreviation. `unit -> Task` is a `ColdTask`, and `CancellationToken -> Task` is a `CancellableTask`.
- `IONIDE-003` of `Ionide.Analyzers` reports each ignored function, so it also reports some `ICED004` cases. It does not report an `Async` or `let _ =`.
- `ICED005` selects a computation expression by its result type, so it also covers builders of other libraries. A value counts as complete only in a branch that checks it and in the continuation of a bind. The rule does not join paths. This keeps the rule simple, and the guide lists the limits. The rule is in this package because it needs the cold task types ([issue 96](https://github.com/TheAngryByrd/IcedTasks/issues/96)).

## Tests

`TestAnalyzerPackage` compares the diagnostics with the markers in `tests/IcedTasks.Analyzers.Consumer`. A marker gives the rule and the first quoted name of the message, for example `// ICED004: Async`. Commas separate more than one marker. The test fails for an incorrect marker, and for a conditional directive other than `#if RUNTIME_ASYNC`. The function `analyzerLevel` in `build/build.fs` gives the level of each rule. All lines without a marker must give no diagnostic.

Related: [formatting and analyzers](formatting-and-analyzers.md), [FAKE targets](fake-targets.md), [practices](../practices.md).
