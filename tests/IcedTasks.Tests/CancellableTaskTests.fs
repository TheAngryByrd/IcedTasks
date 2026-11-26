namespace IcedTasks.Tests

open System
open Expecto
open IcedTasks
open FSharp.Control
open System.Threading
open System.Threading.Tasks

#if TEST_RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

module CancellableTaskTests =
    open System.Collections.Concurrent
    open TimeProviderExtensions
    open System.Collections.Generic

    // These builders take the dynamic path in every build configuration: their Run calls
    // RunDynamic, which the inherited Run falls back to when it does not compile the state machine
    // statically. Unlike TaskDynamicBuilder they do not inline base.Run, so this file needs no
    // #nowarn "3511", which would hide static compilation failures of the other tests in it.
    type CancellableTaskDynamicBuilder() =
        inherit CancellableTaskBuilder()

        member _.Run(code) = CancellableTaskBuilder.RunDynamic(code)

    type BackgroundCancellableTaskDynamicBuilder() =
        inherit BackgroundCancellableTaskBuilder()

        member _.Run(code) =
            BackgroundCancellableTaskBuilder.RunDynamic(code)

    let dCancellableTask = CancellableTaskDynamicBuilder()
    let dBackgroundCancellableTask = BackgroundCancellableTaskDynamicBuilder()

    let builderTests =
        testList "CancellableTaskBuilder" [
            testList "Return" [
                testCaseAsync "Simple Return"
                <| async {
                    let foo = cancellableTask { return "lol" }

                    let! result =
                        foo
                        |> Async.AwaitCancellableTask

                    Expect.equal result "lol" "Should be able to Return value"
                }
            ]
            testList "ReturnFrom" [
                testCaseAsync "Can ReturnFrom CancellableTask"
                <| async {
                    let fooTask: CancellableTask = fun ct -> Task.CompletedTask
                    let outerTask = cancellableTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom CancellableTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask: CancellableTask<_> = fun ct -> Task.FromResult expected
                    let outerTask = cancellableTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected "Should be able to Return! value"
                }

                testCaseAsync "Can ReturnFrom Cancellable TaskLike"
                <| async {
                    let fooTask = fun (ct: CancellationToken) -> Task.Yield()
                    let outerTask = cancellableTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }

                testCaseAsync "Can ReturnFrom Task"
                <| async {
                    let outerTask = cancellableTask { return! Task.CompletedTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom Task<T>"
                <| async {
                    let expected = "lol"
                    let outerTask = cancellableTask { return! Task.FromResult expected }
                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected "Should be able to Return! value"
                }

                testCaseAsync "Can ReturnFrom TaskLike"
                <| async {
                    let fooTask = Task.Yield()
                    let outerTask = cancellableTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }

                testCaseAsync "Can ReturnFrom ColdTask"
                <| async {
                    let coldT: ColdTask = fun () -> Task.CompletedTask
                    let outerTask = cancellableTask { return! coldT }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }

                testCaseAsync "Can ReturnFrom ColdTask<T>"
                <| async {
                    let expected = "lol"
                    let coldT = coldTask { return expected }
                    let outerTask = cancellableTask { return! coldT }
                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected "Should be able to Return! value"
                }

                testCaseAsync "Can ReturnFrom cold TaskLike"
                <| async {
                    let fooTask = fun () -> Task.Yield()
                    let outerTask = cancellableTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom Async<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = async.Return expected
                    let outerTask = cancellableTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }
            ]

            testList "Binds" [
                testCaseAsync "Can Bind CancellableTask"
                <| async {
                    let fooTask: CancellableTask = fun ct -> Task.CompletedTask
                    let outerTask = cancellableTask { do! fooTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is a sufficient Expect
                }
                testCaseAsync "Can Bind CancellableTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask: CancellableTask<_> = fun ct -> Task.FromResult expected

                    let outerTask =
                        cancellableTask {
                            let! result = fooTask
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }
                testCaseAsync "Can Bind Cancellable TaskLike"
                <| async {
                    let fooTask = fun (ct: CancellationToken) -> Task.Yield()

                    let outerTask =
                        cancellableValueTask {
                            let! result = fooTask
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitValueTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can Bind Task"
                <| async {
                    let outerTask = cancellableTask { do! Task.CompletedTask }
                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is a sufficient Expect
                }

                testCaseAsync "Can Bind Task<T>"
                <| async {
                    let expected = "lol"

                    let outerTask =
                        cancellableTask {
                            let! result = Task.FromResult expected
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }

                testCaseAsync "Can Bind ColdTask<T>"
                <| async {
                    let expected = "lol"

                    let coldT = coldTask { return expected }

                    let outerTask =
                        cancellableTask {
                            let! result = coldT
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }

                testCaseAsync "Can Bind ColdTask"
                <| async {

                    let coldT: ColdTask = fun () -> Task.CompletedTask

                    let outerTask =
                        cancellableTask {
                            let! result = coldT
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is a sufficient Expect
                }

                testCaseAsync "Can Bind cold TaskLike"
                <| async {
                    let fooTask = fun () -> Task.Yield()

                    let outerTask =
                        cancellableTask {
                            let! result = fooTask
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    do!
                        outerTask cts.Token
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }

                testCaseAsync "Can Bind Async<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = async.Return expected

                    let outerTask =
                        cancellableTask {
                            let! result = fooTask
                            return result
                        }

                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }


                testCaseAsync "Can Bind Type inference"
                <| async {
                    let expected = "lol"

                    let outerTask fooTask =
                        cancellableTask {
                            let! result = fooTask
                            return result
                        }

                    let! actual =
                        outerTask (fun ct -> Task.FromResult expected)
                        |> Async.AwaitCancellableTask

                    Expect.equal actual expected ""
                }

            ]

            testList "Zero/Combine/Delay" [
                testCaseAsync "if statement"
                <| async {
                    let data = 42

                    let! actual =
                        cancellableTask {
                            let result = data

                            if true then
                                ()

                            return result
                        }

                    Expect.equal actual data "Zero/Combine/Delay should work"
                }
            ]

            testList "TryWith" [
                testCaseAsync "try with"
                <| async {
                    let data = 42

                    let! actual =
                        cancellableTask {
                            let data = data

                            try
                                ()
                            with _ ->
                                ()

                            return data
                        }

                    Expect.equal actual data "TryWith should work"
                }
            ]

            testList "TryFinally" [
                testCaseAsync "try finally"
                <| async {
                    let data = 42

                    let! actual =
                        cancellableTask {
                            let data = data

                            try
                                ()
                            finally
                                ()

                            return data
                        }

                    Expect.equal actual data "TryFinally should work"
                }
            ]

            testList "Using" [
                testCaseAsync "use IDisposable"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false
                    let doDispose () = wasDisposed <- true

                    let! actual =
                        cancellableTask {
                            use d = TestHelpers.makeDisposable (doDispose)
                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                    Expect.isTrue wasDisposed ""
                }
                testCaseAsync "use! IDisposable"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false
                    let doDispose () = wasDisposed <- true

                    let! actual =
                        cancellableTask {
                            use! d =
                                TestHelpers.makeDisposable (doDispose)
                                |> async.Return

                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                    Expect.isTrue wasDisposed ""
                }


                testCaseAsync "use IAsyncDisposable sync"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false

                    let doDispose () =
                        wasDisposed <- true
                        ValueTask.CompletedTask

                    let! actual =
                        cancellableTask {
                            use d = TestHelpers.makeAsyncDisposable (doDispose)

                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                    Expect.isTrue wasDisposed ""
                }
                testCaseAsync "use! IAsyncDisposable sync"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false

                    let doDispose () =
                        wasDisposed <- true
                        ValueTask.CompletedTask

                    let! actual =
                        cancellableTask {
                            use! d =
                                TestHelpers.makeAsyncDisposable (doDispose)
                                |> async.Return

                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                    Expect.isTrue wasDisposed ""
                }


                testCaseAsync "use IAsyncDisposable propagate exception"
                <| async {

                    let doDispose () =
                        task {
                            do! Task.Delay(15)
                            failwith "boom"
                        }
                        |> ValueTask

                    do!
                        Expect.throwsTask<Exception>
                            (fun () ->
                                cancellableTask {
                                    use d = TestHelpers.makeAsyncDisposable (doDispose)
                                    return ()
                                }
                                |> fun c -> c CancellationToken.None
                            )
                            ""
                        |> Async.AwaitTask
                }


                testCaseAsync "use IAsyncDisposable cancelled"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false

                    let timeProvider = ManualTimeProvider()
                    let timeProvider2 = ManualTimeProvider()

                    let doDispose () =
                        task {
                            do! timeProvider2.Delay(TimeSpan.FromMilliseconds(15.))

                            wasDisposed <- true
                        }
                        |> ValueTask


                    let actor data =
                        cancellableTask {
                            use d = TestHelpers.makeAsyncDisposable (doDispose)
                            do! fun ct -> timeProvider.Delay(TimeSpan.FromMilliseconds(200.), ct)
                            return ()
                        }

                    use cts =
                        timeProvider.CreateCancellationTokenSource(TimeSpan.FromMilliseconds(100.))

                    let inProgress = actor data cts.Token

                    Expect.isFalse wasDisposed "Dispose before cancellation"

                    do!
                        timeProvider.ForwardTimeAsync(TimeSpan.FromMilliseconds(100.), 2)
                        |> Async.AwaitTask


                    Expect.isFalse wasDisposed "Dispose after cancellation"


                    do!
                        timeProvider2.ForwardTimeAsync(TimeSpan.FromMilliseconds(15.), 1)
                        |> Async.AwaitTask

                    do!
                        timeProvider.ForwardTimeAsync(TimeSpan.FromMilliseconds(200.), 0)
                        |> Async.AwaitTask

                    do!
                        Expect.CancellationRequested inProgress
                        |> Async.AwaitTask


                    Expect.isTrue wasDisposed "Dispose after completion"

                }


                testCaseAsync "use IAsyncDisposable async"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false

                    let doDispose () =
                        task {
                            Expect.isFalse wasDisposed ""
                            do! Task.Delay(15)
                            wasDisposed <- true
                        }
                        |> ValueTask


                    let! actual =
                        cancellableTask {
                            use d = TestHelpers.makeAsyncDisposable (doDispose)
                            Expect.isFalse wasDisposed ""

                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                    Expect.isTrue wasDisposed ""
                }
                testCaseAsync "use! IAsyncDisposable async"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false

                    let doDispose () =
                        task {
                            Expect.isFalse wasDisposed ""
                            do! Task.Delay(15)
                            wasDisposed <- true
                        }
                        |> ValueTask


                    let! actual =
                        cancellableTask {
                            use! d =
                                TestHelpers.makeAsyncDisposable (doDispose)
                                |> async.Return

                            Expect.isFalse wasDisposed ""

                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                    Expect.isTrue wasDisposed ""
                }

                testCaseAsync "null"
                <| async {
                    let data = 42

                    let! actual =
                        cancellableTask {
                            use d = null
                            return data
                        }

                    Expect.equal actual data "Should be able to use use"
                }
            ]

            testList "While" [
                yield!
                    [
                        10
                        10000
                        1000000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"while to {loops}"
                        <| async {
                            let mutable index = 0

                            let! actual =
                                cancellableTask {
                                    while index < loops do
                                        index <- index + 1

                                    return index
                                }

                            Expect.equal actual loops "Should be ok"
                        }
                    )


                yield!
                    [
                        10
                        10000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"while bind to {loops}"
                        <| async {
                            let mutable index = 0

                            let! actual =
                                cancellableTask {
                                    while index < loops do
                                        do! Task.Yield()
                                        index <- index + 1

                                    return index
                                }

                            Expect.equal actual loops "Should be ok"
                        }
                    )

                testCaseAsync "while bind to 100000 completes synchronously"
                <| async {
                    let loops = 100000

                    let mutable index = 0

                    let! actual =
                        cancellableTask {
                            while index < loops do
                                do! Task.CompletedTask
                                index <- index + 1

                            return index
                        }

                    Expect.equal actual loops "Should be ok"
                }
            ]


            testList "For" [

                testCaseAsync "for gives each element to the body in order"
                <| async {
                    let seen = ResizeArray<int>()

                    let! actual =
                        cancellableTask {
                            for i in
                                [
                                    3
                                    1
                                    2
                                ] do
                                seen.Add i

                            return seen.Count
                        }

                    Expect.equal actual 3 "The body must run once for each element"

                    Expect.equal
                        (List.ofSeq seen)
                        [
                            3
                            1
                            2
                        ]
                        "The body must get the elements in order"
                }

                testCaseAsync "IAsyncEnumerable for gives each element to the body in order"
                <| async {
                    let seen = ResizeArray<int>()

                    let items: IAsyncEnumerable<int> =
                        AsyncEnumerable.AsyncEnumerable(
                            [
                                3
                                1
                                2
                            ],
                            Func<_, _>(cancellableValueTask { do! Task.Yield() })
                        )

                    let! actual =
                        cancellableTask {
                            for (i: int) in items do
                                seen.Add i

                            return seen.Count
                        }

                    Expect.equal actual 3 "The body must run once for each element"

                    Expect.equal
                        (List.ofSeq seen)
                        [
                            3
                            1
                            2
                        ]
                        "The body must get the elements in order"
                }

                yield!
                    [
                        10
                        10000
                        1000000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"for in {loops}"
                        <| async {
                            let mutable index = 0
                            let mutable runs = 0

                            let! actual =
                                cancellableTask {
                                    for i in seq { 1..loops } do
                                        runs <- runs + 1
                                        index <- i + i

                                    return index
                                }

                            Expect.equal actual (loops * 2) "The last element must reach the body"
                            Expect.equal runs loops "The body must run once for each element"
                        }
                    )


                yield!
                    [
                        10
                        10000
                        1000000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"for to {loops}"
                        <| async {
                            let mutable index = 0
                            let mutable runs = 0

                            let! actual =
                                cancellableTask {
                                    for i = 1 to loops do
                                        runs <- runs + 1
                                        index <- i + i

                                    return index
                                }

                            Expect.equal actual (loops * 2) "The last element must reach the body"
                            Expect.equal runs loops "The body must run once for each element"
                        }
                    )

                yield!
                    [
                        10
                        10000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"for bind in {loops}"
                        <| async {
                            let mutable index = 0
                            let mutable runs = 0

                            let! actual =
                                cancellableTask {
                                    for i in seq { 1..loops } do
                                        do! Task.Yield()
                                        runs <- runs + 1
                                        index <- i + i

                                    return index
                                }

                            Expect.equal actual (loops * 2) "The last element must reach the body"
                            Expect.equal runs loops "The body must run once for each element"
                        }
                    )


                yield!
                    [
                        10
                        10000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"for bind to {loops}"
                        <| async {
                            let mutable index = 0
                            let mutable runs = 0

                            let! actual =
                                cancellableTask {
                                    for i = 1 to loops do
                                        do! Task.Yield()
                                        runs <- runs + 1
                                        index <- i + i

                                    return index
                                }

                            Expect.equal actual (loops * 2) "The last element must reach the body"
                            Expect.equal runs loops "The body must run once for each element"
                        }
                    )

                testCaseAsync "for bind to 100000 completes synchronously"
                <| async {
                    let loops = 100000

                    let mutable index = 0

                    let! actual =
                        cancellableTask {
                            for i = 1 to loops do
                                do! Task.CompletedTask
                                index <- i + i

                            return index
                        }

                    Expect.equal actual (loops * 2) "Every iteration must run"
                }

                yield!
                    [
                        10
                        10000
                    ]
                    |> List.map (fun loops ->
                        testCaseAsync $"IAsyncEnumerable for in {loops}"
                        <| async {
                            let mutable index = 0
                            let mutable runs = 0

                            let asyncSeq: IAsyncEnumerable<_> =
                                AsyncEnumerable.forXtoY
                                    0
                                    loops
                                    (cancellableValueTask { do! Task.Yield() })

                            let! actual =
                                cancellableTask {
                                    for (i: int) in asyncSeq do
                                        do! Task.Yield()
                                        runs <- runs + 1
                                        index <- i + i

                                    return index
                                }
                                |> Async.AwaitCancellableTask

                            Expect.equal actual (loops * 2) "The last element must reach the body"
                            Expect.equal runs (loops + 1) "The body must run once for each element"
                        }
                    )

                testCaseAsync "IAsyncEnumerable for in 100000 completes synchronously"
                <| async {
                    let loops = 100000

                    let mutable index = 0

                    let asyncSeq: IAsyncEnumerable<_> =
                        AsyncEnumerable.forXtoY
                            0
                            loops
                            (cancellableValueTask { do! Task.CompletedTask })

                    let! actual =
                        cancellableTask {
                            for (i: int) in asyncSeq do
                                do! Task.CompletedTask
                                index <- i + i

                            return index
                        }
                        |> Async.AwaitCancellableTask

                    Expect.equal actual (loops * 2) "Every iteration must run"
                }
                // https://github.com/fsprojects/FSharp.Control.TaskSeq/issues/179
                testCaseAsync "IAsyncEnumerable cancellation"
                <| async {

                    do!
                        Expect.CancellationRequested(
                            cancellableTask {

                                let mutable index = 0
                                let loops = 10

                                let asyncSeq: IAsyncEnumerable<_> =
                                    AsyncEnumerable.forXtoY
                                        0
                                        loops
                                        (cancellableValueTask { do! Task.Yield() })

                                use cts = new CancellationTokenSource()

                                let actual =
                                    cancellableTask {
                                        for (i: int) in asyncSeq do
                                            do! Task.Yield()

                                            if index >= 5 then
                                                cts.Cancel()

                                            index <- index + 1
                                    }

                                do! actual cts.Token
                            }
                        )
                }


                testCaseAsync "IAsyncEnumerator receives CancellationToken"
                <| async {

                    do!
                        cancellableTask {

                            let mutable index = 0
                            let loops = 10

                            let asyncSeq =
                                AsyncEnumerable.forXtoY
                                    0
                                    loops
                                    (cancellableValueTask { do! Task.Yield() })

                            use cts = new CancellationTokenSource()

                            let actual =
                                cancellableTask {
                                    for (i: int) in asyncSeq do
                                        do! Task.Yield()
                                        index <- index + 1
                                }

                            do! actual cts.Token

                            Expect.equal
                                asyncSeq.LastEnumerator.Value.CancellationToken
                                cts.Token
                                ""
                        }
                }
#if TEST_NETSTANDARD2_1 || TEST_NET6_0_OR_GREATER
                testCaseAsync "TaskSeq receives CancellationToken"
                <| async {

                    do!
                        cancellableTask {

                            let loops = 1

                            let mutable CancellationToken = CancellationToken.None

                            let asyncSeq =
                                taskSeq {
                                    for i in 0..loops do
                                        do!
                                            cancellableTask {
                                                let! ct = CancellableTask.getCancellationToken ()
                                                CancellationToken <- ct
                                            }

                                        yield ()
                                }

                            use cts = new CancellationTokenSource()

                            let actual =
                                cancellableTask {
                                    for i in asyncSeq do
                                        do! Task.Yield()
                                }

                            do! actual cts.Token

                            Expect.equal CancellationToken cts.Token ""
                        }
                }
#endif
            ]
            testList "MergeSources" [

                testCaseAsync "and! cancellableTask x cancellableTask"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = cancellableTask { return 1 }
                            and! b = cancellableTask { return 2 }
                            return a + b
                        }

                    Expect.equal actual 3 ""
                }

                testCaseAsync "and! cancellableTask x task"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = cancellableTask { return 1 }
                            and! b = task { return 2 }
                            return a + b
                        }

                    Expect.equal actual 3 ""
                }

                testCaseAsync "and! task x cancellableTask"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = task { return 1 }
                            and! b = cancellableTask { return 2 }
                            return a + b
                        }

                    Expect.equal actual 3 ""
                }

                testCaseAsync "and! task x task"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = task { return 1 }
                            and! b = task { return 2 }
                            return a + b
                        }

                    Expect.equal actual 3 ""
                }

                testCaseAsync "and! awaitableT x awaitableT"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = valueTask { return 1 }
                            and! b = valueTask { return 2 }
                            return a + b
                        }

                    Expect.equal actual 3 ""
                }

                testCaseAsync "and! awaitableT x awaitableUnit"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = valueTask { return 2 }
                            and! _ = Task.Yield()
                            return a
                        }

                    Expect.equal actual 2 ""
                }

                testCaseAsync "and! awaitableUnit x awaitableT "
                <| async {
                    let! actual =
                        cancellableTask {
                            let! _ = Task.Yield()
                            and! a = valueTask { return 2 }
                            return a
                        }

                    Expect.equal actual 2 ""
                }

                testCaseAsync "and! 6 random"
                <| async {
                    let! actual =
                        cancellableTask {
                            let! a = cancellableTask { return 1 }
                            and! b = coldTask { return 2 }
                            and! _ = Task.Yield()
                            and! _ = ValueTask.CompletedTask
                            and! c = fun () -> ValueTask.FromResult(3)
                            return a + b + c
                        }

                    Expect.equal actual 6 ""
                }

            ]
            testSequencedGroup "MergeSourcesParallel - cancellableTask"
            <| testList "MergeSourcesParallel" [
                testPropertyWithConfig Expecto.fsCheckConfig "parallelism"
                <| fun () ->
                    asyncEx {
                        let! ct = Async.CancellationToken
                        let sequencedList = ResizeArray<_>()
                        let parallelList = ResizeArray<_>()

                        let fakeWork id yieldTimes (l: ResizeArray<_>) =
                            cancellableTask {
                                lock l (fun () -> l.Add(id))
                                do! Task.yieldMany yieldTimes
                                let dt = DateTimeOffset.UtcNow
                                lock l (fun () -> l.Add(id))
                                return dt
                            }

                        // Have earlier tasks take longer to complete
                        // so we can see if they are sequenced or not
                        let fakeWork1 = fakeWork 1 10000
                        let fakeWork2 = fakeWork 2 750
                        let fakeWork3 = fakeWork 3 500
                        let fakeWork4 = fakeWork 4 250
                        let fakeWork5 = fakeWork 5 100
                        let fakeWork6 = fakeWork 6 1

                        let! sequenced =
                            cancellableTask {
                                let! a = fakeWork1 sequencedList
                                let! b = fakeWork2 sequencedList
                                let! c = fakeWork3 sequencedList
                                let! d = fakeWork4 sequencedList
                                let! e = fakeWork5 sequencedList
                                let! f = fakeWork6 sequencedList

                                return [
                                    a
                                    b
                                    c
                                    d
                                    e
                                    f
                                ]
                            }

                        let started = ref 0

                        let allStarted =
                            TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)

                        let gatedWork id (l: ResizeArray<_>) =
                            cancellableTask {
                                lock l (fun () -> l.Add(id))

                                if
                                    System.Threading.Interlocked.Increment(&started.contents) = 6
                                then
                                    allStarted.TrySetResult()
                                    |> ignore

                                do! allStarted.Task.WaitAsync(TimeSpan.FromSeconds 10.)
                                let dt = DateTimeOffset.UtcNow
                                lock l (fun () -> l.Add(id))
                                return dt
                            }

                        let executeParallel =
                            cancellableTask {
                                parallelList.Clear()
                                let! a = gatedWork 1 parallelList
                                and! b = gatedWork 2 parallelList
                                and! c = gatedWork 3 parallelList
                                and! d = gatedWork 4 parallelList
                                and! e = gatedWork 5 parallelList
                                and! f = gatedWork 6 parallelList

                                return [
                                    a
                                    b
                                    c
                                    d
                                    e
                                    f
                                ]
                            }

                        let sequencedEntrances =
                            sequencedList
                            |> Seq.toList

                        let parallelEntrances () =
                            parallelList
                            |> Seq.toList

                        let sequencedAlwaysOrdered =
                            sequencedEntrances = [
                                    1
                                    1
                                    2
                                    2
                                    3
                                    3
                                    4
                                    4
                                    5
                                    5
                                    6
                                    6
                                ]

                        let! allStartedFirst =
                            cancellableTask {
                                let! _ = executeParallel

                                let starts =
                                    parallelEntrances ()
                                    |> List.truncate 6
                                    |> List.distinct

                                return List.length starts = 6
                            }

                        return
                            sequencedAlwaysOrdered
                            && allStartedFirst
                    }
                    |> Async.RunSynchronously
            ]

            testList "Cancellation Semantics" [

                testCaseAsync "Simple Cancellation"
                <| async {
                    do!
                        Expect.CancellationRequested(
                            cancellableTask {

                                let foo = cancellableTask { return "lol" }
                                use cts = new CancellationTokenSource()
                                cts.Cancel()
                                let! result = foo cts.Token
                                Expect.equal result "lol" ""
                            }
                        )
                }

                testCaseAsync "CancellableTasks are lazily evaluated"
                <| async {

                    let mutable someValue = null

                    do!
                        Expect.CancellationRequested(
                            cancellableTask {
                                let fooColdTask = cancellableTask { someValue <- "lol" }
                                do! Async.Sleep(100)
                                Expect.equal someValue null ""
                                use cts = new CancellationTokenSource()
                                cts.Cancel()
                                let fooAsync = fooColdTask cts.Token
                                do! Async.Sleep(100)
                                Expect.equal someValue null ""

                                do! fooAsync

                                Expect.equal someValue "lol" ""
                            }
                        )

                    Expect.equal someValue null ""
                }

                testCaseAsync
                    "Can extract context's CancellationToken via CancellableTask.getCancellationToken"
                <| async {
                    let fooTask =
                        cancellableTask {
                            let! ct = CancellableTask.getCancellationToken ()
                            return ct
                        }

                    use cts = new CancellationTokenSource()

                    let! result =
                        fooTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal result cts.Token ""
                }

                testCaseAsync
                    "Can extract context's CancellationToken via CancellableTask.getCancellationToken in a deeply nested CE"
                <| async {
                    let timeProvider = ManualTimeProvider()

                    do!
                        Expect.CancellationRequested(
                            cancellableTask {
                                let fooTask =
                                    cancellableTask {
                                        return!
                                            cancellableTask {
                                                do!
                                                    cancellableTask {
                                                        let! ct =
                                                            CancellableTask.getCancellationToken ()

                                                        do!
                                                            timeProvider.Delay(
                                                                TimeSpan.FromMilliseconds(1000.),
                                                                ct
                                                            )
                                                    }
                                            }
                                    }

                                use cts =
                                    timeProvider.CreateCancellationTokenSource(
                                        TimeSpan.FromMilliseconds(100.)
                                    )

                                let runningTask = fooTask cts.Token
                                do! timeProvider.ForwardTimeAsync(TimeSpan.FromMilliseconds(50.), 2)
                                Expect.isFalse runningTask.IsCanceled ""
                                do! timeProvider.ForwardTimeAsync(TimeSpan.FromMilliseconds(50.), 2)
                                do! runningTask
                            }
                        )

                }

                testCaseAsync "pass along CancellationToken to async bind"
                <| async {

                    let fooTask =
                        cancellableTask {
                            let! result =
                                async {
                                    let! ct = Async.CancellationToken
                                    return ct
                                }

                            return result
                        }

                    use cts = new CancellationTokenSource()

                    let! passedCT =
                        fooTask cts.Token
                        |> Async.AwaitTask

                    Expect.equal passedCT cts.Token ""
                }


                testCase
                    "CancellationToken flows from Async<unit> to CancellableTask<T> via Async.AwaitCancellableTask"
                <| fun () ->
                    let innerTask =
                        cancellableTask { return! CancellableTask.getCancellationToken () }

                    let outerAsync =
                        async {
                            return!
                                innerTask
                                |> Async.AwaitCancellableTask
                        }

                    use cts = new CancellationTokenSource()
                    let actual = Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                    Expect.equal actual cts.Token ""

                testCase
                    "CancellationToken flows from Async<unit> to CancellableTask via Async.AwaitCancellableTask"
                <| fun () ->
                    let mutable actual = CancellationToken.None
                    let innerTask: CancellableTask = fun ct -> task { actual <- ct } :> Task

                    let outerAsync =
                        async {
                            return!
                                innerTask
                                |> Async.AwaitCancellableTask
                        }

                    use cts = new CancellationTokenSource()
                    Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                    Expect.equal actual cts.Token ""

            ]

            testList "Multi Start" [

                testCaseAsync "Multi start cancellableTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        cancellableTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start cancellableTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        cancellableTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start dynamic cancellableTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        dCancellableTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start dynamic cancellableTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        dCancellableTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start backgroundCancellableTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        backgroundCancellableTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start backgroundCancellableTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        backgroundCancellableTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start dynamic backgroundCancellableTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        dBackgroundCancellableTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)

                testCaseAsync "Multi start dynamic backgroundCancellableTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        dBackgroundCancellableTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work CancellationToken.None)
            ]
        ]

    let asyncBuilderTests =
        testList "AsyncBuilder" [

            testCase "AsyncBuilder can Bind CancellableTask<T>"
            <| fun () ->
                let innerTask = cancellableTask { return! CancellableTask.getCancellationToken () }

                let outerAsync =
                    async {
                        let! result = innerTask
                        return result
                    }

                use cts = new CancellationTokenSource()
                let actual = Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""


            testCase "AsyncBuilder can ReturnFrom CancellableTask<T>"
            <| fun () ->
                let innerTask = cancellableTask { return! CancellableTask.getCancellationToken () }
                let outerAsync = async { return! innerTask }

                use cts = new CancellationTokenSource()
                let actual = Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""


            testCase "AsyncBuilder can Bind CancellableTask"
            <| fun () ->
                let mutable actual = CancellationToken.None
                let innerTask: CancellableTask = fun ct -> task { actual <- ct } :> Task
                let outerAsync = async { do! innerTask }

                use cts = new CancellationTokenSource()
                Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""

            testCase "AsyncBuilder can ReturnFrom CancellableTask"
            <| fun () ->
                let mutable actual = CancellationToken.None
                let innerTask: CancellableTask = fun ct -> task { actual <- ct } :> Task
                let outerAsync = async { return! innerTask }

                use cts = new CancellationTokenSource()
                Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""
        ]


    let asyncExBuilderTests =
        testList "AsyncExBuilder" [

            testCase "AsyncExBuilder can Bind CancellableTask<T>"
            <| fun () ->
                let innerTask = cancellableTask { return! CancellableTask.getCancellationToken () }

                let outerAsync =
                    asyncEx {
                        let! result = innerTask
                        return result
                    }

                use cts = new CancellationTokenSource()
                let actual = Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""


            testCase "AsyncBuilder can ReturnFrom CancellableTask<T>"
            <| fun () ->
                let innerTask = cancellableTask { return! CancellableTask.getCancellationToken () }
                let outerAsync = asyncEx { return! innerTask }

                use cts = new CancellationTokenSource()
                let actual = Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""


            testCase "AsyncBuilder can Bind CancellableTask"
            <| fun () ->
                let mutable actual = CancellationToken.None
                let innerTask: CancellableTask = fun ct -> task { actual <- ct } :> Task
                let outerAsync = asyncEx { do! innerTask }

                use cts = new CancellationTokenSource()
                Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""

            testCase "AsyncBuilder can ReturnFrom CancellableTask"
            <| fun () ->
                let mutable actual = CancellationToken.None
                let innerTask: CancellableTask = fun ct -> task { actual <- ct } :> Task
                let outerAsync = asyncEx { return! innerTask }

                use cts = new CancellationTokenSource()
                Async.RunSynchronously(outerAsync, cancellationToken = cts.Token)
                Expect.equal actual cts.Token ""
        ]


    /// Runs 100 tasks that each await one fake-clock delay through `run`, advances the clock once per
    /// batch of `batchSize`, and checks that no more than one batch has completed after each advance.
    let expectRunsInBatches
        batchSize
        (run: CancellableTask<int> list -> CancellableTask<int array>)
        =
        async {
            let pauseTime = TimeSpan.FromSeconds 15.
            let items = [ 1..100 ]
            let times = ConcurrentDictionary<int, DateTimeOffset>()
            let timeProvider = ManualTimeProvider()

            let tasks =
                items
                |> List.map (fun i ->
                    cancellableTask {
                        do! fun ct -> timeProvider.Delay(pauseTime, ct)

                        times.TryAdd(i, timeProvider.GetUtcNow())
                        |> ignore

                        return i + 1
                    }
                )

            let! ct = Async.CancellationToken
            let result = run tasks ct

            let batches =
                (items.Length
                 + batchSize
                 - 1)
                / batchSize

            for batch in 1..batches do
                let started =
                    min
                        (batch
                         * batchSize)
                        items.Length

                let pending =
                    started
                    - (batch - 1)
                      * batchSize

                do!
                    timeProvider.ForwardTimeAsync(pauseTime, pending)
                    |> Async.AwaitTask

                Expect.isLessThanOrEqual (Seq.length times) started ""

            let! result =
                result
                |> Async.AwaitTask

            Expect.equal (Seq.length times) items.Length ""

            Expect.equal
                result
                (items
                 |> List.map (fun i -> i + 1)
                 |> List.toArray)
                ""
        }

    let functionTests =
        testList "functions" [
            testList "singleton" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = CancellableTask.singleton "lol"

                    let! someTask = innerCall

                    Expect.equal "lol" someTask ""
                }
            ]
            testList "bind" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = cancellableTask { return "lol" }

                    let! someTask =
                        innerCall
                        |> CancellableTask.bind (fun x -> cancellableTask { return x + "fooo" })

                    Expect.equal "lolfooo" someTask ""
                }
            ]
            testList "map" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = cancellableTask { return "lol" }

                    let! someTask =
                        innerCall
                        |> CancellableTask.map (fun x -> x + "fooo")

                    Expect.equal "lolfooo" someTask ""
                }
            ]
            testList "apply" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = cancellableTask { return "lol" }
                    let applier = cancellableTask { return fun x -> x + "fooo" }

                    let! someTask =
                        innerCall
                        |> CancellableTask.apply applier

                    Expect.equal "lolfooo" someTask ""
                }
            ]

            testList "zip" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = cancellableTask { return "fooo" }
                    let innerCall2 = cancellableTask { return "lol" }

                    let! someTask =
                        innerCall
                        |> CancellableTask.zip innerCall2

                    Expect.equal ("lol", "fooo") someTask ""
                }
            ]

            testList "parZip" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = cancellableTask { return "fooo" }
                    let innerCall2 = cancellableTask { return "lol" }

                    let! someTask =
                        innerCall
                        |> CancellableTask.parallelZip innerCall2

                    Expect.equal ("lol", "fooo") someTask ""
                }
            ]

            testList "ofUnit" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = fun ct -> Task.CompletedTask

                    let! someTask =
                        innerCall
                        |> CancellableTask.ofUnit

                    Expect.equal () someTask ""
                }
            ]


            testList "toUnit" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = fun ct -> Task.FromResult "lol"

                    let! someTask =
                        innerCall
                        |> CancellableTask.toUnit

                    Expect.equal () someTask ""
                }
            ]


            testList "whenAll" [
                testCaseAsync "Simple"
                <| async {
                    let items = [ 1..100 ]
                    let times = ConcurrentDictionary<int, DateTimeOffset>()
                    let timeProvider = ManualTimeProvider()

                    let tasks =
                        items
                        |> List.map (fun i ->
                            cancellableTask {
                                do! fun ct -> timeProvider.Delay(TimeSpan.FromSeconds(15.), ct)

                                times.TryAdd(i, timeProvider.GetUtcNow())
                                |> ignore

                                return i + 1
                            }
                        )

                    let! ct = Async.CancellationToken
                    let result = CancellableTask.whenAll tasks ct

                    do!
                        timeProvider.ForwardTimeAsync(TimeSpan.FromSeconds(15.), items.Length)
                        |> Async.AwaitTask

                    let! result =
                        result
                        |> Async.AwaitTask

                    Expect.equal
                        result
                        (items
                         |> List.map (fun i -> i + 1)
                         |> List.toArray)
                        ""

                    times
                    |> Seq.iter (fun (KeyValue(k, v)) ->
                        Expect.equal v (timeProvider.GetUtcNow()) ""
                    )
                }
            ]

            testList "whenAllThrottled" [
                testCaseAsync "Simple"
                <| expectRunsInBatches 3 (CancellableTask.whenAllThrottled 3)
            ]

            testList "sequential" [
                testCaseAsync "Simple"
                <| expectRunsInBatches 1 CancellableTask.sequential
            ]

        ]

    let recursionTests =
        testList "Recursion" [
            testCaseAsync "Non-tail recursion"
            <| async {
                let rec loop n =
                    cancellableTask {
                        try
                            try
                                // if n % 1000 = 0 then printfn $"in loop at {n}"

                                if n = 42 then
                                    failwith "boom"

                                if n <= 0 then return 0 else return! loop (n - 1)
                            finally
                                () // if n % 1000 = 0 then printfn $"finally at {n}"
                        with exn when n = 10_000 ->
                            //printfn $"caught {exn.Message} at {n}"
                            return 55
                    }

                let! result = loop 100_000
                Expect.equal result 55 ""
            }
            testCaseAsync "toColdTask gives its token to the cancellable task"
            <| async {
                use cts = new CancellationTokenSource()

                let getToken: CancellableTask<CancellationToken> =
                    cancellableTask {
                        let! ct = CancellableTask.getCancellationToken ()
                        return ct
                    }

                let cold =
                    getToken
                    |> CancellableTask.toColdTask cts.Token

                let! direct =
                    cold ()
                    |> Async.AwaitTask

                let! bound =
                    coldTask {
                        let! ct = cold
                        return ct
                    }
                    |> Async.AwaitColdTask

                Expect.equal direct cts.Token "A start from user code should use the token"
                Expect.equal bound cts.Token "A bind should use the token"
            }
            testCaseAsync "Mutual recursion CancellableTask <-> ColdTask (start cancellable)"
            <| async {

                // Track cancellation tokens flowing through the cancellable side
                let calls = System.Collections.Concurrent.ConcurrentBag<int * CancellationToken>()

                let rec evenC n : CancellableTask<bool> =
                    cancellableTask {
                        let! ct = CancellableTask.getCancellationToken ()
                        calls.Add(n, ct)

                        if n = 0 then return true else return! oddCold (n - 1)
                    }

                and oddCold n : ColdTask<bool> =
                    coldTask {
                        if n = 0 then
                            return false
                        else
                            return!
                                evenC (n - 1)
                                |> CancellableTask.toColdTask CancellationToken.None
                    }

                use cts = new CancellationTokenSource()
                let depth = 10_000 // ensure enough iterations to assert trampoline stack safety

                let! result =
                    evenC depth cts.Token
                    |> Async.AwaitTask

                Expect.isTrue result "Should compute parity correctly (even)"

                let captured =
                    calls
                    |> Seq.map snd
                    |> Seq.toList

                Expect.isTrue
                    (captured
                     |> List.contains cts.Token)
                    "Root token should be captured at least once"

                Expect.isTrue
                    (captured
                     |> List.forall (fun ct ->
                         ct = cts.Token
                         || ct = CancellationToken.None
                     ))
                    "Tokens should be either the root token or CancellationToken.None after ColdTask boundary"
            }
            testCaseAsync "Mutual recursion ColdTask <-> CancellableTask (start cold)"
            <| async {

                let rec coldStart n : ColdTask<int> =
                    coldTask {
                        if n = 0 then
                            return 1
                        else
                            let! v =
                                cancellablePart (n - 1)
                                |> CancellableTask.toColdTask CancellationToken.None

                            return v + 1
                    }

                and cancellablePart n : CancellableTask<int> =
                    cancellableTask {
                        if n = 0 then
                            return 1
                        else
                            let! v = coldStart (n - 1)
                            return v + 1
                    }

                use cts = new CancellationTokenSource()
                let depth = 10_000 // increase to 10k to verify no stack overflow

                let! result =
                    coldStart depth
                    |> Async.AwaitColdTask

                Expect.equal result (depth + 1) "Should accumulate correctly across builders"

                let! result2 =
                    cancellablePart depth cts.Token
                    |> Async.AwaitTask

                Expect.equal
                    result2
                    (depth + 1)
                    "Should accumulate correctly when starting from cancellable side"
            }
        ]

    let disposalOutcomeTests =
        testList "DisposeAsync outcome" [
            AsyncDisposalOutcome.tests
                "cancellableTask"
                AsyncDisposalOutcome.Static
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyCancels
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    cancellableTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()

                        do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
                (fun body cts items ->
                    cancellableTask {
                        for _ in items do
                            AsyncDisposalOutcome.runBody body cts

                            if AsyncDisposalOutcome.awaitsCanceledTask body then
                                do! AsyncDisposalOutcome.canceledTask ()

                            do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
            AsyncDisposalOutcome.tests
                "cancellableTask"
                AsyncDisposalOutcome.Dynamic
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyCancels
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    dCancellableTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()

                        do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
                (fun body cts items ->
                    dCancellableTask {
                        for _ in items do
                            AsyncDisposalOutcome.runBody body cts

                            if AsyncDisposalOutcome.awaitsCanceledTask body then
                                do! AsyncDisposalOutcome.canceledTask ()

                            do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
            AsyncDisposalOutcome.tests
                "backgroundCancellableTask"
                AsyncDisposalOutcome.Static
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyCancels
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    backgroundCancellableTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()

                        do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
                (fun body cts items ->
                    backgroundCancellableTask {
                        for _ in items do
                            AsyncDisposalOutcome.runBody body cts

                            if AsyncDisposalOutcome.awaitsCanceledTask body then
                                do! AsyncDisposalOutcome.canceledTask ()

                            do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
            AsyncDisposalOutcome.tests
                "backgroundCancellableTask"
                AsyncDisposalOutcome.Dynamic
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyCancels
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    dBackgroundCancellableTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()

                        do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
                (fun body cts items ->
                    dBackgroundCancellableTask {
                        for _ in items do
                            AsyncDisposalOutcome.runBody body cts

                            if AsyncDisposalOutcome.awaitsCanceledTask body then
                                do! AsyncDisposalOutcome.canceledTask ()

                            do! Task.CompletedTask
                    }
                    |> fun t -> t cts.Token :> Task
                )
        ]

    [<Tests>]
    let cancellationTaskTests =
        testList "IcedTasks.CancellableTask" [
            builderTests
            disposalOutcomeTests
            asyncBuilderTests
            asyncExBuilderTests
            functionTests
#if !TEST_RUNTIME_ASYNC
            // The runtime-async builders have no trampoline. A deep recursion overflows the stack.
            recursionTests
#endif
        ]
