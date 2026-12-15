# Stack use and inline resumption

## Sub-features

Direct recursion, mutual recursion, asynchronous waits, and inline resumption.

## How to get to it (user POV)

Write a recursive `cancellableTask` with a final `return!` of another unstarted `cancellableTask`. Start the result with a token.

## Driving it with Expecto

Run the [consumer checks](../SKILL.md). In the TRX, check the million-level recursion tests on a 1 MB stack and the 10,000-level asynchronous loop. Check both flow groups. An inline continuation with stack space must start its callee before the code that resumes it returns.

## Gotchas

The state-machine and runtime-async suites share the tests. Check both files for each configuration. Use the [driver model](../../runtime-tail-calls/SKILL.md) to check the handover decision.
