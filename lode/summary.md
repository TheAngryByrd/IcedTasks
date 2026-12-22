# IcedTasks summary

IcedTasks is an F# library, published as the `IcedTasks` NuGet package. The optional `IcedTasks.Analyzers` package has F# analyzers for its consumers. It adds computation expression builders for task-like values: `valueTask`, `poolingValueTask`, `coldTask`, `cancellableTask`, `cancellableValueTask`, `cancellablePoolingValueTask`, `taskUnit`, `valueTaskUnit`, `asyncEx`, `parallelAsync`, and polyfills of `task` and `backgroundTask`. On `net11.0`, `IcedTasks.Polyfill.RuntimeTask` adds runtime-async versions of `task`, `backgroundTask`, `valueTask`, `coldTask`, `backgroundColdTask`, `cancellableTask`, `backgroundCancellableTask`, and `cancellableValueTask`. Background variants exist for `task`, `taskUnit`, `coldTask`, and `cancellableTask`. Most builders use F# resumable code, so the compiler makes a state machine for each expression. The library targets `net11.0;net10.0;net9.0;net6.0;netstandard2.1;netstandard2.0` (`src/IcedTasks/IcedTasks.fsproj`). In the `net10.0` and `net11.0` builds, a tail `return!` in `tailCallCancellableTask` is a tail call ([tail calls](builders/tail-calls.md)). A FAKE console app in `build/` builds, tests, packs, releases, and makes the docs. Expecto tests in `tests/` run the library builds: `IcedTasks.Tests` loads the `net10.0` build on `net10.0` and the `net11.0` build on `net11.0`, and the NS20 and NS21 projects load the `netstandard2.0` and `netstandard2.1` builds. `IcedTasks.Tests.RuntimeAsync` runs the shared suites against the runtime-async builders. `IcedTasks.Tests.NoOpen` checks code with no IcedTasks `open`. It is the only project that loads the `net6.0` build. No test run loads the `net9.0` build; only the public API metadata test reads it. `IcedTasks.Tests` checks the public API of each build that `IcedTasks.fsproj` ships, from its metadata. The docs site comes from `docsSrc/` through fsdocs.

```fsharp
// README.md
let getDataFromAFewSites = parallelAsync {
    let! result1 = exampleHttpCall "howManyPlantsDoIOwn"
    and! result2 = exampleHttpCall "whatsTheTemperature"
    and! result3 = exampleHttpCall "whereIsMyPhone"

    // Do something meaningful with results
    return ()
}
```

```mermaid
flowchart LR
    src["src/IcedTasks<br/>builders and modules"] --> pkg["IcedTasks.nupkg"]
    tests["tests/<br/>Expecto, 5 projects"] -->|"ProjectReference per TFM"| src
    bench["benchmarks/<br/>BenchmarkDotNet"] --> src
    docs["docsSrc/<br/>fsdocs pages"] -->|"#r Release net9.0 dll"| src
    build["build/<br/>FAKE targets"] --> tests
    build --> pkg
    build --> site["docs/ site on GitHub Pages"]
    docs --> site
    ci[".github/workflows"] --> build
```

Domains:

- [builders](builders/summary.md) - the library in `src/IcedTasks`.
- [build](build/summary.md) - FAKE targets, CI, release, and formatting.
- [tests](tests/summary.md) - the Expecto test projects.
- [docs](docs/summary.md) - the fsdocs site and the examples.
- [benchmarks](benchmarks/summary.md) - BenchmarkDotNet comparisons.

See [terminology](terminology.md), [practices](practices.md), and the [lode map](lode-map.md).
