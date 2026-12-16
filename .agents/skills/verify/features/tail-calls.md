# Stack use and inline resumption

## Sub-features

Direct recursion, mutual recursion, asynchronous waits, and inline resumption.

## How to get to it (user POV)

Write a recursive `tailCallCancellableTask` with a final `return!` of another unstarted `tailCallCancellableTask`. Start the result with a token.

## Driving it with Expecto

Run the [consumer checks](../SKILL.md). In the TRX, check the million-level recursion tests on a 1 MB stack and the 10,000-level asynchronous loop. Check both flow groups. An inline continuation with stack space must start its callee before the code that resumes it returns.

Check mutual recursion and reentry through another chain in child processes. The maximum depth setting must leave the stack guard effective. Check that the hand-over callback sees the synchronization context and flow suppression of the step.

## Gotchas

Check all four suspended step cases. They run in child processes with the depth limit at zero. A completed task must release saved locals even while the caller holds the task. The debugger must release the middle task while the last step is pending. After success, failure and cancellation, the set of active task IDs must match the initial set. The tracking probes use private fields of the runtime. If the fields change, inspect the runtime and update the probes. See the [cleanup model](../../tail-call-cleanup/SKILL.md).

Check that a derived runtime-async builder with a custom `Run` returns 37 and leaves the thread slot empty.

The state-machine and runtime-async suites share the tests. Check both files for each configuration. Use the [driver model](../../runtime-tail-calls/SKILL.md) to check the handover decision.
