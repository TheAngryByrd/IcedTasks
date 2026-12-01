namespace IcedTasks.Tests

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.Threading
open System.Threading.Tasks
open Expecto
open IcedTasks

#if TEST_RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

module CancellableTaskTailCallTests =

    let private largeStack =
        64
        * 1024
        * 1024

    let private smallStack =
        1024
        * 1024

    let private onThread (maxStackSize: int) (f: unit -> 'T) : 'T =
        let mutable result = Unchecked.defaultof<'T>
        let mutable error = None

        let thread =
            Thread(
                (fun () ->
                    try
                        result <- f ()
                    with e ->
                        error <- Some e
                ),
                maxStackSize
            )

        thread.Start()
        thread.Join()

        match error with
        | None -> result
        | Some e -> raise e

    let private resultOf (t: Task<'T>) = t.GetAwaiter().GetResult()

    let private exceptionOf (t: Task<'T>) : exn =
        try
            resultOf t
            |> ignore

            failwith "The task completed without an exception."
        with e ->
            e

    let rec private framesAt (n: int) : CancellableTask<int> =
        cancellableTask {
            if n = 0 then
                return StackTrace().FrameCount
            else
                return! framesAt (n - 1)
        }

    let private framesAt1000And5000 () =
        onThread
            largeStack
            (fun () ->
                resultOf (framesAt 1000 CancellationToken.None),
                resultOf (framesAt 5000 CancellationToken.None)
            )

    let private requireBoundedStack () =
        let shallow, deep = framesAt1000And5000 ()

        if
            deep
            - shallow
            >= 100
        then
            failtest
                $"The stack grows with depth ({shallow} and {deep} frames), so the deep run would overflow."

    let rec private sumTo (acc: int64) (n: int) : CancellableTask<int64> =
        cancellableTask {
            if n = 0 then
                return acc
            else
                return!
                    sumTo
                        (acc
                         + int64 n)
                        (n - 1)
        }

    let rec private isEven (n: int) : CancellableTask<bool> =
        cancellableTask { if n = 0 then return true else return! isOdd (n - 1) }

    and private isOdd (n: int) : CancellableTask<bool> =
        cancellableTask { if n = 0 then return false else return! isEven (n - 1) }

    let rec private yieldLoop (n: int) : CancellableTask<int> =
        cancellableTask {
            do! Task.Yield()

            if n = 0 then
                return 0
            else
                let! next = yieldLoop (n - 1)
                return next + 1
        }

    let rec private yieldTailLoop (acc: int) (n: int) : CancellableTask<int> =
        cancellableTask {
            do! Task.Yield()

            if n = 0 then
                return acc
            else
                return! yieldTailLoop (acc + 1) (n - 1)
        }

    let rec private curried (n: int) (ct: CancellationToken) : Task<int> =
        (cancellableTask { if n = 0 then return n else return! curried (n - 1) }) ct

    let rec private throwAt (n: int) : CancellableTask<int> =
        cancellableTask {
            if n = 0 then
                return failwith "boom"
            else
                return! throwAt (n - 1)
        }

    let rec private cancelAt (n: int) : CancellableTask<int> =
        cancellableTask {
            if n = 0 then
                return raise (OperationCanceledException("oce"))
            else
                return! cancelAt (n - 1)
        }

    let private saveThatFails (_: int) : CancellableTask<int> =
        cancellableTask {
            do! Task.Yield()
            return failwith "save failed"
        }

    let private handleThenSave (x: int) : CancellableTask<int> =
        cancellableTask {
            let y = x + 1
            return! saveThatFails y
        }

    let private traceLines (e: exn) =
        match e.StackTrace with
        | null -> 0
        | trace -> trace.Split('\n').Length

    let private local = AsyncLocal<string>()

    let private readLocal: CancellableTask<string> =
        cancellableTask { return local.Value }

    let private forwardLocal: CancellableTask<string> =
        cancellableTask { return! readLocal }

    type private QueueContext() =
        inherit SynchronizationContext()
        member val Posts = ConcurrentQueue<SendOrPostCallback * obj>()
        override this.Post(d, state) = this.Posts.Enqueue((d, state))

    let private plusOne (x: int) : CancellableTask<int> = cancellableTask { return x + 1 }

    let private stackTests =
        testList "Stack" [
            testCase "A tail chain has the same number of frames at depth 1000 and 5000"
            <| fun () ->
                let shallow, deep = framesAt1000And5000 ()

                Expect.isLessThan
                    (deep
                     - shallow)
                    100
                    $"Frames at depth 1000: {shallow}, at depth 5000: {deep}."

            testCase "Tail calls below the depth limit keep a frame for each level"
            <| fun () ->
                let low = 10
                let high = min 60 CancellableTaskTailCallDepth.Bind

                let lowFrames, highFrames =
                    onThread
                        largeStack
                        (fun () ->
                            resultOf (framesAt low CancellationToken.None),
                            resultOf (framesAt high CancellationToken.None)
                        )

                Expect.isGreaterThanOrEqual
                    (highFrames
                     - lowFrames)
                    (high - low)
                    $"Frames at depth {low}: {lowFrames}, at depth {high}: {highFrames}."

            testCase "A synchronous tail recursion of 1,000,000 levels completes on a 1 MB stack"
            <| fun () ->
                requireBoundedStack ()

                let sum =
                    onThread
                        smallStack
                        (fun () -> resultOf (sumTo 0L 1_000_000 CancellationToken.None))

                Expect.equal sum 500000500000L "The sum of 1 to 1,000,000"

            testCase "A mutual tail recursion of 1,000,001 levels completes on a 1 MB stack"
            <| fun () ->
                requireBoundedStack ()

                let even =
                    onThread
                        smallStack
                        (fun () -> resultOf (isEven 1_000_001 CancellationToken.None))

                Expect.isFalse even "1,000,001 is odd"

            testCaseAsync
                "An asynchronous tail loop of 10,000 levels returns the result of the last step"
            <| async {
                let! result =
                    yieldTailLoop 0 10_000 CancellationToken.None
                    |> Async.AwaitTask

                Expect.equal result 10_000 "The loop adds 1 at each level"
            }

            testCaseAsync "A non-tail recursive let! still completes"
            <| async {
                let! result =
                    yieldLoop 1_000 CancellationToken.None
                    |> Async.AwaitTask

                Expect.equal result 1_000 "The loop adds 1 at each level"
            }

            testCase "A curried callee returns the correct result"
            <| fun () ->
                let result =
                    onThread largeStack (fun () -> resultOf (curried 200 CancellationToken.None))

                Expect.equal result 0 "The last level returns 0"
        ]

    let private exceptionTests =
        testList "Exceptions" [
            testCase "An exception at depth 100 faults the task with the original exception"
            <| fun () ->
                let task = onThread largeStack (fun () -> throwAt 100 CancellationToken.None)
                let e = exceptionOf task
                Expect.isTrue task.IsFaulted "The task is faulted"
                Expect.equal e.Message "boom" "The original exception"

            testCase "An OperationCanceledException at depth 100 cancels the task"
            <| fun () ->
                let task = onThread largeStack (fun () -> cancelAt 100 CancellationToken.None)
                let e = exceptionOf task
                Expect.isTrue task.IsCanceled "The task is cancelled"
                Expect.equal e.Message "oce" "The original OperationCanceledException"

            testCase "A trace below the depth limit has a line for each level"
            <| fun () ->
                let depth = min 50 CancellableTaskTailCallDepth.Bind

                let e =
                    onThread
                        largeStack
                        (fun () -> exceptionOf (throwAt depth CancellationToken.None))

                Expect.isGreaterThanOrEqual
                    (traceLines e)
                    depth
                    $"Trace at depth {depth}:{Environment.NewLine}{e.StackTrace}"

            testCase "A trace above the depth limit stops at the depth limit"
            <| fun () ->
                let e =
                    onThread
                        largeStack
                        (fun () -> exceptionOf (throwAt 1000 CancellationToken.None))

                Expect.isLessThanOrEqual
                    (traceLines e)
                    (CancellableTaskTailCallDepth.Bind
                     + 10)
                    $"Trace at depth 1000:{Environment.NewLine}{e.StackTrace}"

            testCase "The trace of a short chain includes the caller"
            <| fun () ->
                let framesInThisFile (e: exn) =
                    (string e.StackTrace).Split('\n')
                    |> Array.takeWhile (fun line -> not (line.Contains "resultOf"))
                    |> Array.filter (fun line -> line.Contains "CancellableTaskTailCallTests")
                    |> Array.length

                let direct = exceptionOf (saveThatFails 1 CancellationToken.None)
                let throughCaller = exceptionOf (handleThenSave 1 CancellationToken.None)
                Expect.equal throughCaller.Message "save failed" "The original exception"

                Expect.isGreaterThan
                    (framesInThisFile throughCaller)
                    (framesInThisFile direct)
                    $"The trace through the caller has a frame for the caller:{Environment.NewLine}{throughCaller.StackTrace}"
        ]

    let private flowTests =
        testList "Flow" [
            testCase "A cancelled token stops the tail call before the callee runs"
            <| fun () ->
                let mutable calls = 0

                let callee: CancellableTask<int> =
                    cancellableTask {
                        calls <- calls + 1
                        return 1
                    }

                use cts = new CancellationTokenSource()

                let caller: CancellableTask<int> =
                    cancellableTask {
                        cts.Cancel()
                        return! callee
                    }

                let task = caller cts.Token

                exceptionOf task
                |> ignore

                Expect.isTrue task.IsCanceled "The task is cancelled"
                Expect.equal calls 0 "The callee does not run"

            testCase "The callee gets the token of the caller"
            <| fun () ->
                use cts = new CancellationTokenSource()

                let check: CancellableTask<bool> =
                    cancellableTask {
                        let! ct = CancellableTask.getCancellationToken ()
                        return ct = cts.Token
                    }

                let caller: CancellableTask<bool> = cancellableTask { return! check }
                Expect.isTrue (resultOf (caller cts.Token)) "Same token"

            testCase "An AsyncLocal value flows to the callee, and the caller keeps its own value"
            <| fun () ->
                let seen, after =
                    onThread
                        largeStack
                        (fun () ->
                            local.Value <- "outer"

                            let writer: CancellableTask<string> =
                                cancellableTask {
                                    local.Value <- "set"
                                    return! forwardLocal
                                }

                            let seen = resultOf (writer CancellationToken.None)
                            seen, local.Value
                        )

                Expect.equal seen "set" "The callee sees the value of the caller"
                Expect.equal after "outer" "The caller of the chain keeps its value"

            testCase "An AsyncLocal value set after an await flows to the callee"
            <| fun () ->
                let seen, after =
                    onThread
                        largeStack
                        (fun () ->
                            local.Value <- "outer"

                            let writer: CancellableTask<string> =
                                cancellableTask {
                                    do! Task.Yield()
                                    local.Value <- "resumed"
                                    return! forwardLocal
                                }

                            let seen = resultOf (writer CancellationToken.None)
                            seen, local.Value
                        )

                Expect.equal seen "resumed" "The callee sees the value of the caller"
                Expect.equal after "outer" "The caller of the chain keeps its value"

            testCase
                "A tail call after ConfigureAwait(false) does not post to the SynchronizationContext"
            <| fun () ->
                let completed, posts, result =
                    onThread
                        smallStack
                        (fun () ->
                            let context = QueueContext()
                            SynchronizationContext.SetSynchronizationContext context
                            let gate = TaskCompletionSource<int>()

                            let work: CancellableTask<int> =
                                cancellableTask {
                                    let! x = gate.Task.ConfigureAwait(false)
                                    return! plusOne x
                                }

                            let task = work CancellationToken.None

                            ThreadPool.QueueUserWorkItem(fun _ -> gate.SetResult 41)
                            |> ignore

                            let completed = task.Wait(TimeSpan.FromSeconds 30.)
                            completed, context.Posts.Count, (if completed then task.Result else -1)
                        )

                Expect.isTrue completed "The task completes while the thread blocks"
                Expect.equal posts 0 "No post to the SynchronizationContext"
                Expect.equal result 42 "The result of the callee"

            testCase "A tail return! of a plain function and of a Task returns their results"
            <| fun () ->
                let ofFunction: CancellableTask<int> =
                    cancellableTask { return! fun (_: CancellationToken) -> Task.FromResult 1 }

                let ofTask: CancellableTask<int> = cancellableTask { return! Task.FromResult 2 }
                Expect.equal (resultOf (ofFunction CancellationToken.None)) 1 "Plain function"
                Expect.equal (resultOf (ofTask CancellationToken.None)) 2 "Task"

            testCase "let! and and! of cancellable tasks still combine"
            <| fun () ->
                let work: CancellableTask<int> =
                    cancellableTask {
                        let! a = plusOne 1
                        and! b = plusOne 2
                        return a + b
                    }

                Expect.equal (resultOf (work CancellationToken.None)) 5 "2 + 3"
        ]

#if !TEST_RUNTIME_ASYNC
    let private dynamicTests =
        testList "Dynamic" [
            testCase "A dynamic tail recursion of 1,000,000 levels completes on a 1 MB stack"
            <| fun () ->
                let rec loop (n: int) : CancellableTask<int> =
                    if n = 0 then
                        cancellableTask { return 7 }
                    else
                        CancellableTaskBuilder.RunDynamic(
                            cancellableTask.Delay(fun () ->
                                cancellableTask.ReturnFromFinal(
                                    cancellableTask.Source(loop (n - 1))
                                )
                            )
                        )

                requireBoundedStack ()

                let result =
                    onThread smallStack (fun () -> resultOf (loop 1_000_000 CancellationToken.None))

                Expect.equal result 7 "The result of the last step"
        ]
#endif

    [<Tests>]
    let tailCallTests =
        testList "IcedTasks.CancellableTask tail calls" [
            stackTests
            exceptionTests
            flowTests
#if !TEST_RUNTIME_ASYNC
            dynamicTests
#endif
        ]
