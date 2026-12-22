# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- [Add four rules to `IcedTasks.Analyzers`. `ICED002` finds a `ValueTask` that is consumed more than one time. `ICED003` finds an `Async` that does not receive the cancellation token in scope. `ICED004` finds a cold task that is ignored and not started. `ICED005` finds a blocking call in a computation expression](https://github.com/TheAngryByrd/IcedTasks/pull/97) - Credits @TheAngryByrd

### Fixed
- [`IcedTasks.Analyzers` checks the other functions of a file if one function has `use ... = fixed`](https://github.com/TheAngryByrd/IcedTasks/pull/97) - Credits @TheAngryByrd

## [0.12.0-beta004] - 2026-12-22

### Added
- [Add the `IcedTasks.Analyzers` package. `ICED001` finds recursive calls that `tailCallCancellableTask` cannot hand over](https://github.com/TheAngryByrd/IcedTasks/pull/92) - Credits @TheAngryByrd

- [Add `tailCallCancellableTask` for stack-safe tail recursion on .NET 10 and later with F# 10 or later. The package now includes a `net10.0` build. The runtime-async builder is available on .NET 11. Use the new builder for every recursive step. Existing `cancellableTask` expressions continue to await their callees](https://github.com/TheAngryByrd/IcedTasks/pull/90) - Credits @TheAngryByrd
- [Add runtime-async versions of `task`, `backgroundTask`, `valueTask`, `coldTask`, `backgroundColdTask`, `cancellableTask`, `backgroundCancellableTask`, and `cancellableValueTask` in `IcedTasks.Polyfill.RuntimeTask` for `net11.0` with F# 11 preview](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd
- [Add a canceled-body case to the DisposeAsync outcome matrix](https://github.com/TheAngryByrd/IcedTasks/pull/79) - Credits @TheAngryByrd

### Changed
- [On .NET 6 and later, the state-machine `task`, `valueTask`, `poolingValueTask`, `taskUnit`, `valueTaskUnit`, cancellable, and background builders pass the awaiter with its own type to the .NET method builder on suspension. In code that is compiled with the static state machine against the `net6.0` or later build, a suspension on a .NET awaiter no longer boxes it. For example, 736 B become 120 B for ten `Task.Yield()` in `valueTask`](https://github.com/TheAngryByrd/IcedTasks/pull/87) - Credits @TheAngryByrd
- [Add a `net11.0` library build that depends on FSharp.Core 11.0.101. A metadata test checks the public API of each build that `IcedTasks.fsproj` ships](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd
- [Add a `net11.0` library build that depends on FSharp.Core 11.0.101. The `net10.0` test run of `IcedTasks.Tests` loads the `net9.0` build instead of the `net6.0` build, and its `net11.0` test run loads the `net11.0` build. A metadata test checks the public API of each build that `IcedTasks.fsproj` ships](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd

## [0.12.0-beta003] - 2026-12-17

### Added
- [Add `tailCallCancellableTask` for stack-safe tail recursion on .NET 10 and later with F# 10 or later. The package now includes a `net10.0` build. The runtime-async builder is available on .NET 11. Use the new builder for every recursive step. Existing `cancellableTask` expressions continue to await their callees](https://github.com/TheAngryByrd/IcedTasks/pull/90) - Credits @TheAngryByrd

- [Add runtime-async versions of `task`, `backgroundTask`, `valueTask`, `coldTask`, `backgroundColdTask`, `cancellableTask`, `backgroundCancellableTask`, and `cancellableValueTask` in `IcedTasks.Polyfill.RuntimeTask` for `net11.0` with F# 11 preview](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd
- [Add a canceled-body case to the DisposeAsync outcome matrix](https://github.com/TheAngryByrd/IcedTasks/pull/79) - Credits @TheAngryByrd

### Changed
- [On .NET 6 and later, the state-machine `task`, `valueTask`, `poolingValueTask`, `taskUnit`, `valueTaskUnit`, cancellable, and background builders pass the awaiter with its own type to the .NET method builder on suspension. In code that is compiled with the static state machine against the `net6.0` or later build, a suspension on a .NET awaiter no longer boxes it. For example, 736 B become 120 B for ten `Task.Yield()` in `valueTask`](https://github.com/TheAngryByrd/IcedTasks/pull/87) - Credits @TheAngryByrd
- [Add a `net11.0` library build that depends on FSharp.Core 11.0.101. A metadata test checks the public API of each build that `IcedTasks.fsproj` ships](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd

## [0.12.0-beta002] - 2026-11-23

### Changed
- [On .NET 6 and later, the state-machine `task`, `valueTask`, `poolingValueTask`, `taskUnit`, `valueTaskUnit`, cancellable, and background builders pass the awaiter with its own type to the .NET method builder on suspension. In code that is compiled with the static state machine against the `net6.0` or later build, a suspension on a .NET awaiter no longer boxes it. For example, 736 B become 120 B for ten `Task.Yield()` in `valueTask`](https://github.com/TheAngryByrd/IcedTasks/pull/87) - Credits @TheAngryByrd

- [Add a `net11.0` library build that depends on FSharp.Core 11.0.101. The `net10.0` test run of `IcedTasks.Tests` loads the `net9.0` build instead of the `net6.0` build, and its `net11.0` test run loads the `net11.0` build. A metadata test checks the public API of each build that `IcedTasks.fsproj` ships](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd

### Added
- [Add runtime-async versions of `task`, `backgroundTask`, `valueTask`, `coldTask`, `backgroundColdTask`, `cancellableTask`, `backgroundCancellableTask`, and `cancellableValueTask` in `IcedTasks.Polyfill.RuntimeTask` for `net11.0` with F# 11 preview](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd
- [Add a canceled-body case to the DisposeAsync outcome matrix](https://github.com/TheAngryByrd/IcedTasks/pull/79) - Credits @TheAngryByrd

## [0.12.0-beta001] - 2026-11-19

### Added
- [Add runtime-async versions of `task`, `backgroundTask`, `valueTask`, `coldTask`, `backgroundColdTask`, `cancellableTask`, `backgroundCancellableTask`, and `cancellableValueTask` in `IcedTasks.Polyfill.RuntimeTask` for `net11.0` with F# 11 preview](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd
- [Add a canceled-body case to the DisposeAsync outcome matrix](https://github.com/TheAngryByrd/IcedTasks/pull/79) - Credits @TheAngryByrd

### Changed
- [Add a `net11.0` library build that depends on FSharp.Core 11.0.101. The `net10.0` test run of `IcedTasks.Tests` loads the `net9.0` build instead of the `net6.0` build, and its `net11.0` test run loads the `net11.0` build. A metadata test checks the public API of each build that `IcedTasks.fsproj` ships](https://github.com/TheAngryByrd/IcedTasks/pull/62) - Credits @TheAngryByrd

## [0.11.10] - 2026-11-19

### Fixed
- [Remove the assembly-level `AutoOpen` attributes of 0.11.10-beta001, beta002, and beta003, which opened the IcedTasks namespaces in every file of each referencing project. Restore the 0.11.9 namespaces, modules, and public type names](https://github.com/TheAngryByrd/IcedTasks/pull/78) - Credits @TheAngryByrd
- [Dispose in asyncEx when the token is cancelled before the use body starts](https://github.com/TheAngryByrd/IcedTasks/pull/75) - Credits @TheAngryByrd. `Async.TryFinallyAsync` now starts the compensation in this case. It is no longer `inline`, so code compiled against an earlier version must be compiled again to get the fix.
- [Dispose the resource of `use` and `use!` in `asyncEx` when the body throws before its first bind](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Read `GetResult` of a completed non-generic `ValueTask` in `AsyncEx.AwaitValueTask`, `Async.AwaitValueTask`, `ValueTask.ofUnit`, and `PoolingValueTask.ofUnit`](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Complete `taskUnit`, `backgroundTaskUnit`, and `valueTaskUnit` on the dynamic path, and make `MethodBuilder.SetResult` and `MethodBuilder.get_Task` act on the builder, not a copy](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Fix multi-start of cold and cancellable tasks on the dynamic path](https://github.com/TheAngryByrd/IcedTasks/pull/67) - Credits @xperiandri
- [Align the background cold builder exception path](https://github.com/TheAngryByrd/IcedTasks/pull/66) - Credits @TheAngryByrd

### Changed
- [Remove the names that only 0.11.10-beta001, beta002, and beta003 had: the namespaces `IcedTasks.TaskLike`, `IcedTasks.Nullness`, `IcedTasks.AsyncEx`, `IcedTasks.ParallelAsync`, and paths that repeat a module name, such as `IcedTasks.ColdTasks.ColdTasks.ColdTaskBuilder`. Use `open IcedTasks` or the 0.11.9 names. A file that used IcedTasks names with no `open` on a beta needs `open IcedTasks`. Compile again each assembly that was compiled against a beta, including libraries that depend on IcedTasks: the public type names outside `IcedTasks.Polyfill` change back to the 0.11.9 names, and a beta-compiled assembly that uses one of them fails with `TypeLoadException`. After `open IcedTasks`, the `ValueTask` and `CancellableValueTask` module functions, for example `ValueTask.map`, are again the non-pooling functions of 0.11.9. On the betas, they were the pooling functions. To keep a pooling function, write its full name, for example `IcedTasks.PoolingValueTasks.ValueTaskBuilder.ValueTask.map`](https://github.com/TheAngryByrd/IcedTasks/pull/78) - Credits @TheAngryByrd
- [Test on net10.0 and net11.0 with the .NET 11 SDK, test the net6.0 library build, and run the build and the docs on .NET 10 instead of .NET 8 and 9](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Use NuGet trusted publishing in the publish workflow](https://github.com/TheAngryByrd/IcedTasks/pull/68) - Credits @TheAngryByrd

### Added
- [Tests for the DisposeAsync outcome of `use` and `for` in each builder](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd

## [0.11.10-beta004] - 2026-11-19

### Fixed
- [Remove the assembly-level `AutoOpen` attributes of 0.11.10-beta001, beta002, and beta003, which opened the IcedTasks namespaces in every file of each referencing project. Restore the 0.11.9 namespaces, modules, and public type names](https://github.com/TheAngryByrd/IcedTasks/pull/78) - Credits @TheAngryByrd

- [Dispose in asyncEx when the token is cancelled before the use body starts](https://github.com/TheAngryByrd/IcedTasks/pull/75) - Credits @TheAngryByrd. `Async.TryFinallyAsync` now starts the compensation in this case. It is no longer `inline`, so code compiled against an earlier version must be compiled again to get the fix.
- [Dispose the resource of `use` and `use!` in `asyncEx` when the body throws before its first bind](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Read `GetResult` of a completed non-generic `ValueTask` in `AsyncEx.AwaitValueTask`, `Async.AwaitValueTask`, `ValueTask.ofUnit`, and `PoolingValueTask.ofUnit`](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Complete `taskUnit`, `backgroundTaskUnit`, and `valueTaskUnit` on the dynamic path, and make `MethodBuilder.SetResult` and `MethodBuilder.get_Task` act on the builder, not a copy](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Fix multi-start of cold and cancellable tasks on the dynamic path](https://github.com/TheAngryByrd/IcedTasks/pull/67) - Credits @xperiandri
- [Align the background cold builder exception path](https://github.com/TheAngryByrd/IcedTasks/pull/66) - Credits @TheAngryByrd

### Changed
- [Remove the names that only 0.11.10-beta001, beta002, and beta003 had: the namespaces `IcedTasks.TaskLike`, `IcedTasks.Nullness`, `IcedTasks.AsyncEx`, `IcedTasks.ParallelAsync`, and paths that repeat a module name, such as `IcedTasks.ColdTasks.ColdTasks.ColdTaskBuilder`. Use `open IcedTasks` or the 0.11.9 names. A file that used IcedTasks names with no `open` on a beta needs `open IcedTasks`. Compile again each assembly that was compiled against a beta, including libraries that depend on IcedTasks: the public type names outside `IcedTasks.Polyfill` change back to the 0.11.9 names, and a beta-compiled assembly that uses one of them fails with `TypeLoadException`. After `open IcedTasks`, the `ValueTask` and `CancellableValueTask` module functions, for example `ValueTask.map`, are again the non-pooling functions of 0.11.9. On the betas, they were the pooling functions. To keep a pooling function, write its full name, for example `IcedTasks.PoolingValueTasks.ValueTaskBuilder.ValueTask.map`](https://github.com/TheAngryByrd/IcedTasks/pull/78) - Credits @TheAngryByrd

- [Test on net10.0 and net11.0 with the .NET 11 SDK, test the net6.0 library build, and run the build and the docs on .NET 10 instead of .NET 8 and 9](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Use NuGet trusted publishing in the publish workflow](https://github.com/TheAngryByrd/IcedTasks/pull/68) - Credits @TheAngryByrd

### Added
- [Tests for the DisposeAsync outcome of `use` and `for` in each builder](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd

## [0.11.10-beta003] - 2026-11-18

### Fixed
- [Dispose in asyncEx when the token is cancelled before the use body starts](https://github.com/TheAngryByrd/IcedTasks/pull/75) - Credits @TheAngryByrd. `Async.TryFinallyAsync` now starts the compensation in this case. It is no longer `inline`, so code compiled against an earlier version must be compiled again to get the fix.

- [Dispose the resource of `use` and `use!` in `asyncEx` when the body throws before its first bind](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Read `GetResult` of a completed non-generic `ValueTask` in `AsyncEx.AwaitValueTask`, `Async.AwaitValueTask`, `ValueTask.ofUnit`, and `PoolingValueTask.ofUnit`](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Complete `taskUnit`, `backgroundTaskUnit`, and `valueTaskUnit` on the dynamic path, and make `MethodBuilder.SetResult` and `MethodBuilder.get_Task` act on the builder, not a copy](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Fix multi-start of cold and cancellable tasks on the dynamic path](https://github.com/TheAngryByrd/IcedTasks/pull/67) - Credits @xperiandri
- [Align the background cold builder exception path](https://github.com/TheAngryByrd/IcedTasks/pull/66) - Credits @TheAngryByrd

### Changed
- [Test on net10.0 and net11.0 with the .NET 11 SDK, test the net6.0 library build, and run the build and the docs on .NET 10 instead of .NET 8 and 9](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Use NuGet trusted publishing in the publish workflow](https://github.com/TheAngryByrd/IcedTasks/pull/68) - Credits @TheAngryByrd

### Added
- [Tests for the DisposeAsync outcome of `use` and `for` in each builder](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd

## [0.11.10-beta002] - 2026-11-18

### Fixed
- [Dispose the resource of `use` and `use!` in `asyncEx` when the body throws before its first bind](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Read `GetResult` of a completed non-generic `ValueTask` in `AsyncEx.AwaitValueTask`, `Async.AwaitValueTask`, `ValueTask.ofUnit`, and `PoolingValueTask.ofUnit`](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd
- [Complete `taskUnit`, `backgroundTaskUnit`, and `valueTaskUnit` on the dynamic path, and make `MethodBuilder.SetResult` and `MethodBuilder.get_Task` act on the builder, not a copy](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd

- [Fix multi-start of cold and cancellable tasks on the dynamic path](https://github.com/TheAngryByrd/IcedTasks/pull/67) - Credits @xperiandri
- [Align the background cold builder exception path](https://github.com/TheAngryByrd/IcedTasks/pull/66) - Credits @TheAngryByrd

### Changed
- [Test on net10.0 and net11.0 with the .NET 11 SDK, test the net6.0 library build, and run the build and the docs on .NET 10 instead of .NET 8 and 9](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd

- [Use NuGet trusted publishing in the publish workflow](https://github.com/TheAngryByrd/IcedTasks/pull/68) - Credits @TheAngryByrd

### Added
- [Tests for the DisposeAsync outcome of `use` and `for` in each builder](https://github.com/TheAngryByrd/IcedTasks/pull/73) - Credits @TheAngryByrd

## [0.11.10-beta001] - 2026-10-02

### Fixed
- [Fix multi-start of cold and cancellable tasks on the dynamic path](https://github.com/TheAngryByrd/IcedTasks/pull/67) - Credits @xperiandri
- [Align the background cold builder exception path](https://github.com/TheAngryByrd/IcedTasks/pull/66) - Credits @TheAngryByrd

### Changed
- [Use NuGet trusted publishing in the publish workflow](https://github.com/TheAngryByrd/IcedTasks/pull/68) - Credits @TheAngryByrd

## [0.11.9] - 2025-09-05

### Changed
- [Update FSharp.Core package reference to stable version 9.0.300](https://github.com/TheAngryByrd/IcedTasks/commit/131da45b5a82e259d1b8a041d21e837db3bd0631) - Credits @TheAngryByrd

## [0.11.9-beta001] - 2025-09-05

### Changed

- [Update FSharp.Core package reference to stable version 9.0.300](https://github.com/TheAngryByrd/IcedTasks/commit/131da45b5a82e259d1b8a041d21e837db3bd0631) - Credits @TheAngryByrd

## [0.11.8] - 2025-05-05

### Changed

- [F# 9 Nullness support](https://github.com/TheAngryByrd/IcedTasks/pull/51) - Credits @TheAngryByrd
- [Better For loop IAsyncEnumerable generation](https://github.com/TheAngryByrd/IcedTasks/pull/53) - Credits @TheAngryByrd

## [0.11.7] - 2024-07-10

### Fixed
- [Fix Disposes not happening on cancellation](https://github.com/TheAngryByrd/IcedTasks/pull/50) - Credits @TheAngryByrd

## [0.11.6] - 2024-05-08

### Fixed
- [Pass CancellationToken from a cancellableTask to GetAsyncEnumerator](https://github.com/TheAngryByrd/IcedTasks/pull/48) - Credits @TheAngryByrd

## [0.11.5] - 2024-04-22

### Fixed
- [Fix AsyncEx.AwaitTask cancellation](https://github.com/TheAngryByrd/IcedTasks/pull/46) - Credits @TheAngryByrd

## [0.11.4] - 2024-04-06

### Changed
- [Cleanup WhileAsync and other implementations](https://github.com/TheAngryByrd/IcedTasks/pull/44) - Credits @TheAngryByrd

## [0.11.3] - 2024-02-07

### Removed
- [Accidental addition of AwaiterOfResult](https://github.com/TheAngryByrd/IcedTasks/commit/c060b79620398b21c742b0ea475c84f91d52c0ec) - Credits @TheAngryByrd

## [0.11.2] - 2024-02-07

### Fixed
- [Fix parallelism in merge sources (`and!`)](https://github.com/TheAngryByrd/IcedTasks/pull/41) - Credits @TheAngryByrd

## [0.11.0] - 2024-01-30

### Added
- [Use Microsoft.Bcl.AsyncInterfaces in netstandard2.0](https://github.com/TheAngryByrd/IcedTasks/pull/39) This allows for IAsyncDisposable, IAsyncEnumerable, and IAsyncEnumerator, and ValueTask to be used in netstandard2.0.  Credits @TheAngryByrd.

## [0.10.2] - 2024-01-28

### Changed
- [Various documentation updates](https://github.com/TheAngryByrd/IcedTasks/commit/9b3447f6df2e5bef3ed3f572aacb444d99850145)  Credits @TheAngryByrd.
- [Test against net8](https://github.com/TheAngryByrd/IcedTasks/pull/38)  Credits @TheAngryByrd.

## [0.10.0] - 2023-11-21

### Added
- [IAsyncEnumerable support](https://github.com/TheAngryByrd/IcedTasks/pull/37) Credits @TheAngryByrd.

## [0.9.2] - 2023-11-09

### Fixed
- [Type Inference for CancellableTask<unit>](https://github.com/TheAngryByrd/IcedTasks/pull/36) Credits @TheAngryByrd.

## [0.9.1] - 2023-11-07

### Fixed
- [Polyfill fixes](https://github.com/TheAngryByrd/IcedTasks/pull/35) Credits @TheAngryByrd.

## [0.9.0] - 2023-11-05

### Changed
- [Reusable MethodBuilder/TaskBase](https://github.com/TheAngryByrd/IcedTasks/pull/34) Credits @TheAngryByrd.  Adds many new CEs to IcedTasks. Check out the link for details.

## [0.8.5] - 2023-10-29

### Changed
- [Reduce fsharp core version](https://github.com/TheAngryByrd/IcedTasks/pull/32)

## [0.8.5-beta001] - 2023-10-28

### Changed
- [Reduce fsharp core version](https://github.com/TheAngryByrd/IcedTasks/pull/32)

## [0.8.4] - 2023-10-28

### Fixed

- [TryFinallyAsync implementation ignores potential exceptions in TryFinally](https://github.com/TheAngryByrd/IcedTasks/pull/31) Credits @TheAngryByrd

## [0.8.3] - 2023-10-27

### Fixed
- [Dispose not occurring after cancellation](https://github.com/TheAngryByrd/IcedTasks/pull/30) Credits @TheAngryByrd

## [0.8.2] - 2023-10-22

### Fixed
- [AssemblyInfo Generation](https://github.com/TheAngryByrd/IcedTasks/commit/b0ce1550713820cede327036439145733ec4bdde)

## [0.8.2-beta003] - 2023-10-22

### Fixed
- [AssemblyInfo Generation](https://github.com/TheAngryByrd/IcedTasks/commit/b0ce1550713820cede327036439145733ec4bdde)

## [0.8.2-beta002] - 2023-10-22

### Fixed
- [AssemblyInfo Generation](https://github.com/TheAngryByrd/IcedTasks/commit/b0ce1550713820cede327036439145733ec4bdde)

## [0.8.2-beta001] - 2023-10-22

### Fixed
- [AssemblyInfo Generation](https://github.com/TheAngryByrd/IcedTasks/commit/b0ce1550713820cede327036439145733ec4bdde)

## [0.8.0] - 2023-07-17

### Added
- [PoolingValueTask](https://github.com/TheAngryByrd/IcedTasks/pull/27) Credits @TheAngryByrd

### Changed
- [Puts NS2.0 coverage into own test project](https://github.com/TheAngryByrd/IcedTasks/pull/26) Credits @TheAngryByrd

## [0.7.1] - 2023-07-08

### Changed
- [Allocation Optimizations](https://github.com/TheAngryByrd/IcedTasks/pull/25) Credits @TheAngryByrd

## [0.7.0] - 2023-07-04

### Added
- [AsyncEx](https://github.com/TheAngryByrd/IcedTasks/pull/24) Credits @TheAngryByrd

## [0.6.0] - 2023-06-30

### Added
- [CancellableTask.whenAll/throttled/sequential](https://github.com/TheAngryByrd/IcedTasks/pull/23)  Credits @TheAngryByrd

## [0.6.0-beta001] - 2023-06-30

### Added
- [CancellableTask.whenAll/throttled/sequential](https://github.com/TheAngryByrd/IcedTasks/pull/23)  Credits @TheAngryByrd

## [0.5.4] - 2023-04-03

### Changed
- New Release Documentation process Credits @TheAngryByrd

## [0.5.4-beta004] - 2023-04-03

### Changed
- New Release Documentation process Credits @TheAngryByrd

## [0.5.4-beta003] - 2023-03-05

### Changed
- New Release Documentation process Credits @TheAngryByrd

## [0.5.4-beta002] - 2023-03-05

### Changed
- New Release Documentation process Credits @TheAngryByrd

## [0.5.4-beta001] - 2023-03-05

### Changed
- New Release Documentation process Credits @TheAngryByrd

## [0.5.3] - 2023-02-22

### Fixed
- [package netstandard2.1 using PackageOutputPath](https://github.com/TheAngryByrd/IcedTasks/pull/21) Credits @thinkbeforecoding

## [0.5.2] - 2023-02-21 [YANKED]

### Changed
- [Using new SRTP helpers](https://github.com/TheAngryByrd/IcedTasks/pull/19) Credits @TheAngryByrd

## [0.5.1] - 2022-12-17

### Changed
- [Fixed Doc comments and changed StartAsTask to StartImmediateAsTask](https://github.com/TheAngryByrd/IcedTasks/pull/17) Credits @TheAngryByrd

## [0.5.0] - 2022-12-08

### Added
- [Adds BindReturn/MergeSources to allow for parallel computations using and!](https://github.com/TheAngryByrd/IcedTasks/pull/16) Credits @TheAngryByrd

## [0.5.0-beta001] - 2022-12-08

### Added
- [Adds BindReturn/MergeSources to allow for parallel computations using and!](https://github.com/TheAngryByrd/IcedTasks/pull/16) Credits @TheAngryByrd

## [0.4.0] - 2022-12-01

### Added
- [Adds ValueTask and CancellableValueTask](https://github.com/TheAngryByrd/IcedTasks/pull/15) Credits @TheAngryByrd

## [0.3.2] - 2022-11-30

### Changed
- [Refactor Binds to Source members](https://github.com/TheAngryByrd/IcedTasks/pull/12) Credits @TheAngryByrd
- [Expand TFMs to netstandard2.0 and 2.1](https://github.com/TheAngryByrd/IcedTasks/pull/13) Credits @TheAngryByrd
- [InlineIfLambda was just adding compile time without benefit](https://github.com/TheAngryByrd/IcedTasks/pull/14) Credits @TheAngryByrd

## [0.3.2-beta002] - 2022-11-30

### Changed

- [Refactor Binds to Source members](https://github.com/TheAngryByrd/IcedTasks/pull/12) Credits @TheAngryByrd
- [Expand TFMs to netstandard2.0 and 2.1](https://github.com/TheAngryByrd/IcedTasks/pull/13) Credits @TheAngryByrd
- [InlineIfLambda was just adding compile time without benefit](https://github.com/TheAngryByrd/IcedTasks/pull/14) Credits @TheAngryByrd

## [0.3.2-beta001] - 2022-11-30

### Changed
- [Refactor Binds to Source members](https://github.com/TheAngryByrd/IcedTasks/pull/12) Credits @TheAngryByrd

## [0.3.1] - 2022-11-27

### Changed
- [Test refactoring and docs](https://github.com/TheAngryByrd/IcedTasks/pull/11). Credits @TheAngryByrd

## [0.3.1-beta002] - 2022-11-27

### Changed
- [Test refactoring and docs](https://github.com/TheAngryByrd/IcedTasks/pull/11). Credits @TheAngryByrd

## [0.3.1-beta001] - 2022-11-27

### Changed
- [Test refactoring and docs](https://github.com/TheAngryByrd/IcedTasks/pull/11). Credits @TheAngryByrd

## [0.3.0] - 2022-11-08

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta007] - 2022-11-08

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta006] - 2022-11-08

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta005] - 2022-11-07

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta004] - 2022-11-07

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta003] - 2022-11-07

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta002] - 2022-11-07

### Fixed
- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed
- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.3.0-beta001] - 2022-11-06

### Fixed

- [Verifies upstream F# fix for task resumption code](https://github.com/TheAngryByrd/IcedTasks/issues/8)

### Changed

- [Updates to F# 7](https://github.com/TheAngryByrd/IcedTasks/issues/8)

## [0.2.0] - 2022-03-22

### Added

- [Adds parallelAsync computation expression](https://github.com/TheAngryByrd/IcedTasks/pull/7)

## [0.1.1] - 2022-03-07

### Changed

- Small memory performance improvement by changing how state machine was being copied
- Remove excess InlineIfLambda. This was causing excessive compile times without any performance benefits.

## [0.1.0] - 2022-03-06

### Added

- Adds ColdTask and CancellableTask

### Changed

- Removes excess namespaces, adds baseline to benchmarks
- Increased soeed and lowered memory usage of ColdTask and CancellableTask
- Build for netstandard2.0 and netstandard2.1

[Unreleased]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.12.0-beta004...HEAD
[0.12.0-beta004]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.10...v0.12.0-beta004
[0.12.0-beta003]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.10...v0.12.0-beta003
[0.12.0-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.10...v0.12.0-beta002
[0.12.0-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.10...v0.12.0-beta001
[0.11.10]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.9...v0.11.10
[0.11.10-beta004]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.9...v0.11.10-beta004
[0.11.10-beta003]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.9...v0.11.10-beta003
[0.11.10-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.9...v0.11.10-beta002
[0.11.10-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.9...v0.11.10-beta001
[0.11.9]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.8...v0.11.9
[0.11.9-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.8...v0.11.9-beta001
[0.11.8]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.7...v0.11.8
[0.11.7]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.6...v0.11.7
[0.11.6]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.5...v0.11.6
[0.11.5]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.4...v0.11.5
[0.11.4]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.3...v0.11.4
[0.11.3]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.2...v0.11.3
[0.11.2]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.0...v0.11.2
[0.11.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.11.0...v0.11.1
[0.11.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.10.2...v0.11.0
[0.10.2]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.10.0...v0.10.2
[0.10.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.10.0...v0.10.1
[0.10.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.9.2...v0.10.0
[0.9.2]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.9.1...v0.9.2
[0.9.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.9.0...v0.9.1
[0.9.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.5...v0.9.0
[0.8.5]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.4...v0.8.5
[0.8.5-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.4...v0.8.5-beta001
[0.8.5-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.4...v0.8.5-beta001
[0.8.4]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.3...v0.8.4
[0.8.3]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.2...v0.8.3
[0.8.2]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.0...v0.8.2
[0.8.2-beta003]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.0...v0.8.2-beta003
[0.8.2-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.0...v0.8.2-beta002
[0.8.2-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.0...v0.8.2-beta001
[0.8.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.8.0...v0.8.1
[0.8.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.7.1...v0.8.0
[0.7.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.7.0...v0.7.1
[0.7.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.4...v0.6.0
[0.6.0-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.4...v0.6.0-beta001
[0.5.4]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.3...v0.5.4
[0.5.4-beta004]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.3...v0.5.4-beta004
[0.5.4-beta003]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.3...v0.5.4-beta003
[0.5.4-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.3...v0.5.4-beta002
[0.5.4-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.3...v0.5.4-beta001
[0.5.3]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.2...v0.5.3
[0.5.2]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.1...v0.5.2
[0.5.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.5.0...v0.5.1
[0.5.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.4.0...v0.5.0
[0.5.0-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.4.0...v0.5.0-beta001
[0.4.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.2...v0.4.0
[0.3.2]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.1...v0.3.2
[0.3.2-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.1...v0.3.2-beta002
[0.3.2-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.1...v0.3.2-beta001
[0.3.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.0...v0.3.1
[0.3.1-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.0...v0.3.1-beta002
[0.3.1-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.3.0...v0.3.1-beta001
[0.3.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0
[0.3.0-beta007]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta007
[0.3.0-beta006]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta006
[0.3.0-beta005]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta005
[0.3.0-beta004]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta004
[0.3.0-beta003]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta003
[0.3.0-beta002]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta002
[0.3.0-beta001]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.2.0...v0.3.0-beta001
[0.2.0]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/TheAngryByrd/IcedTasks/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/TheAngryByrd/IcedTasks/releases/tag/v0.1.0
[0.1.0-beta004]: https://github.com/TheAngryByrd/IcedTasks/releases/tag/v0.1.0-beta004
[0.1.0-beta003]: https://github.com/TheAngryByrd/IcedTasks/releases/tag/v0.1.0-beta003
[0.1.0-beta002]: https://github.com/TheAngryByrd/IcedTasks/releases/tag/v0.1.0-beta002
[0.1.0-beta001]: https://github.com/TheAngryByrd/IcedTasks/releases/tag/v0.1.0-beta001
