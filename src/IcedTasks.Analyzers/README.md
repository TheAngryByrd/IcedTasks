# IcedTasks.Analyzers

This package contains F# analyzers for [IcedTasks](https://www.nuget.org/packages/IcedTasks).


| Rule | Level | Finds |
|---|---|---|
| `ICED001` | Warning | A recursive call that `tailCallCancellableTask` possibly cannot hand over. Such a call keeps its caller alive, and a deep recursion can exhaust the stack. |
| `ICED002` | Warning | A `ValueTask` that the code can consume more than one time |
| `ICED003` | Info | An `Async` that a `task` expression binds without the cancellation token in scope |
| `ICED004` | Warning | A cold task that the code ignores and does not start |
| `ICED005` | Warning | A blocking call, such as `.Result`, in a computation expression |

## Install

1. Install version 0.43 of the `fsharp-analyzers` tool. The analyzer uses this version of the analyzer SDK.

   ```sh
   dotnet new tool-manifest
   dotnet tool install fsharp-analyzers --version 0.43.0
   ```

2. Add the package to your project file. Use the same version as the `IcedTasks` package.

   ```xml
   <PackageReference Include="IcedTasks.Analyzers" Version="x.y.z" PrivateAssets="all" GeneratePathProperty="true" />
   ```

3. Add this target to the project file.

   ```xml
   <Target Name="CheckTailCalls">
     <Exec Command="dotnet tool run fsharp-analyzers -- --project &quot;$(MSBuildProjectFullPath)&quot; --analyzers-path &quot;$(PkgIcedTasks_Analyzers)/analyzers/dotnet/fs&quot; --property TargetFramework=$(TargetFramework) --fail-on-type-errors --treat-as-error ICED001" />
   </Target>
   ```

4. Run the check.

   ```sh
   dotnet build -t:CheckTailCalls
   ```

   If the project has more than one target framework, select one, for example `dotnet build -f net10.0 -t:CheckTailCalls`.

See [Check tail calls with an analyzer](https://www.jimmybyrd.me/IcedTasks/How-To-Guides/Check-tail-calls-with-an-analyzer.html) for the setup, and [Check async code with analyzers](https://www.jimmybyrd.me/IcedTasks/How-To-Guides/Check-async-code-with-analyzers.html) for the other rules and their limits.
