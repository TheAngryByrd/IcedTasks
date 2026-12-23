# Formatting and analyzers

## Fantomas

Fantomas formats all F# code. The version is in `.config/dotnet-tools.json`. The settings are in `.editorconfig`. `.fantomasignore` excludes `AssemblyInfo.fs`, `.claude/**`, and `runtime-scripts/**`.

Fantomas runs in three places:

- F# project builds outside `src/`: the root `Directory.Build.targets` runs `dotnet fantomas $(MSBuildProjectDirectory)` before the build, once for each project, with `ContinueOnError="WarnAndContinue"`. A plain `dotnet build` of a test, benchmark, example, or build project thus rewrites files. `src/Directory.Build.targets` does not import the root file, so a build of `src/IcedTasks` does not run Fantomas.
- `FormatCode` target: `dotnet fantomas <root>`.
- `CheckFormatCode` target: on CI it runs `dotnet fantomas <root> --check`. Only exit code 99 fails the build. Off CI it formats the files.

```xml
<!-- Directory.Build.targets -->
  <Target Name="FormatFSharp" Condition=" '$(MSBuildProjectExtension)' == '.fsproj' AND '$(DesignTimeBuild)' != 'true' " BeforeTargets="BeforeBuild" Inputs="@(Compile)" Outputs="$(_DotnetFantomasOutputFile)" >
    <Exec Command="dotnet fantomas $(MSBuildProjectDirectory)" StandardOutputImportance="High" StandardErrorImportance="High" WorkingDirectory="$(MSBuildThisFileDirectory)" ContinueOnError="WarnAndContinue" />
    <Touch Files="$(_DotnetFantomasOutputFile)" AlwaysCreate="True" ForceTouch="True" />
  </Target>
```

`.git-blame-ignore-revs` lists two formatting commits.

## Analyzers

- `src/Directory.Build.props` references `FSharp.Analyzers.Build`, `Ionide.Analyzers`, and `G-Research.FSharp.Analyzers`.
- `src/Directory.Build.targets` sets `RunAnalyzersDuringBuild` and the analyzer paths. The analyzers thus run after each build of `src/`. It also passes `--exclude-analyzers PostfixGenericsAnalyzer`, so the Ionide rule that prefers postfix generic syntax for `seq`, `list`, and `array` (`IONIDE-002` for `seq`) does not run. The maintainer prefers the prefix form, for example `seq<'T>`.
- `FSharp.Analyzers.Build` sets `FSharpAnalyzersContinueOnError` to true by default. An analyzer warning does not fail the build. `TreatWarningsAsErrors` applies to compiler warnings.
- The `FSharpAnalyzers` FAKE target fails on `BDH0002`. It reads analyzers from `packages/analyzers`, and the build does not create that directory.
- `.vscode/settings.json` turns the editor analyzers off.

```mermaid
flowchart LR
    build["dotnet build, outside src"] --> fmt["FormatFSharp target: fantomas"]
    fmt --> compile["F# compile"]
    compile --> warn{"compiler warning?"}
    warn -->|yes| fail["build fails: TreatWarningsAsErrors"]
    warn -->|no| an["analyzers after build, continue on error"]
    ci["CI CheckFormatCode"] --> check["fantomas --check, exit 99 fails"]
```

## Tail calls in consumer code

The optional `IcedTasks.Analyzers` package (`src/IcedTasks.Analyzers`) reports `ICED001` and the [rules for async code](async-analyzers.md). It packs the analyzer DLL in `analyzers/dotnet/fs`, as `Ionide.Analyzers` does, and it has no dependencies. The `IcedTasks` package does not reference it.

`tests/IcedTasks.Analyzers.Consumer` is a program that is not in `IcedTasks.slnx`. A line that ends with a marker such as `// ICED001: callee` must give one diagnostic of that rule for that name, and all other lines must give none. Lines in `#if RUNTIME_ASYNC` count on `net11.0` only. The `TestAnalyzerPackage` target checks this with the packed DLL ([FAKE targets](fake-targets.md)). The project has its own tool manifest, because the analyzers of the repository build need an older `fsharp-analyzers` version.
For `return! loop n`, check the typed tree for the resolved builder's `ReturnFromFinal(Source(loop n))`. A wrapped call can still reach a driver instruction in IL. The original function must reach the builder directly. The analyzer also checks that the caller forwards the result of any nested builder. A branch that returns the callee without a computation is not an await, so it is valid if both functions return the same builder. A function that only forwards to another function gets the builders of that function. A direct call in a function-level `try` or after a `use` keeps its frame, so the analyzer reports it if the direct calls alone make a cycle.

```mermaid
flowchart TD
    Call[Call in an opt-in function] --> Cycle{Can the target reach the caller?}
    Cycle -->|No| Ignore[No diagnostic]
    Cycle -->|Yes| Direct{Direct tail call with the same builder?}
    Direct -->|Yes| Ignore
    Direct -->|No| Warn[ICED001]
```

The analyzer uses explicit stacks to walk the typed tree and to find strongly connected components. An edge belongs to a cycle if its endpoints share a component. Both graph passes together take linear time in the number of bindings and edges, if symbol lookup takes constant time. FSharp.Compiler.Service hashes a local symbol by its name, so many local functions with one name make the lookup slower. A subclass of either builder always awaits its callees. If the subclass inherits `Run`, another built-in builder can hand over to its result. The analyzer finds a subclass from the base types of the `Run` receiver, so a subclass with its own `Run` also counts. The static type can hide a subclass after an upcast.

See the [tail-call contract](../builders/tail-calls.md). The graph covers one typed file. Use the subprocess probes to check runtime stack use.

Related: [FAKE targets](fake-targets.md), [practices](../practices.md).
