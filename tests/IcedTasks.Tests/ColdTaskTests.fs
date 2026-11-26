namespace IcedTasks.Tests

open System
open Expecto
open System.Threading.Tasks
open IcedTasks

#if TEST_RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

module ColdTaskHelpers =
    let map (mapper: 'a -> 'b) (item: ColdTask<'a>) : ColdTask<'b> =
        coldTask {
            let! i = item
            return mapper i
        }

module ColdTaskTests =
    open System.Threading
    open System.Runtime.CompilerServices

    // These builders take the dynamic path in every build configuration: their Run calls
    // RunDynamic, which the inherited Run falls back to when it does not compile the state machine
    // statically. Unlike TaskDynamicBuilder they do not inline base.Run, so this file needs no
    // #nowarn "3511", which would hide static compilation failures of the other tests in it.
    type ColdTaskDynamicBuilder() =
        inherit ColdTaskBuilder()

        member _.Run(code) = ColdTaskBuilder.RunDynamic(code)

    type BackgroundColdTaskDynamicBuilder() =
        inherit BackgroundColdTaskBuilder()

        member _.Run(code) =
            BackgroundColdTaskBuilder.RunDynamic(code)

    let dColdTask = ColdTaskDynamicBuilder()
    let dBackgroundColdTask = BackgroundColdTaskDynamicBuilder()

    let builderTests =
        testList "ColdTaskBuilder" [
            testList "Return" [
                testCaseAsync "Simple Return"
                <| async {
                    let foo = coldTask { return "lol" }

                    let! result =
                        foo
                        |> Async.AwaitColdTask

                    Expect.equal result "lol" "Should be able to Return value"
                }
            ]
            testList "ReturnFrom" [
                testCaseAsync "Can ReturnFrom ColdTask"
                <| async {
                    let fooTask: ColdTask = fun () -> Task.CompletedTask
                    let outerTask = coldTask { return! fooTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom ColdTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask: ColdTask<_> = fun () -> Task.FromResult expected
                    let outerTask = coldTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected "Should be able to Return! value"
                }
                testCaseAsync "Can ReturnFrom Task"
                <| async {
                    let outerTask = coldTask { return! Task.CompletedTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom Task<T>"
                <| async {
                    let expected = "lol"
                    let outerTask = coldTask { return! Task.FromResult expected }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected "Should be able to Return! value"
                }


                testCaseAsync "Can ReturnFrom ValueTask"
                <| async {
                    let fooTask = ValueTask.CompletedTask

                    let outerTask = coldTask { return! fooTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask

                // Compiling is a sufficient Expect
                }
                testCaseAsync "Can ReturnFrom ValueTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = ValueTask.FromResult expected

                    let outerTask = coldTask { return! fooTask }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }


                testCaseAsync "Can ReturnFrom Cold ValueTask"
                <| async {
                    let fooTask = fun () -> ValueTask.CompletedTask

                    let outerTask = coldTask { return! fooTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask

                // Compiling is a sufficient Expect
                }
                testCaseAsync "Can ReturnFrom Cold ValueTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = fun () -> ValueTask.FromResult expected

                    let outerTask = coldTask { return! fooTask }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }

                testCaseAsync "Can ReturnFrom TaskLike"
                <| async {
                    let fooTask = Task.Yield()
                    let outerTask = coldTask { return! fooTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom cold TaskLike"
                <| async {
                    let fooTask = fun () -> Task.Yield()
                    let outerTask = coldTask { return! fooTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }
                testCaseAsync "Can ReturnFrom Async<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = async.Return expected
                    let outerTask = coldTask { return! fooTask }
                    use cts = new CancellationTokenSource()

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }
            ]

            testList "Binds" [
                testCaseAsync "Can Bind ColdTask"
                <| async {
                    let fooTask: ColdTask = fun () -> Task.CompletedTask
                    let outerTask = coldTask { do! fooTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is a sufficient Expect
                }
                testCaseAsync "Can Bind ColdTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask: ColdTask<_> = fun () -> Task.FromResult expected

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }
                testCaseAsync "Can Bind Task"
                <| async {
                    let outerTask = coldTask { do! Task.CompletedTask }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is a sufficient Expect
                }

                testCaseAsync "Can Bind Task<T>"
                <| async {
                    let expected = "lol"

                    let outerTask =
                        coldTask {
                            let! result = Task.FromResult expected
                            return result
                        }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }


                testCaseAsync "Can Bind ValueTask"
                <| async {
                    let fooTask = ValueTask.CompletedTask

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    do!
                        outerTask ()
                        |> Async.AwaitTask

                // Compiling is a sufficient Expect
                }
                testCaseAsync "Can Bind ValueTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = ValueTask.FromResult expected

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }


                testCaseAsync "Can Bind ColdValueTask"
                <| async {
                    let fooTask = fun () -> ValueTask.CompletedTask

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    do!
                        outerTask ()
                        |> Async.AwaitTask

                // Compiling is a sufficient Expect
                }
                testCaseAsync "Can Bind ColdValueTask<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = fun () -> ValueTask.FromResult expected

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }

                testCaseAsync "Can Bind cold TaskLike"
                <| async {
                    let fooTask = fun () -> Task.Yield()

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    do!
                        outerTask ()
                        |> Async.AwaitTask
                // Compiling is sufficient expect
                }

                testCaseAsync "Can Bind Async<T>"
                <| async {
                    let expected = "lol"
                    let fooTask = async.Return expected

                    let outerTask =
                        coldTask {
                            let! result = fooTask
                            return result
                        }

                    let! actual =
                        outerTask ()
                        |> Async.AwaitTask

                    Expect.equal actual expected ""
                }

            ]

            testList "Zero/Combine/Delay" [
                testCaseAsync "if statement"
                <| async {
                    let data = 42

                    let! actual =
                        coldTask {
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
                        coldTask {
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
                        coldTask {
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
                        coldTask {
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
                        coldTask {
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
                        coldTask {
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
                        coldTask {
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
                            do! Task.Yield()
                            failwith "boom"
                        }
                        |> ValueTask

                    do!
                        Expect.throwsTask<Exception>
                            (fun () ->
                                coldTask {
                                    use d = TestHelpers.makeAsyncDisposable (doDispose)
                                    return ()
                                }
                                |> fun c -> c ()
                            )
                            ""
                        |> Async.AwaitTask
                }


                testCaseAsync "use IAsyncDisposable async"
                <| async {
                    let data = 42
                    let mutable wasDisposed = false

                    let doDispose () =
                        task {
                            Expect.isFalse wasDisposed ""
                            do! Task.Yield()
                            wasDisposed <- true
                        }
                        |> ValueTask


                    let! actual =
                        coldTask {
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
                            do! Task.Yield()
                            wasDisposed <- true
                        }
                        |> ValueTask


                    let! actual =
                        coldTask {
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
                        coldTask {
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
                                coldTask {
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
                                coldTask {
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
                        coldTask {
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
                        coldTask {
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
                                coldTask {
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
                                coldTask {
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
                                coldTask {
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
                                coldTask {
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
                        coldTask {
                            for i = 1 to loops do
                                do! Task.CompletedTask
                                index <- i + i

                            return index
                        }

                    Expect.equal actual (loops * 2) "Every iteration must run"
                }
            ]

            testList "MergeSources" [
                testCaseAsync "and! 5"
                <| async {
                    let! actual =
                        coldTask {
                            let! a = fun () -> Task.FromResult 1
                            and! b = coldTask { return 2 }
                            and! _ = Task.Yield()
                            and! _ = ValueTask.CompletedTask
                            and! c = fun () -> ValueTask.FromResult(3)
                            return a + b + c
                        }

                    Expect.equal actual 6 ""

                }
            ]

            testList "Cold Semantics" [

                testCaseAsync "Task run immediately"
                <| async {
                    let mutable someValue = null
                    let foo = task { someValue <- "lol" }

                    do! Async.Sleep(100)

                    Expect.equal someValue "lol" ""
                }

                testCaseAsync "ColdTask are lazily evaluated"
                <| async {
                    let mutable someValue = null
                    let fooColdTask = coldTask { someValue <- "lol" }
                    do! Async.Sleep(100)
                    Expect.equal someValue null ""

                    let fooAsync =
                        fooColdTask
                        |> Async.AwaitColdTask

                    do! Async.Sleep(100)
                    Expect.equal someValue null ""

                    do! fooAsync

                    Expect.equal someValue "lol" ""
                }

                testCaseAsync "wont run immediately with binding innerTask"
                <| async {
                    let mutable someValue = null
                    let fooColdTask = coldTask { do! task { someValue <- "lol" } }
                    do! Async.Sleep(100)
                    Expect.equal someValue null ""

                    let fooAsync =
                        fooColdTask
                        |> Async.AwaitColdTask

                    do! Async.Sleep(100)
                    Expect.equal someValue null ""

                    do! fooAsync

                    Expect.equal someValue "lol" ""
                }

                testCaseAsync "Multi start task"
                <| async {
                    let values = ResizeArray<_>()
                    let someTask = task { values.Add("foo") }

                    do!
                        someTask
                        |> Async.AwaitTask

                    do!
                        someTask
                        |> Async.AwaitTask

                    Expect.hasLength values 1 ""
                }

                testCaseAsync "Multi start async"
                <| async {
                    let values = ResizeArray<_>()
                    let someTask = async { values.Add("foo") }
                    do! someTask
                    do! someTask
                    Expect.hasLength values 2 ""
                }

                testCaseAsync "Multi start coldTask"
                <| async {
                    let values = ResizeArray<_>()
                    let someTask = coldTask { values.Add("foo") }

                    do!
                        someTask
                        |> Async.AwaitColdTask

                    do!
                        someTask
                        |> Async.AwaitColdTask

                    Expect.hasLength values 2 ""
                }

                testCaseAsync "Multi start coldTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        coldTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start coldTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        coldTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start dynamic coldTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        dColdTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start dynamic coldTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        dColdTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start backgroundColdTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        backgroundColdTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start backgroundColdTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        backgroundColdTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start dynamic backgroundColdTask that suspends"
                <| MultiStart.sequential
                    (fun enter ->
                        dBackgroundColdTask {
                            let result = enter ()
                            do! Task.Yield()
                            return result
                        }
                    )
                    (fun work -> work ())

                testCaseAsync "Multi start dynamic backgroundColdTask while suspended"
                <| MultiStart.overlapping
                    (fun enter gate ->
                        dBackgroundColdTask {
                            let result = enter ()
                            do! gate
                            return result
                        }
                    )
                    (fun work -> work ())
            ]
        ]


    let asyncBuilderTests =
        testList "AsyncBuilder" [

            testCase "AsyncBuilder can Bind ColdTask<T>"
            <| fun () ->
                let innerTask = coldTask { return! coldTask { return "lol" } }

                let outerAsync =
                    async {
                        let! result = innerTask
                        return result
                    }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual "lol" ""


            testCase "AsyncBuilder can ReturnFrom ColdTask<T>"
            <| fun () ->
                let innerTask = coldTask { return! coldTask { return "lol" } }

                let outerAsync = async { return! innerTask }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual "lol" ""

            testCase "AsyncBuilder can Bind ColdTask"
            <| fun () ->
                let innerTask: ColdTask = fun () -> Task.CompletedTask

                let outerAsync =
                    async {
                        let! result = innerTask
                        return result
                    }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual () ""

            testCase "AsyncBuilder can ReturnFrom ColdTask"
            <| fun () ->
                let innerTask: ColdTask = fun () -> Task.CompletedTask

                let outerAsync = async { return! innerTask }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual () ""
        ]


    let asyncExBuilderTests =
        testList "AsyncExBuilder" [

            testCase "AsyncExBuilder can Bind ColdTask<T>"
            <| fun () ->
                let innerTask = coldTask { return! coldTask { return "lol" } }

                let outerAsync =
                    asyncEx {
                        let! result = innerTask
                        return result
                    }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual "lol" ""


            testCase "AsyncBuilder can ReturnFrom ColdTask<T>"
            <| fun () ->
                let innerTask = coldTask { return! coldTask { return "lol" } }

                let outerAsync = asyncEx { return! innerTask }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual "lol" ""

            testCase "AsyncBuilder can Bind ColdTask"
            <| fun () ->
                let innerTask: ColdTask = fun () -> Task.CompletedTask

                let outerAsync =
                    asyncEx {
                        let! result = innerTask
                        return result
                    }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual () ""

            testCase "AsyncBuilder can ReturnFrom ColdTask"
            <| fun () ->
                let innerTask: ColdTask = fun () -> Task.CompletedTask

                let outerAsync = asyncEx { return! innerTask }

                let actual = Async.RunSynchronously(outerAsync)
                Expect.equal actual () ""
        ]


    let taskBuilderTests =
        testList "TaskBuilder" [

            testCase "TaskBuilder can Bind ColdTask<T>"
            <| fun () ->
                let innerTask = coldTask { return! coldTask { return "lol" } }

                let outerAsync =
                    task {
                        let! result = innerTask
                        return result
                    }

                let actual = outerAsync.GetAwaiter().GetResult()
                Expect.equal actual "lol" ""


            testCase "TaskBuilder can ReturnFrom ColdTask<T>"
            <| fun () ->
                let innerTask = coldTask { return! coldTask { return "lol" } }

                let outerAsync = task { return! innerTask }

                let actual = outerAsync.GetAwaiter().GetResult()
                Expect.equal actual "lol" ""

            testCase "TaskBuilder can Bind ColdTask"
            <| fun () ->
                let innerTask: ColdTask = fun () -> Task.CompletedTask

                let outerAsync =
                    task {
                        let! result = innerTask
                        return result
                    }

                let actual = outerAsync.GetAwaiter().GetResult()
                Expect.equal actual () ""

            testCase "TaskBuilder can ReturnFrom ColdTask"
            <| fun () ->
                let innerTask: ColdTask = fun () -> Task.CompletedTask

                let outerAsync = task { return! innerTask }

                let actual = outerAsync.GetAwaiter().GetResult()
                Expect.equal actual () ""
        ]

    let functionTests =
        testList "functions" [
            testList "singleton" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = ColdTask.singleton "lol"

                    let! someTask = innerCall

                    Expect.equal "lol" someTask ""
                }
            ]
            testList "bind" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = coldTask { return "lol" }

                    let! someTask =
                        innerCall
                        |> ColdTask.bind (fun x -> coldTask { return x + "fooo" })

                    Expect.equal "lolfooo" someTask ""
                }
            ]
            testList "map" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = coldTask { return "lol" }

                    let! someTask =
                        innerCall
                        |> ColdTask.map (fun x -> x + "fooo")

                    Expect.equal "lolfooo" someTask ""
                }
            ]
            testList "apply" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = coldTask { return "lol" }
                    let applier = coldTask { return fun x -> x + "fooo" }

                    let! someTask =
                        innerCall
                        |> ColdTask.apply applier

                    Expect.equal "lolfooo" someTask ""
                }
            ]

            testList "zip" [
                testCaseAsync "Simple"
                <| async {
                    let leftCall = coldTask { return "lol" }
                    let rightCall = coldTask { return "fooo" }

                    let! someTask = ColdTask.zip leftCall rightCall

                    Expect.equal ("lol", "fooo") someTask ""
                }
            ]

            testList "parallelZip" [
                testCaseAsync "Simple"
                <| async {
                    let leftCall = coldTask { return "lol" }
                    let rightCall = coldTask { return "fooo" }

                    let! someTask = ColdTask.parallelZip leftCall rightCall

                    Expect.equal ("lol", "fooo") someTask ""
                }
            ]

            testList "ofUnit" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = fun ct -> Task.CompletedTask

                    let! someTask =
                        innerCall
                        |> ColdTask.ofUnit

                    Expect.equal () someTask ""
                }
            ]


            testList "toUnit" [
                testCaseAsync "Simple"
                <| async {
                    let innerCall = fun ct -> Task.FromResult "lol"

                    let! someTask =
                        innerCall
                        |> ColdTask.toUnit

                    Expect.equal () someTask ""
                }
            ]

        ]

    let private reused = InvalidOperationException("reused")

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private throwA () : int = raise reused

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private throwB () : int = raise reused

    let rec private failAt (site: unit -> int) depth : ColdTask<int> =
        coldTask {
            if depth = 0 then
                do! Task.Yield()
                return site ()
            else
                let! value = failAt site (depth - 1)
                return value + 1
        }

    /// Runs on a large stack, because a deep failure completes through a chain of inline continuations.
    let private failureTraceOf site depth =
        let trace = ref ""

        let thread =
            Thread(
                (fun () ->
                    try
                        (failAt site depth ()).GetAwaiter().GetResult()
                        |> ignore
                    with error ->
                        trace.Value <-
                            match error.StackTrace with
                            | null -> ""
                            | stackTrace -> stackTrace
                ),
                64
                * 1024
                * 1024
            )

        thread.Start()
        thread.Join()
        trace.Value

    let private failureTrace depth =
        failureTraceOf (fun () -> failwith "failure") depth

    let private frames (trace: string) = trace.Split(char 10).Length

    let recursionTests =
        testList "Recursion" [
            testCaseAsync "Non-tail recursion"
            <| async {
                let rec loop n =
                    coldTask {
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
            // Regression test for starting nested cold tasks immediately (not via return!/let!).
            // Previously this pattern could hang due to each ColdTask scheduling initial MoveNext on trampoline without linking.
            testCase "Immediate start nested recursion"
            <| fun () ->
                let rec foo (n: int) : ColdTask<int> =
                    coldTask {
                        if n = 0 then
                            return 42
                        else
                            let t: Task<int> = (foo (n - 1)) ()
                            let res = t.GetAwaiter().GetResult()
                            return res
                    }

                let root: Task<int> = (foo 100) ()
                let result = root.GetAwaiter().GetResult()
                Expect.equal result 42 "Immediate start recursion should complete without hanging"
            testCase "An inline resumption that bounces does not block the resuming code"
            <| fun () ->
                // SetResult resumes the waiter inline, while the trampoline of the outer start runs. The
                // waiter then recurses deep enough to bounce. If the bounces go to the outer trampoline,
                // only the end of the outer start drains them, so the blocking GetResult never returns.
                // When the stack is low, the TPL can also run a continuation on the thread pool, so the
                // test does not require that the waiter finishes before SetResult returns.
                let rec loop (n: int) : ColdTask<int> =
                    coldTask {
                        if n = 0 then
                            return 0
                        else
                            let! v = loop (n - 1)
                            return v + 1
                    }

                let depth = 100_000
                let mutable result = None

                // A new thread has no SynchronizationContext, so the starts can bounce.
                let thread =
                    Threading.Thread(fun () ->
                        let gate = TaskCompletionSource<unit>()

                        let waiter =
                            coldTask {
                                do! gate.Task
                                return! loop depth
                            }

                        let outer =
                            coldTask {
                                let pending = waiter ()
                                gate.SetResult()
                                return pending.GetAwaiter().GetResult()
                            }

                        result <- Some((outer ()).GetAwaiter().GetResult())
                    )

                thread.IsBackground <- true
                thread.Start()

                Expect.isTrue
                    (thread.Join(TimeSpan.FromSeconds 30.))
                    "The resuming code must not block"

                Expect.equal result (Some depth) "The waiter must return its result"
            testCase "A start from user code that bounces does not block its caller"
            <| fun () ->
                // The outer start calls the inner value as a function, while its own trampoline runs.
                // The inner code recurses deep enough to bounce. If the bounces go to the outer
                // trampoline, only the end of the outer start drains them, so the blocking GetResult
                // never returns.
                let rec loop (n: int) : ColdTask<int> =
                    coldTask {
                        if n = 0 then
                            return 0
                        else
                            let! v = loop (n - 1)
                            return v + 1
                    }

                let depth = 100_000
                let mutable result = None

                // A new thread has no SynchronizationContext, so the starts can bounce.
                let thread =
                    Threading.Thread(fun () ->
                        let outer =
                            coldTask {
                                let pending = (loop depth) ()
                                return pending.GetAwaiter().GetResult()
                            }

                        result <- Some((outer ()).GetAwaiter().GetResult())
                    )

                thread.IsBackground <- true
                thread.Start()

                Expect.isTrue (thread.Join(TimeSpan.FromSeconds 30.)) "The caller must not block"
                Expect.equal result (Some depth) "The start must return its result"
            testCase "A shallow failure keeps each frame in its stack trace"
            <| fun () ->
                let trace = failureTrace 6
                Expect.isGreaterThanOrEqual (frames trace) 7 "Each level should add a frame"
                Expect.isFalse (trace.Contains "ExceptionCache") "The cache should not run"
            testCase "A deep failure has a short stack trace"
            <| fun () ->
                Expect.isLessThan
                    (frames (failureTrace 1000))
                    500
                    "The trace should not grow with the depth"
            testCase "A reused exception reports each throw site"
            <| fun () ->
                for depth in
                    [
                        3
                        200
                    ] do
                    for i in 1..20 do
                        let site, name = if i % 2 = 0 then throwA, "throwA" else throwB, "throwB"

                        Expect.stringContains (failureTraceOf site depth) name "Wrong throw site"
            testCaseAsync "Mutual recursion ColdTask <-> CancellableTask (start cold)"
            <| async {
                let rec coldSide n : ColdTask<int> =
                    coldTask {
                        if n = 0 then
                            return 0
                        else
                            return!
                                cancellableSide (n - 1)
                                |> CancellableTask.toColdTask CancellationToken.None
                    }

                and cancellableSide n : CancellableTask<int> =
                    cancellableTask { if n = 0 then return 0 else return! coldSide (n - 1) }

                let depth = 40_000

                let! v =
                    coldSide depth
                    |> Async.AwaitColdTask

                Expect.equal v 0 "Value should propagate"
                use cts = new CancellationTokenSource()

                let! v2 =
                    cancellableSide depth cts.Token
                    |> Async.AwaitTask

                Expect.equal v2 0 "Value should propagate from cancellable start"
            }
            testCaseAsync "Mutual recursion ColdTask <-> CancellableTask with accumulation"
            <| async {
                let rec coldAcc n acc : ColdTask<int> =
                    coldTask {
                        if n = 0 then
                            return acc
                        else
                            return!
                                cancellableAcc (n - 1) (acc + 1)
                                |> CancellableTask.toColdTask CancellationToken.None
                    }

                and cancellableAcc n acc : CancellableTask<int> =
                    cancellableTask {
                        if n = 0 then
                            return acc
                        else
                            return! coldAcc (n - 1) (acc + 1)
                    }

                let depth = 25_000

                let! resCold =
                    coldAcc depth 0
                    |> Async.AwaitColdTask

                Expect.equal resCold (depth) "Accumulation should equal depth when starting cold"
                use cts = new CancellationTokenSource()

                let! resCanc =
                    cancellableAcc depth 0 cts.Token
                    |> Async.AwaitTask

                Expect.equal
                    resCanc
                    depth
                    "Accumulation should equal depth when starting cancellable"
            }
        ]

    let disposalOutcomeTests =
        testList "DisposeAsync outcome" [
            AsyncDisposalOutcome.useTests
                "coldTask"
                AsyncDisposalOutcome.Static
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    coldTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()
                    }
                    |> fun t -> t () :> Task
                )
            AsyncDisposalOutcome.useTests
                "coldTask"
                AsyncDisposalOutcome.Dynamic
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    dColdTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()
                    }
                    |> fun t -> t () :> Task
                )
            AsyncDisposalOutcome.useTests
                "backgroundColdTask"
                AsyncDisposalOutcome.Static
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    backgroundColdTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()
                    }
                    |> fun t -> t () :> Task
                )
            AsyncDisposalOutcome.useTests
                "backgroundColdTask"
                AsyncDisposalOutcome.Dynamic
                [
                    AsyncDisposalOutcome.BodyCompletes
                    AsyncDisposalOutcome.BodyThrows
                    AsyncDisposalOutcome.BodyAwaitsCanceledTask
                ]
                AsyncDisposalOutcome.taskExpectation
                (fun body cts resource ->
                    dBackgroundColdTask {
                        use _ = resource
                        AsyncDisposalOutcome.runBody body cts

                        if AsyncDisposalOutcome.awaitsCanceledTask body then
                            do! AsyncDisposalOutcome.canceledTask ()
                    }
                    |> fun t -> t () :> Task
                )
        ]

    [<Tests>]
    let coldTaskTests =
        testList "IcedTasks.ColdTask" [
            builderTests
            disposalOutcomeTests
            asyncBuilderTests
            asyncExBuilderTests
            taskBuilderTests
            functionTests
#if !TEST_RUNTIME_ASYNC
            // The runtime-async builders have no trampoline. A deep recursion overflows the stack.
            recursionTests
#endif
        ]
