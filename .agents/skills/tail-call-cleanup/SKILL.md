---
name: tail-call-cleanup
description: Check task ownership and cleanup when changing the state-machine tailCallCancellableTask hand-over or completion paths.
---

# Tail-call cleanup

Use this check for `TailCallCancellableTaskBuilder.ReturnFromFinal`, `Run`, and `RunDynamic` in `src/IcedTasks/CancellableTask.fs`. Read the [hand-over rules](../../../lode/builders/tail-calls.md) first.

Last checked code commit: `4893cd9766e290c7b0e249c0db9deb3890917d9f`.

## What to check

A completed caller must release its saved state. Only the last step can supply the result. A private task that stays pending can keep an entry in the debugger for each suspended step.

- `FirstCall` chooses the promise. If the caller suspended, `LeaveCaller` and `ResumeCaller` represent its await, including a result that is already available.
- `AwaitCallee` and `RunCleanup` represent a subclass with a `TryFinally` wrapper or a built-in step with one or two open scopes. `EnterScope` counts the scopes. `ExitScope` leaves one scope before disposal. Each disposal can suspend independently. `ResumeDisposal` must keep the count when disposal resumes. `ScopeBalance` compares the counter with the number of remaining scopes and checks eligibility after cleanup. The set `suspended` records prior suspension. A pending callee also causes its derived caller to suspend. The callee must finish before cleanup. The caller must not get the result until cleanup finishes. The model tracks the chain promise. It does not model separate observers of the callee task.
- `HandOver` and `LeaveMiddle` represent a built-in driven step in `ReturnFromFinal`. Its callee can finish before or after the call returns.
- `FinishPrivate` and `Publish` represent both exits from `MoveNext` in each builder path. `tracked` contains only private tasks that the debugger can still see.

## Run

Use TLC 2.19 from TLA+ tools 1.7.4. Set `TLA_JAR` to the absolute path of `tla2tools.jar`. From this folder run the following in PowerShell.

```powershell
$run = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
Copy-Item Cleanup.tla,Cleanup.cfg $run
Push-Location $run
try {
    java -cp $env:TLA_JAR tlc2.TLC -workers 1 -config Cleanup.cfg Cleanup.tla
} finally {
    Pop-Location
}
```

Expect 2700 distinct states and no errors. In the temporary config replace `"none"` with one value at a time. Use `/statechart` to read each result.

| Break | Expected violation | Cause |
| --- | --- | --- |
| `await`, `dispose` | `PrivateReleased` | A step first suspends on its callee or during disposal and does not complete its private task. |
| `leak`, `double`, `resume` | `ScopeBalance` | An exit skips a decrement, decrements twice, or decrements again after suspension. |
| `scope` | `CleanupBeforeResult` | A built-in step hands over while it still has a resource or an enumerator. |
| `derived` | `CleanupBeforeResult` | A derived step hands over and skips its cleanup. |
| `share` | `CallerReleased` | A suspended caller leaves before the last step completes its task. |
| `middle` | `PrivateReleased` | The middle step hands over without completing its private task. |
| `last`, `failure` | `PrivateReleased` | The final step skips cleanup on all exits or on an exceptional exit. |
| `early` | `OnlyLast` | The middle step publishes a placeholder. |
| `premature` | `OnlyLast` | The middle step publishes the correct outcome before the last step finishes. |

## A resumed step under a second chain

For changes to `CancellableTaskTailCall.Call`, repeat the command with `Parent.tla` and `Parent.cfg`. The state-machine loop matches the task of the promise. Each loop has its own promise, token and flow value. With enough stack space, the resumed step starts its callee. With little stack space, it gives the pending work to the matching parent. The other chain keeps its own work.

Expect 24 distinct states. Set `Break` to `"parent"`, `"token"` and `"flow"` in turn. Each change must violate `CorrectOwner`. The model walks one to three intervening loops. The `parent` change stops the search after one parent. Run the foreign chain probe for the stack check.

## Scope

The model starts at hand-over. It checks three steps, all eight suspension patterns, and success, failure, and cancellation. A step that fails before hand-over is the last step. The model checks its terminal exit separately from the middle step that hands over. It abstracts a suspension as a pending task and a completed `MoveNext` as the point when the runtime clears saved state. It does not check scheduling, GC, debugger internals, compiler lowering, or the [runtime-async driver](../runtime-tail-calls/SKILL.md).

Run the [consumer tests](../verify/SKILL.md) on both runtimes. Reproduce a violation with the suspended step tests before changing the implementation. If the contract changes, update the model and its broken variants. Record the code commit after comparing the three functions with the model.
