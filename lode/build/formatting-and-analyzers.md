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

The optional [IcedTasks analyzer](../../analyzers/README.md) uses its own tool manifest. Run `pwsh -File analyzers/verify.ps1` from the repository root. The script builds `analyzers/tests/Cases.fsproj` for `net10.0` and for runtime async on `net11.0`. The runtime package has no project reference to the analyzer. The analyzer projects are not in `IcedTasks.slnx`, so CI does not build or test them, and the release does not publish them.

For `return! loop n`, check the typed tree for the resolved builder's `ReturnFromFinal(Source(loop n))`. A wrapped call can still reach a driver instruction in IL. The original function must reach the builder directly. The analyzer also checks that the caller forwards the result of any nested builder.

```mermaid
flowchart TD
    Call[Call in an opt-in function] --> Cycle{Can the target reach the caller?}
    Cycle -->|No| Ignore[No diagnostic]
    Cycle -->|Yes| Direct{Direct tail call with the same builder?}
    Direct -->|Yes| Ignore
    Direct -->|No| Warn[ICED001]
```

The analyzer uses explicit stacks to walk the typed tree and to find strongly connected components. An edge belongs to a cycle if its endpoints share a component. Both graph passes together take linear time in the number of bindings and edges. A subclass of either builder always awaits. The analyzer finds a subclass from the base types of the `Run` receiver, so a subclass with its own `Run` also counts. The static type can hide a subclass after an upcast.

See the [tail-call contract](../builders/tail-calls.md). The graph covers one typed file. Use the subprocess probes to check runtime stack use.

Related: [FAKE targets](fake-targets.md), [practices](../practices.md).
