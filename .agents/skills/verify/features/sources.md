# Task and value task sources

## Sub-features

Independent tasks and completed value tasks in runtime-async expressions.

## How to get to it (user POV)

Start a plain task in each recursive step without awaiting it. In a separate expression, use `return!` with a source-backed `ValueTask<int>`.

## Driving it with Expecto

Run the [consumer checks](../SKILL.md). In the runtime suite, check the pending plain task case and the direct await comparison. The frame count must increase by fewer than 100 from depth 1,000 to depth 5,000. A decrease passes this check. Each builder must read the result once and check status as often as the direct await.

For each builder, pair a cancellable task with a hot task and with a cancellable value task. Check both orders. Each cold operand must start once with the supplied token before the pending left operand completes.

## Gotchas

The status check test uses the direct await on the same runtime as its reference. It does not measure allocations.
