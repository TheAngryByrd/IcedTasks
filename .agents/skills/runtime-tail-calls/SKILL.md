---
name: runtime-tail-calls
description: Check loop ownership and late completion when the .NET 11 IcedTasks runtime-async tail-call driver changes.
---

# Runtime-async tail calls

Run this check when changing `RuntimeTailCallCancellableTaskBuilder.Run` in `src/IcedTasks/RuntimeCancellableTask.fs` or `InvokeStep`, `CallStep`, `EnterStep`, `HandOver`, `Queue`, `Loop`, or `Complete` in `src/IcedTasks/RuntimeTailCall.fs`. Compare those functions with the model before each run. Record the last checked code commit here after the comparison. Use the [tail-call contracts](../../../lode/builders/tail-calls.md) and the runtime tests as the specification.

Last checked code commit: `650f8c6be84cfb5d241614523033fb1f1d20dc02`.

## Run

Use TLC 2.19 from the TLA+ tools 1.7.4 release. From this directory, set `TLA_JAR` to the absolute path of `tla2tools.jar`. Use an empty temporary directory for the outputs.

```powershell
$run = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
Copy-Item Handover.tla,Handover.cfg $run
Push-Location $run
try {
    java -cp $env:TLA_JAR tlc2.TLC -workers 1 -config Handover.cfg Handover.tla
} finally {
    Pop-Location
}
```

Read the TLC trace for each failure. If available, use `/statechart` to inspect the transitions. Expect 195 distinct states and no errors for the original model. In the temporary config, replace `"none"` with each value in turn and run TLC again.

| Value | Expected violation |
| --- | --- |
| `driver`, `step`, `frame`, `stack`, `parent` | `CorrectLoop` |
| `restore`, `pending`, `flow` | `Restored` |
| `latest`, `reserve`, `ownership` | `OnlyLast` |
| `queue` | `FreshStack` |
| `workerFlow`, `exit` | `Restored` |
| `cancel` | `Cancellation` |

## Scope

- Model one tail call from step 2. A direct call starts step 3. A queued call reserves 3 and starts step 4. The thread can hold the original frame, an inline continuation, step 1, another chain with or without the original loop below it, or no active loop. Check each with and without stack space.
- `EnterStep` starts with a matching owner and a driver at depth zero. The body consumes the entry fields. `ReturnFromFinal` sets the next callee on the thread where the body ends.
- `HandOver` checks the current driver, step, and location of the local. The original loop accepts a handback from an uninterrupted call. It also accepts one from an inline continuation when the stack is low. In the foreign chain case, `Unwind` checks the saved parent. The foreign chain must keep its own callee and flow state.
- `Nest` and `Restore` check one nested loop before the tail call or after a handback. The active link must lead back to the original driver, step, frame, pending callee and flow. The model uses labels for frames and flow values.
- With little stack space and no matching loop, `HandOver` reserves a number before `Dispatch` starts the worker. The old observer can run before or after dispatch. The worker saves its own flow and applies the flow of the step. `ReturnWorker` restores the worker flow. An error on exit cannot replace the outcome of a step that has already started. `Reject` represents a queue or worker setup failure. `Cancel` can occur before the worker starts the callee. In that case, `StartLast` must skip the body and supply a cancelled task.
- `StartLast` represents the publication of the last step number. For a direct hand-over the previous observer cannot see the placeholder until the next step starts. For queued work it can see the placeholder as soon as the driver reserves the next number. `Observe` checks both observer orders. Only the last step can publish a step result. The model assumes each step supplies a task. `InvokeStep` throws if an adapter returns a null task. Both the bound path in `Run` and the driver call `InvokeStep` and fault the caller on this exception. Check the test `A null task from an adapter after resumption faults the chain` for both paths and direct invocation.
- This model assumes distinct live frames on inline reentry. It does not prove JIT behavior, stack size, context transfer, or task scheduling. Run the [consumer checks](../verify/SKILL.md) too.
- Replay a failed transition with the matching test before changing the code. For example, removing the frame comparison must break the inline order test above the depth limit. If code and model disagree, check which one violates the contract. Update both the model and its break cases for an intentional change.
