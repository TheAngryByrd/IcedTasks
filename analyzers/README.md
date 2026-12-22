# Check recursive calls in IcedTasks

Use `ICED001` to find recursive calls that can keep the caller alive in a `tailCallCancellableTask` expression. The rule works with the state-machine and runtime-async builders.

## Run the check

Build the consumer first. Use the same target framework and compiler settings for the check.

### From the analyzer package

The package is not on NuGet. Run `dotnet pack IcedTasks.Analyzers -c Release -o <folder>` in the `analyzers` directory to create it. Extract the `.nupkg` file into an empty directory. Run these commands from that directory with .NET 10 installed.

```powershell
dotnet tool install fsharp-analyzers --tool-path .tools --version 0.43.0
./.tools/fsharp-analyzers --project <consumer.fsproj> --analyzers-path ./analyzers/dotnet/fs --fail-on-type-errors --treat-as-error ICED001
```

### From the IcedTasks repository

Run these commands from the `analyzers` directory.

```powershell
dotnet tool restore --tool-manifest .config/dotnet-tools.json
dotnet build IcedTasks.Analyzers -c Release
dotnet tool run fsharp-analyzers -- --project <consumer.fsproj> --analyzers-path IcedTasks.Analyzers/bin/Release/net10.0 --fail-on-type-errors --treat-as-error ICED001
```

### Options for both commands

Replace `<consumer.fsproj>` with a file path. Remove `--treat-as-error ICED001` to get warnings. For a project with several targets, select one with `--property TargetFramework=net10.0` or `--property TargetFramework=net11.0`. For runtime async, use the properties that enable runtime async in your project.

The analyzer DLL also has an editor entry point. Use an editor host that supports the same analyzer SDK. Installing the IcedTasks runtime package alone does not enable this check.

## Read a warning

```fsharp
open IcedTasks

let rec count n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            let! rest = count (n - 1)
            return rest + 1
    }
```

The addition keeps each caller alive. Pass the partial result to the next step.

```fsharp
let rec countFrom total n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return total
        else
            return! countFrom (total + 1) (n - 1)
    }
```

Use the same implementation of `tailCallCancellableTask` for all functions in a cycle. Pass the cold call directly to `return!`. A started task, a wrapper such as `CancellableTask.map`, or pending cleanup can prevent a hand-over. Keep required cleanup. Use a loop if you cannot move that work out of the recursion.

## Limits

The rule uses the typed F# expression tree for one implementation file. It checks direct calls and references between named functions, including local recursive functions. It uses the resolved builder methods, so a different builder with the same variable name does not trigger the rule.

A warning means the analyzer cannot verify the hand-over. Some valid forms also cause a warning. Examples are an alias of the cold function, `return! n - 1 |> loop`, and `return! (if done then finish else loop (n - 1))`. Write `return! loop (n - 1)` in each branch. A clean report does not prove bounded stack use. The rule cannot follow arbitrary function values, dispatch through an interface, or cycles across files or assemblies. A subclass of either builder awaits the call. The rule detects a visible subclass, also when it defines its own `Run`. It can miss a subclass that you cast to the base type or a builder that you select at run time. Compiler errors or a missing typed tree can make analysis incomplete.

## Test the analyzer

From the `analyzers` directory in the repository, run `pwsh -File ./verify.ps1`. The script compiles the consumer for `net10.0` and for runtime async on `net11.0`. It checks the warnings in the SARIF files in `tests/obj`. The consumer contains examples that must produce warnings. Do not run the recursive examples as a test of stack use.
