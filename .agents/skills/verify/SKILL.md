---
name: verify
description: Exercise IcedTasks tailCallCancellableTask expressions in separately compiled F# consumers after changes to either builder or driver.
---

# Verify IcedTasks tail calls

## Launch

From the repository root, run `dotnet tool restore`. Use the SDK from `global.json`. Each test command builds the library and a separate consumer. No service or database is necessary.

## Doctor

Check `dotnet --version` and `dotnet --list-runtimes`. Use .NET 10 and 11 for state machines and .NET 11 for runtime async. Check that the [depth limit](../../../docsSrc/Explanations/Tail-calls-in-cancellableTask.md) has its default value of 64. A custom value can skip tests.

## Drive

Run one build at a time per checkout. Use both Debug and Release. The [feature map](features/README.md) describes the expected results.

```powershell
$results = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
foreach ($project in 'IcedTasks.Tests.RuntimeAsync','IcedTasks.Tests') {
    $targets = if ($project -eq 'IcedTasks.Tests') { 'net10.0','net11.0' } else { 'net11.0' }
    foreach ($target in $targets) {
        foreach ($config in 'Debug','Release') {
            dotnet test "tests/$project" -f $target -c $config -maxcpucount:2 --filter "FullyQualifiedName~tail|FullyQualifiedName~direct await|FullyQualifiedName~a qualified cancellableTask" --logger "trx;LogFileName=$project-$target-$config.trx" --results-directory $results
            if ($LASTEXITCODE) { throw "Failed $project $target $config" }
        }
    }
}
```

## Evidence and cleanup

Keep the TRX files outside the checkout. Check test names and executed counts. A missing or skipped case gives no evidence for that behavior. Each test host exits after the run. No other cleanup is necessary.
