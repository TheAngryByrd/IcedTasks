# Stack use and inline resumption

## Sub-features

Direct recursion, mutual recursion, asynchronous waits, and inline resumption.

## How to get to it (user POV)

Write a recursive `tailCallCancellableTask` with a final `return!` of another unstarted `tailCallCancellableTask`. Start the result with a token.

Compile a `net10.0` consumer with the first supported SDK and the current SDK. Use a driven step with a cold `return!` in `use`, `use!`, and both types of `for` loop. Check disposal and every iteration at the default limit and at zero. A newer compiler can hide a defect by choosing `ReturnFrom`. Use the explicit `ReturnFromFinal` tests to check the older lowering on the current SDK.

## Driving it with Expecto

Run the [consumer checks](../SKILL.md). In the TRX, check the million-level recursion tests on a 1 MB stack and the 10,000-level asynchronous loop. Check both flow groups. An inline continuation with stack space must start its callee before the code that resumes it returns.

Check direct, dynamic and mutual recursion in child processes. Use a child process for reentry through another chain. The maximum depth setting must leave the stack guard effective. On .NET 11, run both alternating-thread probes. Each uses two 1 MB stacks. The old steps must unwind before the worker starts the callee. Check the pending result at that point, then test success and cancellation. Check that the hand-over callback sees the synchronization context and flow suppression of the step.

## Gotchas

Check all four suspended step cases. They run in child processes with the depth limit at zero. A completed task must release saved locals even while the caller holds the task. The debugger must release the middle task while the last step is pending. After success, failure and cancellation, the set of active task IDs must match the initial set. The tracking probes use private fields of the runtime. If the fields change, inspect the runtime and update the probes. See the [cleanup model](../../tail-call-cleanup/SKILL.md).

On .NET 11, check a call from each tail-call builder to the other. The callee must start before the context restore callback. Check that a derived state-machine builder runs cleanup once after the callee finishes in both compiled and dynamic code. A subclass that inherits `Run` must start its callee at depth zero.

Check that a derived runtime-async builder with a custom `Run` returns 37 and leaves the thread slot empty.

The state-machine and runtime-async suites share the tests. Check both files for each configuration. Use the [driver model](../../runtime-tail-calls/SKILL.md) to check the handover decision.
