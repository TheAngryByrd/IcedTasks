---
title: Check tail calls with an analyzer
category: How To Guides
categoryindex: 2
index: 13
---

# How to check tail calls with an analyzer

The `IcedTasks.Analyzers` package contains the rule `ICED001`. The rule finds a recursive call in a [`tailCallCancellableTask`](../Explanations/Tail-calls-in-cancellableTask.html) expression that it cannot verify as a tail call. Such a call can keep its caller alive, and a deep recursion can then exhaust the stack.

The rule checks the state-machine builder and the runtime-async builder. The `IcedTasks` package does not install the analyzer.

The package also contains [rules for other async code](Check-async-code-with-analyzers.html). The same command runs all rules.

## 1. Install the analyzer

1. Install the .NET 10 runtime or later.
2. Install version 0.43 of the [`fsharp-analyzers`](https://ionide.io/FSharp.Analyzers.SDK/) tool. The analyzer uses this version of the analyzer SDK.

```sh
dotnet new tool-manifest
dotnet tool install fsharp-analyzers --version 0.43.0
```

3. Add the package to your project file. Use the same version as the `IcedTasks` package.

```xml
<PackageReference Include="IcedTasks.Analyzers" Version="x.y.z" PrivateAssets="all" GeneratePathProperty="true" />
```

4. Add a target that runs the tool.

```xml
<Target Name="CheckTailCalls">
  <Exec Command="dotnet tool run fsharp-analyzers -- --project &quot;$(MSBuildProjectFullPath)&quot; --analyzers-path &quot;$(PkgIcedTasks_Analyzers)/analyzers/dotnet/fs&quot; --property TargetFramework=$(TargetFramework) --fail-on-type-errors --treat-as-error ICED001" />
</Target>
```

## 2. Run the check

Build the project first. Then run the target.

```sh
dotnet build
dotnet build -t:CheckTailCalls
```

`ICED001` is a warning, because the rule also reports some valid calls. The option `--treat-as-error ICED001` makes the command fail. To get warnings only, remove this option.

If the project has more than one target framework, select one with `-f`. Run the command again for each framework that you want to check.

```sh
dotnet build -f net10.0 -t:CheckTailCalls
```

## 3. Correct a warning

This function causes `ICED001`. The addition keeps each caller alive.

```fsharp
let rec count n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            let! rest = count (n - 1)
            return rest + 1
    }
```

Pass the partial result to the next step.

```fsharp
let rec countFrom total n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return total
        else
            return! countFrom (total + 1) (n - 1)
    }
```

The message gives one of these corrections:

- Pass the unstarted call directly to `return!`. A started task, a wrapper such as `CancellableTask.map`, or work after the call prevents a tail call.
- Use the same `tailCallCancellableTask` builder in all functions of the cycle.
- Use the built-in builder. A subclass of the builder awaits each call.
- Move the recursive call out of `try` or `use`. This applies to a function that calls itself directly in a `try` or after a `use`, outside a computation expression. The function runs its cleanup only after that call returns.

Do not remove cleanup that you need. If you cannot move the cleanup out of the recursion, use a `while` loop.

If the call is valid, put this comment on the line before it:

```fsharp
// fsharpanalyzer: ignore-line-next ICED001
```

## Limits

- The rule checks one file at a time. It does not find a cycle across files or assemblies.
- The rule cannot follow function values or interface calls.
- The rule finds a subclass from its static type. It cannot find a subclass that you cast to the base type.
- Some valid forms cause a warning. Examples are an alias of the function, `return! n - 1 |> loop`, and `return! (if finished then last else loop (n - 1))`. Write `return! loop (n - 1)` in each branch.
- A check with no warnings does not prove that the stack use has a limit. Test a deep recursion in a separate process.
