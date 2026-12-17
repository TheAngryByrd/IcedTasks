# Benchmarks domain

`benchmarks/` compares the IcedTasks builders with C# async code and other F# builders. BenchmarkDotNet runs the comparisons with `[<MemoryDiagnoser>]`.

| Project | TFMs | Content |
|---|---|---|
| `benchmarks/FSharpBenchmarks/benchmarks.fsproj` | net10.0, net11.0 | the benchmark classes, Release and `Optimize` forced |
| `benchmarks/CSharpTaskBenchmarks` | net10.0, net11.0 | C# `Task` and `ValueTask` baselines |

Benchmark classes in `benchmarks/FSharpBenchmarks/`:

- `SyncCompletionBenchmarks` (`SynchonousCompletionBenchmark.fs`)
- `AsyncCompletionBenchmarks` (`AsynchonousCompletionBenchmark.fs`)
- `FileWriteBenchmarks` (`FileWritingBenchmarks.fs`)
- `ParallelAsyncBenchmarks` (`ParallelAsyncBenchmarks.fs`)
- `WhileVsTailCallBenchmarks` and `CancellableTaskCallBenchmarks` (`TailCallBenchmarks.fs`)

Most classes compare a C# baseline with F# `async`, `continueWithTask`, `task`, `valueTask`, `cancellableTask`, and `cancellableValueTask`. `ParallelAsyncBenchmarks` uses an F# baseline. `Program.fs` uses `BenchmarkSwitcher.FromAssembly`, so a filter selects the class.

The benchmark project defines `continueWithTask`. Each bind calls `Task.ContinueWith` with `ExecuteSynchronously` on `TaskScheduler.Default`. The builder calls `Unwrap` to wait for the task from the continuation. Its `ValueTask<'T>` bind includes the cost of `AsTask()`.

The generic `Bind` overloads accept an awaiter or a value with a `GetAwaiter()` method. The awaiter must implement `INotifyCompletion` and provide `IsCompleted` and `GetResult()`. For a pending awaiter, the builder registers the task continuation before it calls `OnCompleted`. The callback signals a `TaskCompletionSource`. The continuation reads the result once. This path handles `Task.Yield()` in the ten-yield benchmark.

The builder members and their helper functions use `inline`. Their function parameters use `[<InlineIfLambda>]` so the F# compiler can inline benchmark lambdas at the call site.

```powershell
# benchmarks/FSharpBenchmarks/asyncCompletion.ps1
dotnet run -c Release -f net10.0 -- --filter "*IcedTasks.Benchmarks.AsyncCompletionBenchmarks*"
```

`fileWriting.ps1` and `syncCompletion.ps1` run the other classes the same way.

## Tail calls

Run this command from `benchmarks/FSharpBenchmarks` on .NET 11 to compare both builders.

```powershell
dotnet run -c Release -f net11.0 -- --runtime-async --filter "*WhileVsTailCallBenchmarks*" "*CancellableTaskCallBenchmarks*" --launchCount 3
```

`WhileVsTailCallBenchmarks` measures one sum from `Count` down to 1. The `while` loop in `cancellableTask` is the baseline. The recursive version uses a tail `return!` in `tailCallCancellableTask`. The counts 16 and 128 are below and above the default [depth limit](../builders/tail-calls.md). When `YieldEachStep` is true, both versions call `Task.Yield()` before each addition. Setup checks both sums against `Count * (Count + 1) / 2`. Compare times and allocations per complete sum for the same builder, count, and yield setting. Allocated bytes do not measure peak live memory.

`CancellableTaskCallBenchmarks` measures a single `return!`, a `let!` followed by `return`, and two inputs with `and!`. Each invocation builds and runs the outer computation. The stored leaves return 42 and 43. Setup checks that `and!` gives 85, so a repeated input fails the check.

## Runtime-async comparison

`runtimeAsync.ps1` runs `SyncCompletionBenchmarks`, `AsyncCompletionBenchmarks`, and `FileWriteBenchmarks` on `net11.0` with the `--runtime-async` switch. `Program.fs` removes the switch and adds two jobs that differ only in an MSBuild property:

| Job | Property | F# `task`, `valueTask`, `cancellableTask`, `cancellableValueTask` | C# `async` methods |
|---|---|---|---|
| `StateMachine` | `/p:RuntimeAsync=false` | state-machine builders (FSharp.Core `task`, `IcedTasks`) | compiler state machine |
| `RuntimeAsync` | `/p:RuntimeAsync=true` | `IcedTasks.Polyfill.RuntimeTask` builders | runtime async |

```xml
<!-- benchmarks/Directory.Build.props -->
<PropertyGroup Condition="'$(RuntimeAsync)' == 'true' And '$(TargetFramework)' == 'net11.0'">
    <IntermediateOutputPath>$(MSBuildProjectDirectory)/obj/$(Configuration)/runtime-async/</IntermediateOutputPath>
    <OutputPath>$(MSBuildProjectDirectory)/bin/$(Configuration)/runtime-async/</OutputPath>
    <DefineConstants>$(DefineConstants);BENCHMARK_RUNTIME_ASYNC</DefineConstants>
    <Features>$(Features);runtime-async=on</Features>
</PropertyGroup>
```

The benchmark files open `IcedTasks.Polyfill.RuntimeTask` under `#if BENCHMARK_RUNTIME_ASYNC`. Both jobs use the same `async` and `continueWithTask` builders. Their results show how much the measurements vary between jobs.

`docsSrc/Explanations/Runtime-async-task-builders.md` (section "Performance") shows the results of one run. Update that table when a new run changes the conclusions.

Invariants and lessons:

- The C# compiler on `net11.0` (SDK 11.0.100) does not emit runtime-async methods by default. `Features=runtime-async=on` makes it set `MethodImplAttributes` `0x2000` on each `async` method.
- An incremental build does not compile again when only `Features` or `DefineConstants` change. Without the separate `obj` and `bin` folders, the second job can run the assembly of the first job.
- The time of some state-machine rows depends on the process. `Fsharp_TenBindSync_TaskBuilder_BindValueTask` gave 35.2 ns and 41.5 ns in single runs, and a median of 86.7 ns (standard deviation 27.7 ns) with `--launchCount 3`. Use `--launchCount 3` before you report a difference of less than 30 %.
- In .NET 11.0.0, the JIT does not inline `AsyncHelpers.Await` in a runtime-async method that awaits ten or more `ValueTask` values that it creates itself (`newobj`). Each await then allocates a continuation. C# has the same limit: ten `await new ValueTask<int>(100)` take 36 to 47 ns, nine take about 14 ns, and ten awaits of a `ValueTask` from a method call take 14 to 22 ns. The F# compiler inlines `sync_ValueTask ()` to `newobj`, so the F# ten-bind `ValueTask` rows hit this limit and the C# rows do not.
- A run writes its reports to `BenchmarkDotNet.Artifacts/results` in the project folder. Pass `--artifacts <folder>` to keep the committed reports unchanged.

```mermaid
flowchart LR
    ps["*.ps1 script"] --> run["dotnet run -c Release"]
    run --> sw["BenchmarkSwitcher, --filter"]
    sw --> cls["benchmark class"]
    cls --> cs["C# baseline"]
    cls --> fs["F# builders"]
    cls --> res["BenchmarkDotNet.Artifacts/results"]
```

The committed files in `benchmarks/FSharpBenchmarks/BenchmarkDotNet.Artifacts/results` come from an old run. Do not use them as current numbers.

`docsSrc/Explanations/Choosing-a-builder.md` tells users to measure before they choose a pooling builder.

Related: [builders](../builders/summary.md), [summary](../summary.md).
