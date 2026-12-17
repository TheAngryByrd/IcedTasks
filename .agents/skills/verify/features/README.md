# Tail-call checks

- [Stack use and inline resumption](tail-calls.md)
- [Task and value task sources](sources.md)

Run the [consumer checks](../SKILL.md) for both features.

For each configuration, expect 97 tests per target in `IcedTasks.Tests` and 89 tests in `IcedTasks.Tests.RuntimeAsync`. The runtime count includes the direct await comparison. If a count changes, check the selected names before you accept the result.
