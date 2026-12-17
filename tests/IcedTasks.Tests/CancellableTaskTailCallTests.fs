namespace IcedTasks.Tests

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Diagnostics
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks
open Expecto
open IcedTasks

#if TEST_RUNTIME_ASYNC
open Microsoft.FSharp.Core.CompilerServices.StateMachineHelpers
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

    let private deadline = TimeSpan.FromMinutes 2.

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
                maxStackSize,
                IsBackground = true
            )

        thread.Start()

        if not (thread.Join deadline) then
            failtest $"The test thread did not finish in {deadline}."

        match error with
        | None -> result
        | Some e -> raise e

    let private resultOf (t: Task<'T>) = TestHelpers.resultWithin deadline t

    let private exceptionOf (t: Task<'T>) : exn =
        let error =
            try
                resultOf t
                |> ignore

                None
            with e when
                t.IsFaulted
                || t.IsCanceled ->
                Some e

        match error with
        | Some e -> e
        | None -> failtest "The task completed without an exception."

    /// The tests below assume that the default limit or a limit near it is in effect.
    let private requireLimitBetween (low: int) (high: int) =
        let limit = CancellableTaskTailCallDepth.Bind

        if
            limit < low
            || limit > high
        then
            skiptest $"The tail-call depth limit is {limit}, outside {low} to {high}."

    let private beyondLimit () =
        requireLimitBetween 20 100_000

        CancellableTaskTailCallDepth.Bind
        + 20

    let rec private framesAt (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            if n = 0 then
                return StackTrace().FrameCount
            else
                return! framesAt (n - 1)
        }

    let private frameGrowth (frames: int -> int) =
        let shallow, deep = onThread largeStack (fun () -> frames 1000, frames 5000)

        shallow,
        deep,
        deep
        - shallow

    let private requireBoundedStack (frames: int -> int) =
        let shallow, deep, growth = frameGrowth frames

        if
            growth
            >= 100
        then
            failtest
                $"The stack grows by {growth} frames from depth 1000 to 5000 ({shallow} to {deep})."

    let private staticFrames n =
        resultOf (framesAt n CancellationToken.None)

    let rec private sumTo (acc: int64) (n: int) : CancellableTask<int64> =
        tailCallCancellableTask {
            if n = 0 then
                return acc
            else
                return!
                    sumTo
                        (acc
                         + int64 n)
                        (n - 1)
        }

    /// A tail loop in which each step first binds a synchronous tail chain that passes the depth limit.
    let rec private framesAfterInnerChain (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            let! _ =
                sumTo
                    0L
                    (CancellableTaskTailCallDepth.Bind
                     + 20)

            if n = 0 then
                return StackTrace().FrameCount
            else
                return! framesAfterInnerChain (n - 1)
        }

    /// A tail loop in which each step starts a computation and does not await it.
    let rec private framesAfterStart (start: unit -> Task) (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            start ()
            |> ignore

            if n = 0 then
                return StackTrace().FrameCount
            else
                return! framesAfterStart start (n - 1)
        }

    [<Struct; NoEquality; NoComparison>]
    type InlineResumeAwaiter =
        member _.IsCompleted = false
        member _.GetResult() = 1

        interface ICriticalNotifyCompletion with
            member _.OnCompleted(continuation) = continuation.Invoke()
            member _.UnsafeOnCompleted(continuation) = continuation.Invoke()

    [<Struct; NoEquality; NoComparison>]
    type InlineResume =
        member _.GetAwaiter() = InlineResumeAwaiter()

    let rec private inlineResumeLoop (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            let! one = InlineResume()

            if n = 0 then
                return one
            else
                return! inlineResumeLoop (n - 1)
        }

    [<Struct; NoEquality; NoComparison>]
    type ForeignResumeAwaiter(register: Action -> unit) =
        member _.IsCompleted = false
        member _.GetResult() = 1

        interface ICriticalNotifyCompletion with
            member _.OnCompleted(continuation) = register continuation
            member _.UnsafeOnCompleted(continuation) = register continuation

    [<Struct; NoEquality; NoComparison>]
    type ForeignResume(register: Action -> unit) =
        member _.GetAwaiter() = ForeignResumeAwaiter(register)

    let rec private isEven (n: int) : CancellableTask<bool> =
        tailCallCancellableTask { if n = 0 then return true else return! isOdd (n - 1) }

    and private isOdd (n: int) : CancellableTask<bool> =
        tailCallCancellableTask { if n = 0 then return false else return! isEven (n - 1) }

    let rec private yieldLoop (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            do! Task.Yield()

            if n = 0 then
                return 0
            else
                let! next = yieldLoop (n - 1)
                return next + 1
        }

    let rec private yieldTailLoop (acc: int) (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            do! Task.Yield()

            if n = 0 then
                return acc
            else
                return! yieldTailLoop (acc + 1) (n - 1)
        }

    let rec private curried (n: int) (ct: CancellationToken) : Task<int> =
        (tailCallCancellableTask { if n = 0 then return n else return! curried (n - 1) }) ct

    let rec private throwAt (error: exn) (n: int) : CancellableTask<int> =
        tailCallCancellableTask {
            if n = 0 then
                return raise error
            else
                return! throwAt error (n - 1)
        }

    let private saveThatFails (_: int) : CancellableTask<int> =
        tailCallCancellableTask {
            do! Task.Yield()
            return failwith "save failed"
        }

    let private handleThenSave (x: int) : CancellableTask<int> =
        tailCallCancellableTask {
            let y = x + 1
            return! saveThatFails y
        }

    let private traceLines (e: exn) =
        match e.StackTrace with
        | null -> 0
        | trace -> trace.Split('\n').Length

    let private local = AsyncLocal<string>()

    type private QueueContext() =
        inherit SynchronizationContext()
        member val Posts = ConcurrentQueue<SendOrPostCallback * obj>()
        override this.Post(d, state) = this.Posts.Enqueue((d, state))

    /// Runs posted callbacks on the thread that calls RunUntilComplete.
    type private PumpContext() =
        inherit SynchronizationContext()
        let queue = new BlockingCollection<(unit -> unit)>()
        override this.Post(d, state) = queue.Add(fun () -> d.Invoke state)

        member this.RunUntilComplete(task: Task) =
            task.ContinueWith(fun (_: Task) -> queue.Add ignore)
            |> ignore

            while not task.IsCompleted do
                let mutable work = ignore

                if not (queue.TryTake(&work, deadline)) then
                    failtest $"No work was posted in {deadline}."

                work ()

    let private plusOne (x: int) : CancellableTask<int> =
        tailCallCancellableTask { return x + 1 }

    /// A chain of n tail calls that runs change in the step that has n = changeAt, then returns! last.
    let rec private chain
        (n: int)
        (changeAt: int)
        (change: unit -> unit)
        (last: CancellableTask<'T>)
        : CancellableTask<'T> =
        tailCallCancellableTask {
            if n = 0 then
                return! last
            else
                if n = changeAt then
                    change ()

                return! chain (n - 1) changeAt change last
        }

    /// A chain of n tail calls in which the step that has n = changeAt awaits a yield, then runs change.
    let rec private chainWithYield
        (n: int)
        (changeAt: int)
        (change: unit -> unit)
        (last: CancellableTask<'T>)
        : CancellableTask<'T> =
        tailCallCancellableTask {
            if n = 0 then
                return! last
            else
                if n = changeAt then
                    do! Task.Yield()
                    change ()

                return! chainWithYield (n - 1) changeAt change last
        }

    let private checkForeignResume () =
        Expect.equal CancellableTaskTailCallDepth.Bind 0 "Both chains hand over immediately."
        use timeout = new CancellationTokenSource(deadline)
        use other = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token)
        let marker = AsyncLocal<string>()
        let depth = 5000
        let foreign = ResizeArray<Task<int>>()
        let mutable active = 0
        let mutable resumed = 0
        let mutable nested = false
        let mutable deferred = false

        let register (continuation: Action) =
            let last: CancellableTask<int> =
                tailCallCancellableTask {
                    let! ct = CancellableTask.getCancellationToken ()
                    Expect.equal ct other.Token "The foreign step has its own token."
                    Expect.equal marker.Value "foreign" "The foreign step has its own context."
                    active <- active + 1

                    if active > 1 then
                        nested <- true

                    continuation.Invoke()

                    Expect.equal
                        marker.Value
                        "foreign"
                        "The continuation restores the foreign context."

                    if resumed < depth then
                        deferred <- true

                    active <- active - 1
                    return 123
                }

            foreign.Add(chain 1 1 (fun () -> marker.Value <- "foreign") last other.Token)

        let rec loop n : CancellableTask<int> =
            tailCallCancellableTask {
                let! ct = CancellableTask.getCancellationToken ()
                Expect.equal ct timeout.Token "The owner keeps its token."
                Expect.equal marker.Value "owner" "The owner keeps its context."

                if n = 0 then
                    return 456
                else
                    let! one = ForeignResume(register)

                    if active > 0 then
                        resumed <-
                            resumed
                            + 1

                    return! loop (n - one)
            }

        let result =
            resultOf (chain 1 1 (fun () -> marker.Value <- "owner") (loop depth) timeout.Token)

        Expect.equal resumed depth "Every continuation runs in a different active chain."

        Expect.isTrue nested "A step with stack space starts its callee inside the foreign chain."

        Expect.isTrue
            deferred
            "A foreign step returns before the original chain finishes its resumptions."

        Expect.equal result 456 "The original chain returns its own result."
        Expect.equal foreign.Count depth "Each await starts one foreign chain."

        for work in foreign do
            Expect.equal (resultOf work) 123 "The foreign chain returns its own result."

    let private checkStackGuard () =
        Expect.equal
            CancellableTaskTailCallDepth.Bind
            Int32.MaxValue
            "Only the stack guard applies."

        let mutable firstLow = -1
        let mutable before = 0

        let rec loop n : CancellableTask<int> =
            tailCallCancellableTask {
                if
                    firstLow < 0
                    && not (CancellableTaskTailCallDepth.HasStackRoom())
                then
                    firstLow <- n

                if
                    firstLow
                    >= 0
                    && n = firstLow
                           + 3
                then
                    before <- StackTrace().FrameCount

                if
                    firstLow
                    >= 0
                    && n = firstLow
                           + 11
                then
                    return StackTrace().FrameCount
                elif n = 100_000 then
                    return -1
                else
                    return! loop (n + 1)
            }

        let work = loop 0
#if TEST_RUNTIME_ASYNC
        Expect.isTrue (box work :? RuntimeTailCallable<int>) "Exercise the runtime driver."
#else
        Expect.isTrue (box work :? TailCallableCancellableTask<int>) "Exercise the state machine."
#endif
        let after = resultOf (work CancellationToken.None)
        Expect.isGreaterThan firstLow 0 "The chain reaches the stack guard after binding."
        Expect.isGreaterThan before 0 "The first sample follows the hand-over."
        Expect.isGreaterThan after 0 "The final step returns its frame count."

        Expect.isLessThan
            (after
             - before)
            8
            $"Frames after eight more calls: {before} to {after}."

    let private checkCallbackFlow suppressed =
        Expect.equal CancellableTaskTailCallDepth.Bind 0 "The step hands over immediately."
        use timeout = new CancellationTokenSource(deadline)
        let thread = Environment.CurrentManagedThreadId
        let context = QueueContext()
        let previous = SynchronizationContext.Current
        let mutable observed = None
        let mutable readMarker = Func<int>(fun () -> -1)

        let snapshot () =
            Object.ReferenceEquals(SynchronizationContext.Current, context),
            ExecutionContext.IsFlowSuppressed()

        let marker =
            AsyncLocal<int>(fun change ->
                if
                    change.ThreadContextChanged
                    && change.PreviousValue = 0
                    && change.CurrentValue = 7
                    && Environment.CurrentManagedThreadId = thread
                    && observed.IsNone
                then
                    let state = snapshot ()

                    let queued =
                        try
                            Task.Run<int>(readMarker, timeout.Token)
                        with e ->
                            Task.FromException<int>(e)

                    observed <- Some(state, queued)
            )

        readMarker <- Func<int>(fun () -> marker.Value)

        let last =
            tailCallCancellableTask { return observed.IsSome, snapshot (), marker.Value }

        let step =
            tailCallCancellableTask {
                SynchronizationContext.SetSynchronizationContext context

                if suppressed then
                    ExecutionContext.SuppressFlow()
                    |> ignore

                marker.Value <- 7
                return! last
            }

        try
            let ran, callee, value = resultOf (chain 0 -1 ignore step timeout.Token)

            match observed with
            | None -> failtest "No context change from 0 to 7 on the hand-over thread."
            | Some(callback, queued) ->
                let flowed = resultOf queued
                Expect.isTrue ran "The callback runs before the callee."
                Expect.equal callback (true, suppressed) "Context and suppression in the callback"
                Expect.equal callee (true, suppressed) "Context and suppression in the callee"
                Expect.equal value 7 "The callee sees the step's marker."
                Expect.equal flowed (if suppressed then 0 else 7) "Flow to work from the callback"

            Expect.equal marker.Value 0 "The caller keeps its marker."
            Expect.isFalse (ExecutionContext.IsFlowSuppressed()) "The caller keeps flow enabled."

            Expect.isTrue
                (Object.ReferenceEquals(SynchronizationContext.Current, previous))
                "The caller keeps its synchronization context."
        finally
            timeout.Cancel()
            SynchronizationContext.SetSynchronizationContext previous

            if ExecutionContext.IsFlowSuppressed() then
                ExecutionContext.RestoreFlow()

    let private checkCallbackOrder depth =
        let observe tail (makeLast: (unit -> bool) -> CancellableTask<bool>) =
            let mutable restored = false

            let marker =
                AsyncLocal<int>(fun change ->
                    if
                        change.ThreadContextChanged
                        && change.PreviousValue = 1
                        && change.CurrentValue = 0
                    then
                        restored <- true
                )

            let last = makeLast (fun () -> restored)

            let step =
                tailCallCancellableTask {
                    marker.Value <- 1

                    if tail then
                        return! last
                    else
                        let! value = last
                        return value
                }

            resultOf (chain depth -1 ignore step CancellationToken.None)

        let same read =
            tailCallCancellableTask { return read () }

        Expect.isTrue (observe true same) "The loop starts the callee after the callback"
        Expect.isFalse (observe false same) "A normal bind starts the callee before the callback"

#if NET11_0_OR_GREATER
        let other read =
#if TEST_RUNTIME_ASYNC
            IcedTasks.CancellableTasks.CancellableTaskBuilder.tailCallCancellableTask {
                return read ()
            }
#else
            IcedTasks.Polyfill.RuntimeTask.RuntimeCancellableTasks.tailCallCancellableTask {
                return read ()
            }
#endif
        Expect.isFalse
            (observe true other)
            "A call across builders starts the callee before the callback"
#endif

#if !TEST_RUNTIME_ASYNC
    let private gatedStep dynamic (gate: Task<int>) (target: obj) (last: CancellableTask<int>) =
        if dynamic then
            TailCallCancellableTaskBuilder.RunDynamic(
                tailCallCancellableTask.Bind(
                    (fun (_: CancellationToken) -> gate.GetAwaiter()),
                    fun _ ->
                        GC.KeepAlive target
                        tailCallCancellableTask.ReturnFromFinal(tailCallCancellableTask.Source last)
                )
            )
        else
            tailCallCancellableTask {
                let! _ = gate
                GC.KeepAlive target
                return! last
            }

    let private checkCallerCleanup dynamic =
        let finish = TaskCompletionSource<int>()

        let work, weak =
            onThread
                largeStack
                (fun () ->
                    let target = obj ()
                    let gate = TaskCompletionSource<int>()
                    let last = tailCallCancellableTask { return! finish.Task }
                    let work = gatedStep dynamic gate.Task target last CancellationToken.None
                    gate.SetResult 1
                    Expect.isFalse work.IsCompleted "The first step must wait for the last step"
                    work, WeakReference target
                )

        finish.SetResult 87
        Expect.equal (resultOf work) 87 "The last step supplies the result"
        GC.Collect(2, GCCollectionMode.Forced, true, true)
        Expect.isFalse weak.IsAlive "The completed task must release the first step's local"
        GC.KeepAlive work

    let private checkTrackedSteps dynamic =
        let flags =
            Reflection.BindingFlags.NonPublic
            ||| Reflection.BindingFlags.Static

        let field name =
            match typeof<Task>.GetField(name, flags) with
            | null -> failtest $"Cannot find Task.{name} on .NET {Environment.Version}."
            | info -> info

        let tracked = field "s_currentActiveTasks"
        (field "s_asyncDebuggingEnabled").SetValue(null, true)

        let active () =
            match tracked.GetValue null with
            | null -> Set.empty
            | tasks ->
                (tasks :?> Collections.IDictionary).Keys
                |> Seq.cast<int>
                |> Set.ofSeq

        let check complete =
            let before = active ()
            let gate = TaskCompletionSource<int>()
            let finish = TaskCompletionSource<int>()

            let last =
                if dynamic then
                    TailCallCancellableTaskBuilder.RunDynamic(
                        tailCallCancellableTask.ReturnFrom(fun (_: CancellationToken) ->
                            finish.Task.GetAwaiter()
                        )
                    )
                else
                    tailCallCancellableTask { return! finish.Task }

            let middle = gatedStep dynamic gate.Task (obj ()) last
            let work = chain 0 -1 ignore middle CancellationToken.None
            let suspended = Set.difference (active ()) before
            Expect.isFalse suspended.IsEmpty "The debugger tracks the suspended step"
            gate.SetResult 1
            Expect.isFalse work.IsCompleted "Hand-over must leave the chain pending"

            Expect.isEmpty
                (Set.intersect suspended (active ()))
                "The debugger releases the middle step before the last step finishes"

            complete finish work
            Expect.equal (active ()) before "The debugger must release all private tasks"

        check (fun finish work ->
            finish.SetResult 87
            Expect.equal (resultOf work) 87 "The last step supplies the result"
        )

        check (fun finish work ->
            let error = InvalidOperationException()
            finish.SetException error

            Expect.isTrue
                (Object.ReferenceEquals(error, exceptionOf work))
                "The original failure propagates"
        )

        check (fun finish work ->
            let token = CancellationToken(true)
            finish.SetCanceled token
            let error = exceptionOf work :?> OperationCanceledException
            Expect.isTrue work.IsCanceled "The chain was cancelled"
            Expect.equal error.CancellationToken token "The cancellation token propagates"
        )
#endif

#if TEST_RUNTIME_ASYNC
    let private checkAlternatingThreads cancel =
        use source = new CancellationTokenSource()
        use first = new BlockingCollection<Action>()
        use second = new BlockingCollection<Action>()
        use release = new ManualResetEventSlim()
        let mutable lowCalls = 0
        let mutable entered = 0
        let mutable registrations = 0
        let mutable workerArrived = 0
        let context = SynchronizationContext()

        let stopPumps () =
            first.CompleteAdding()
            second.CompleteAdding()

        let onWorker () = Thread.CurrentThread.IsThreadPoolThread

        let marker =
            AsyncLocal<int>(fun change ->
                if
                    change.ThreadContextChanged
                    && change.CurrentValue = 1
                    && onWorker ()
                    && Interlocked.CompareExchange(&workerArrived, 1, 0) = 0
                then
                    stopPumps ()

                    release.Wait(deadline)
                    |> ignore
            )

        let pump (queue: BlockingCollection<Action>) =
            let mutable action = Unchecked.defaultof<Action>

            if queue.TryTake(&action, deadline) then
                action.Invoke()

        let other =
            Thread(ThreadStart(fun () -> pump second), smallStack, IsBackground = true)

        let register (continuation: Action) =
            let inbox, outbox =
                if Thread.CurrentThread = other then
                    second, first
                else
                    first, second

            registrations <-
                registrations
                + 1

            outbox.Add continuation
            pump inbox

        let rec loop n : CancellableTask<int> =
            tailCallCancellableTask {
                if onWorker () then
                    entered <-
                        entered
                        + 1

                    let! token = CancellableTask.getCancellationToken ()
                    Expect.equal token source.Token "The worker has the chain token."
                    Expect.equal marker.Value 1 "The worker has the context of the resumed step."

                    Expect.isTrue
                        (Object.ReferenceEquals(SynchronizationContext.Current, context))
                        "The worker sees the synchronization context of the resumed step."

                    return 456
                else
                    if not (CancellableTaskTailCallDepth.HasStackRoom()) then
                        lowCalls <-
                            lowCalls
                            + 1

                    if
                        lowCalls
                        >= 8
                        || n >= 10000
                    then
                        stopPumps ()
                        return -1
                    else
                        let! one = ForeignResume(register)
                        marker.Value <- 1
                        SynchronizationContext.SetSynchronizationContext context
                        return! loop (n + one)
            }

        other.Start()

        let work =
            try
                let task = onThread smallStack (fun () -> loop 0 source.Token)
                Expect.isTrue (other.Join deadline) "The second pump unwinds."

                Expect.isGreaterThan
                    registrations
                    2
                    "The two pumps exchange callbacks before the worker runs."

                Expect.equal
                    (Volatile.Read(&workerArrived))
                    1
                    "The worker restored the flow before the pumps unwound."

                Expect.isFalse
                    task.IsCompleted
                    "An old step cannot publish while the queued callee waits."

                if cancel then
                    source.Cancel()

                task
            finally
                release.Set()

        if cancel then
            let error = exceptionOf work :?> OperationCanceledException
            Expect.isTrue work.IsCanceled "Cancellation wins before the worker starts the callee."
            Expect.equal error.CancellationToken source.Token "The original token propagates."
            Expect.equal entered 0 "Cancellation prevents the callee from starting."
        else
            Expect.equal (resultOf work) 456 "The queued callee supplies the result."
            Expect.equal entered 1 "The worker starts the callee once."
#endif

    let runProbe name =
        AppContext.SetData(CancellableTaskTailCallDepth.SettingName, null)

        match name with
#if !TEST_RUNTIME_ASYNC
        | "dynamic" ->
            let rec dynamic (bottom: unit -> int) (n: int) : CancellableTask<int> =
                if n = 0 then
                    tailCallCancellableTask { return bottom () }
                else
                    TailCallCancellableTaskBuilder.RunDynamic(
                        tailCallCancellableTask.Delay(fun () ->
                            tailCallCancellableTask.ReturnFromFinal(
                                tailCallCancellableTask.Source(dynamic bottom (n - 1))
                            )
                        )
                    )

            requireBoundedStack (fun n ->
                resultOf (dynamic (fun () -> StackTrace().FrameCount) n CancellationToken.None)
            )

            let result =
                onThread
                    smallStack
                    (fun () -> resultOf (dynamic (fun () -> 7) 1_000_000 CancellationToken.None))

            Expect.equal result 7 "The result of the last step"
        | "caller" -> checkCallerCleanup false
        | "dynamic-caller" -> checkCallerCleanup true
        | "tracking" -> checkTrackedSteps false
        | "dynamic-tracking" -> checkTrackedSteps true
#else
        | "alternating" -> checkAlternatingThreads false
        | "alternating-cancel" -> checkAlternatingThreads true
#endif
        | "background" ->
            let gate = TaskCompletionSource<int>()

            let start () =
                (backgroundCancellableTask {
                    let! value = gate.Task
                    return value
                })
                    CancellationToken.None
                :> Task

            let frames =
                onThread
                    smallStack
                    (fun () -> resultOf (framesAfterStart start 5000 CancellationToken.None))

            gate.SetResult 0
            Expect.isGreaterThan frames 0 "The loop returns the frame count of its last step."
        | "suppressed" -> onThread smallStack (fun () -> checkCallbackFlow true)
        | "flowing" -> onThread smallStack (fun () -> checkCallbackFlow false)
        | "foreign" -> onThread smallStack checkForeignResume
        | "guard" -> onThread smallStack checkStackGuard
        | "sum" ->
            let sum =
                onThread smallStack (fun () -> resultOf (sumTo 0L 1_000_000 CancellationToken.None))

            Expect.equal sum 500000500000L "The sum of 1 to 1,000,000"
        | "mutual" ->
            let even =
                onThread smallStack (fun () -> resultOf (isEven 1_000_001 CancellationToken.None))

            Expect.isFalse even "1,000,001 is odd"
        | "inline" ->
            let result =
                onThread
                    smallStack
                    (fun () -> resultOf (inlineResumeLoop 5000 CancellationToken.None))

            Expect.equal result 1 "The last step returns the result of its await."
        | "zero" ->
            Expect.equal
                CancellableTaskTailCallDepth.Bind
                0
                "The environment sets the limit to zero"

            checkCallbackOrder 0
        | "override" ->
            AppContext.SetData(CancellableTaskTailCallDepth.SettingName, 17)
            Expect.equal CancellableTaskTailCallDepth.Bind 17 "AppContext overrides the environment"
        | "invalid" ->
            AppContext.SetData(CancellableTaskTailCallDepth.SettingName, "invalid")

            Expect.equal
                CancellableTaskTailCallDepth.Bind
                64
                "An invalid override selects the default"
        | _ -> invalidArg (nameof name) name

    let private checkProbe name (limit: int) =
        let host =
            match Environment.GetEnvironmentVariable "DOTNET_HOST_PATH" with
            | null
            | "" -> "dotnet"
            | path -> path

        let start =
            ProcessStartInfo(
                host,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            )

        start.ArgumentList.Add(typeof<InlineResume>.Assembly.Location)
        start.ArgumentList.Add("--tail-call-probe")
        start.ArgumentList.Add(name)
        start.Environment[CancellableTaskTailCallDepth.EnvironmentVariableName] <- string limit
        use child = new Process(StartInfo = start)
        Expect.isTrue (child.Start()) $"Start the {name} probe"
        let stdout = child.StandardOutput.ReadToEndAsync()
        let stderr = child.StandardError.ReadToEndAsync()

        let finished = child.WaitForExit(int deadline.TotalMilliseconds)

        if not finished then
            child.Kill(true)
            Expect.isTrue (child.WaitForExit(5000)) $"The {name} probe did not exit after Kill."

        let output = resultOf stdout
        let errors = resultOf stderr
        Expect.isTrue finished $"The {name} probe did not finish in {deadline}. {errors} {output}"
        Expect.equal child.ExitCode 0 $"The {name} probe failed. {errors} {output}"

    let private stackTests =
        testList "Stack" [
            testCase "A zero environment limit hands over immediately"
            <| fun () -> checkProbe "zero" 0

            testCase "AppContext overrides the environment limit"
            <| fun () -> checkProbe "override" 3

            testCase "An invalid AppContext limit selects 64 even with a valid environment limit"
            <| fun () -> checkProbe "invalid" 3

            testCase "A tail chain adds fewer than 100 frames from depth 1000 to 5000"
            <| fun () ->
                requireLimitBetween 0 1000
                let shallow, deep, growth = frameGrowth staticFrames

                Expect.isLessThan
                    growth
                    100
                    $"Frames at depth 1000: {shallow}, at depth 5000: {deep}."

            testCase
                "A tail loop whose steps each bind a synchronous chain past the depth limit adds fewer than 100 frames from depth 1000 to 5000"
            <| fun () ->
                requireLimitBetween 0 1000

                let shallow, deep, growth =
                    frameGrowth (fun n -> resultOf (framesAfterInnerChain n CancellationToken.None))

                Expect.isLessThan
                    growth
                    100
                    $"Frames at depth 1000: {shallow}, at depth 5000: {deep}."

            testCase
                "A tail loop whose steps each start a tailCallCancellableTask that suspends, and do not await it, adds fewer than 100 frames from depth 1000 to 5000"
            <| fun () ->
                requireLimitBetween 0 1000
                let gate = TaskCompletionSource<int>()

                let start () =
                    (tailCallCancellableTask {
                        let! value = gate.Task
                        return value
                    })
                        CancellationToken.None
                    :> Task

                let shallow, deep, growth =
                    frameGrowth (fun n ->
                        resultOf (framesAfterStart start n CancellationToken.None)
                    )

                gate.SetResult 0

                Expect.isLessThan
                    growth
                    100
                    $"Frames at depth 1000: {shallow}, at depth 5000: {deep}."

            testCase
                "A tail loop whose steps each start a backgroundCancellableTask that suspends, and do not await it, completes at depth 5000 on a 1 MB stack"
            <| fun () ->
                requireLimitBetween 0 1000
                checkProbe "background" CancellableTaskTailCallDepth.Bind

            testCase
                "A tail loop over an awaiter that resumes inside UnsafeOnCompleted completes at depth 5000 on a 1 MB stack"
            <| fun () ->
                requireLimitBetween 0 1000

                checkProbe "inline" CancellableTaskTailCallDepth.Bind

            testCase "Inline resumption under another driver completes on a 1 MB stack"
            <| fun () -> checkProbe "foreign" 0

            testCase "The stack guard alone bounds tail calls on a 1 MB stack"
            <| fun () -> checkProbe "guard" Int32.MaxValue

            testCase "Tail calls below the depth limit keep a frame for each level"
            <| fun () ->
                requireLimitBetween 20 100_000
                let low = 10
                let high = min 60 CancellableTaskTailCallDepth.Bind

                let lowFrames, highFrames =
                    onThread largeStack (fun () -> staticFrames low, staticFrames high)

                Expect.isGreaterThanOrEqual
                    (highFrames
                     - lowFrames)
                    (high - low)
                    $"Frames at depth {low}: {lowFrames}, at depth {high}: {highFrames}."

            testCase "A synchronous tail recursion of 1,000,000 levels completes on a 1 MB stack"
            <| fun () ->
                requireLimitBetween 0 1000
                checkProbe "sum" CancellableTaskTailCallDepth.Bind

            testCase "A mutual tail recursion of 1,000,001 levels completes on a 1 MB stack"
            <| fun () ->
                requireLimitBetween 0 1000
                checkProbe "mutual" CancellableTaskTailCallDepth.Bind

            testCaseAsync
                "An asynchronous tail loop of 10,000 levels returns the result of the last step"
            <| async {
                let! result =
                    (yieldTailLoop 0 10_000 CancellationToken.None).WaitAsync(deadline)
                    |> Async.AwaitTask

                Expect.equal result 10_000 "The loop adds 1 at each level"
            }

            testCaseAsync "A non-tail recursive let! still completes"
            <| async {
                let! result =
                    (yieldLoop 1_000 CancellationToken.None).WaitAsync(deadline)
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
            testCase "An exception at depth 100 faults the task with the same exception object"
            <| fun () ->
                let error = InvalidOperationException("boom")
                let task = onThread largeStack (fun () -> throwAt error 100 CancellationToken.None)
                let e = exceptionOf task
                Expect.isTrue task.IsFaulted "The task is faulted"
                Expect.isTrue (Object.ReferenceEquals(e, error)) "The same exception object"

            testCase
                "An OperationCanceledException at depth 100 cancels the task with the same exception object"
            <| fun () ->
                let error = OperationCanceledException("oce")
                let task = onThread largeStack (fun () -> throwAt error 100 CancellationToken.None)
                let e = exceptionOf task
                Expect.isTrue task.IsCanceled "The task is cancelled"

                Expect.isTrue
                    (Object.ReferenceEquals(e, error))
                    "The same OperationCanceledException object"

            testCase "A trace below the depth limit has a line for each level"
            <| fun () ->
                requireLimitBetween 20 100_000
                let depth = min 50 CancellableTaskTailCallDepth.Bind

                let error = exn "boom"

                let e =
                    onThread
                        largeStack
                        (fun () -> exceptionOf (throwAt error depth CancellationToken.None))

                Expect.isTrue (Object.ReferenceEquals(e, error)) "The same exception object"

                Expect.isGreaterThanOrEqual
                    (traceLines e)
                    depth
                    $"Trace at depth {depth}:{Environment.NewLine}{e.StackTrace}"

            testCase "A trace above the depth limit stops at the depth limit"
            <| fun () ->
                requireLimitBetween 0 10_000

                let depth =
                    CancellableTaskTailCallDepth.Bind
                    + 1000

                let error = exn "boom"

                let e =
                    onThread
                        largeStack
                        (fun () -> exceptionOf (throwAt error depth CancellationToken.None))

                Expect.isTrue (Object.ReferenceEquals(e, error)) "The same exception object"

                Expect.isLessThanOrEqual
                    (traceLines e)
                    (CancellableTaskTailCallDepth.Bind
                     + 10)
                    $"Trace at depth {depth}:{Environment.NewLine}{e.StackTrace}"

            testCase "The trace of a short chain includes the caller"
            <| fun () ->
                requireLimitBetween 2 Int32.MaxValue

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

    /// The same flow checks below the depth limit (await) and above it (hand-over).
    /// An asynchronous sequence with no elements. Its first MoveNextAsync completes when gate completes.
    let private emptyAfter (gate: Task) =
        { new IAsyncEnumerable<int> with
            member _.GetAsyncEnumerator _ =
                { new IAsyncEnumerator<int> with
                    member _.Current = 0

                    member _.MoveNextAsync() =
                        ValueTask<bool>(
                            gate.ContinueWith(
                                (fun (_: Task) -> false),
                                TaskContinuationOptions.ExecuteSynchronously
                            )
                        )
                  interface IAsyncDisposable with
                      member _.DisposeAsync() = ValueTask.CompletedTask
                }
        }

#if TEST_RUNTIME_ASYNC
    [<NoDynamicInvocation>]
    let inline private awaitDirect (work: Task<int>) = AsyncHelpers.Await work

    /// A task that a source extension gives to the source of the runtime-async task builder.
    type ThroughTaskSource<'T> = ThroughTaskSource of Task<'T>

    type RuntimeTailCallCancellableTaskBuilder with
        member inline _.Source(ThroughTaskSource gate) = task.Source gate
#endif

    /// Steps that call suspend, await gate in one form, call resumed, and then tail-call the callee.
    let private inlineResumeSteps
        : (string *
          ((unit -> unit)
                  -> Task<int>
                  -> (unit -> unit)
                  -> CancellableTask<int>
                  -> CancellableTask<int>)) list =
        [
            "A configured task",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    let! _ = gate.ConfigureAwait(false)
                    resumed ()
                    return! callee
                }
            "A Task<'T>",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    let! _ = gate
                    resumed ()
                    return! callee
                }
            "A Task",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    do! (gate :> Task)
                    resumed ()
                    return! callee
                }
            "A ValueTask<'T>",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    let! _ = ValueTask<int>(gate)
                    resumed ()
                    return! callee
                }
            "A ValueTask",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    do! ValueTask(gate :> Task)
                    resumed ()
                    return! callee
                }
            "The DisposeAsync of a use",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()

                    if not gate.IsCompleted then
                        use _ =
                            { new IAsyncDisposable with
                                member _.DisposeAsync() = ValueTask(gate :> Task)
                            }

                        ()

                    resumed ()
                    return! callee
                }
            "The MoveNextAsync of a for",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()

                    for _ in emptyAfter gate do
                        ()

                    resumed ()
                    return! callee
                }
#if !TEST_RUNTIME_ASYNC
            "A step from RunDynamic",
            fun suspend gate resumed callee ->
                TailCallCancellableTaskBuilder.RunDynamic(
                    tailCallCancellableTask.Delay(fun () ->
                        suspend ()

                        tailCallCancellableTask.Bind(
                            (fun (_: CancellationToken) -> gate.ConfigureAwait(false).GetAwaiter()),
                            fun (_: int) ->
                                resumed ()

                                tailCallCancellableTask.ReturnFromFinal(
                                    tailCallCancellableTask.Source callee
                                )
                        )
                    )
                )
#else
            "A source extension that gives the task to the runtime task builder",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    let! _ = ThroughTaskSource gate
                    resumed ()
                    return! callee
                }
            "An inline helper that awaits the task directly",
            fun suspend gate resumed callee ->
                tailCallCancellableTask {
                    suspend ()
                    let _ = awaitDirect gate
                    resumed ()
                    return! callee
                }
#endif
        ]

    let private gatedLast (events: ConcurrentQueue<string>) =
        let gate =
            TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

        let last: CancellableTask<int> =
            tailCallCancellableTask {
                let! value = gate.Task.WaitAsync(deadline)
                events.Enqueue "last"
                return value
            }

        gate, last

    let private startBeforeCleanup
        (gate: TaskCompletionSource<int>)
        (events: ConcurrentQueue<string>)
        (work: CancellableTask<int>)
        =
        let task = work CancellationToken.None

        try
            Expect.isFalse task.IsCompleted "The task waits for the last step"
            Expect.isTrue events.IsEmpty "Cleanup has not started"
        finally
            gate.SetResult 5

        task

    let private flowTests (name: string) (depth: unit -> int) =
        testList name [
            testCase "A cancelled token stops the tail call before the callee runs"
            <| fun () ->
                let mutable calls = 0

                let callee: CancellableTask<int> =
                    tailCallCancellableTask {
                        calls <- calls + 1
                        return 1
                    }

                use cts = new CancellationTokenSource()

                let task =
                    onThread
                        largeStack
                        (fun () -> chain (depth ()) 5 (fun () -> cts.Cancel()) callee cts.Token)

                exceptionOf task
                |> ignore

                Expect.isTrue task.IsCanceled "The task is cancelled"
                Expect.equal calls 0 "The callee does not run"

            testCase "The callee gets the token of the caller"
            <| fun () ->
                use cts = new CancellationTokenSource()

                let check: CancellableTask<bool> =
                    tailCallCancellableTask {
                        let! ct = CancellableTask.getCancellationToken ()
                        return ct = cts.Token
                    }

                let same =
                    onThread
                        largeStack
                        (fun () -> resultOf (chain (depth ()) -1 ignore check cts.Token))

                Expect.isTrue same "Same token"

            testCase "An AsyncLocal value flows to the callee, and the caller keeps its own value"
            <| fun () ->
                let seen, after =
                    onThread
                        largeStack
                        (fun () ->
                            local.Value <- "outer"
                            let read = tailCallCancellableTask { return local.Value }

                            let seen =
                                resultOf (
                                    chain
                                        (depth ())
                                        5
                                        (fun () -> local.Value <- "set")
                                        read
                                        CancellationToken.None
                                )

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
                            let read = tailCallCancellableTask { return local.Value }

                            let seen =
                                resultOf (
                                    chainWithYield
                                        (depth ())
                                        5
                                        (fun () -> local.Value <- "resumed")
                                        read
                                        CancellationToken.None
                                )

                            seen, local.Value
                        )

                Expect.equal seen "resumed" "The callee sees the value of the caller"
                Expect.equal after "outer" "The caller of the chain keeps its value"

            testCase "An AsyncLocal value set with suppressed flow flows to the callee"
            <| fun () ->
                let value, suppressed =
                    onThread
                        largeStack
                        (fun () ->
                            local.Value <- "outer"

                            let read: CancellableTask<string * bool> =
                                tailCallCancellableTask {
                                    return local.Value, ExecutionContext.IsFlowSuppressed()
                                }

                            let change () =
                                ExecutionContext.SuppressFlow()
                                |> ignore

                                local.Value <- "suppressed"

                            resultOf (chain (depth ()) 5 change read CancellationToken.None)
                        )

                Expect.equal
                    value
                    "suppressed"
                    "The callee sees the value of the step that called it"

                Expect.isTrue suppressed "The callee runs with the suppressed flow of the step"

            testCase "A SynchronizationContext set by a step is current in the callee"
            <| fun () ->
                let expected, seen =
                    onThread
                        largeStack
                        (fun () ->
                            let context = QueueContext()

                            let read: CancellableTask<obj> =
                                tailCallCancellableTask {
                                    return box SynchronizationContext.Current
                                }

                            let change () =
                                SynchronizationContext.SetSynchronizationContext context

                            box context,
                            resultOf (chain (depth ()) 5 change read CancellationToken.None)
                        )

                Expect.isTrue
                    (Object.ReferenceEquals(expected, seen))
                    "The callee sees the SynchronizationContext of the step that called it"

            testCase
                "Each step of a chain that yields starts and resumes on the thread of the SynchronizationContext"
            <| fun () ->
                let rec yieldingChain
                    (pumpThread: int)
                    (offThread: int)
                    (n: int)
                    : CancellableTask<int> =
                    tailCallCancellableTask {
                        let startedOnPump = Thread.CurrentThread.ManagedThreadId = pumpThread
                        do! Task.Yield()
                        let resumedOnPump = Thread.CurrentThread.ManagedThreadId = pumpThread

                        let offThread =
                            if
                                startedOnPump
                                && resumedOnPump
                            then
                                offThread
                            else
                                offThread
                                + 1

                        if n = 0 then
                            return offThread
                        else
                            return! yieldingChain pumpThread offThread (n - 1)
                    }

                let offThread =
                    onThread
                        largeStack
                        (fun () ->
                            let pump = PumpContext()
                            SynchronizationContext.SetSynchronizationContext pump
                            let pumpThread = Thread.CurrentThread.ManagedThreadId
                            let task = yieldingChain pumpThread 0 (depth ()) CancellationToken.None
                            pump.RunUntilComplete task
                            resultOf task
                        )

                Expect.equal
                    offThread
                    0
                    "Number of steps that started or resumed off the thread of the SynchronizationContext"

            testCase
                "A step that resumes on the thread pool and makes a tail call completes the chain"
            <| fun () ->
                let gate =
                    TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

                let last: CancellableTask<int> =
                    tailCallCancellableTask {
                        let! x = gate.Task.ConfigureAwait(false)
                        return! plusOne x
                    }

                let task =
                    onThread
                        largeStack
                        (fun () -> chain (depth ()) -1 ignore last CancellationToken.None)

                gate.SetResult 41
                Expect.equal (resultOf task) 42 "The result of the last step"

            testCase
                "A step that resumes off the SynchronizationContext starts its callee on the same thread"
            <| fun () ->
                let gate =
                    TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

                let mutable resumed = -1
                let mutable entered = -1

                let callee: CancellableTask<int> =
                    tailCallCancellableTask {
                        entered <- Thread.CurrentThread.ManagedThreadId
                        return 42
                    }

                let leave: CancellableTask<int> =
                    tailCallCancellableTask {
                        let! _ = gate.Task.ConfigureAwait(false)
                        resumed <- Thread.CurrentThread.ManagedThreadId
                        return! callee
                    }

                let pumpThread, result =
                    onThread
                        largeStack
                        (fun () ->
                            let pump = PumpContext()
                            SynchronizationContext.SetSynchronizationContext pump
                            let task = chain (depth ()) -1 ignore leave CancellationToken.None
                            gate.SetResult 1
                            pump.RunUntilComplete task
                            Thread.CurrentThread.ManagedThreadId, resultOf task
                        )

                Expect.equal result 42 "The result of the callee"

                Expect.equal
                    entered
                    resumed
                    "The callee starts on the thread where the step resumed"

                Expect.notEqual
                    entered
                    pumpThread
                    "The callee does not start on the thread of the SynchronizationContext"

            testCase
                "A step that resumes on another thread and hands over before its caller continues starts its callee there"
            <| fun () ->
                let n = depth ()
                let gate = TaskCompletionSource<int>()
                let resumed = ref -1
                let entered = ref -1
                let held = ref None

                let callee: CancellableTask<int> =
                    tailCallCancellableTask {
                        entered.Value <- Thread.CurrentThread.ManagedThreadId
                        return 42
                    }

                let callerThread, result =
                    onThread
                        largeStack
                        (fun () ->
                            let caller = Thread.CurrentThread.ManagedThreadId

                            // The caller thread waits here after the step suspends and before the caller of the step continues.
                            let marker =
                                AsyncLocal<int>(fun change ->
                                    if
                                        Thread.CurrentThread.ManagedThreadId = caller
                                        && change.ThreadContextChanged
                                        && change.PreviousValue = 1
                                        && change.CurrentValue = 0
                                        && held.Value.IsNone
                                    then
                                        // An exception from this callback stops the process (ExecutionContext.OnValuesChanged).
                                        held.Value <-
                                            Some(
                                                try
                                                    let sender =
                                                        Thread(fun () -> gate.SetResult 1)

                                                    sender.Start()
                                                    Ok(sender.Join deadline)
                                                with e ->
                                                    Error e
                                            )
                                )

                            let step: CancellableTask<int> =
                                tailCallCancellableTask {
                                    marker.Value <- 1
                                    let! _ = gate.Task.ConfigureAwait(false)
                                    resumed.Value <- Thread.CurrentThread.ManagedThreadId
                                    return! callee
                                }

                            caller, resultOf (chain n -1 ignore step CancellationToken.None)
                        )

                Expect.equal
                    held.Value
                    (Some(Ok true))
                    "The step resumed and finished while the caller thread waited"

                Expect.equal result 42 "The result of the callee"

                Expect.equal
                    entered.Value
                    resumed.Value
                    "The callee starts on the thread where the step resumed"

                Expect.notEqual
                    entered.Value
                    callerThread
                    "The callee does not start on the caller thread"

            testCase
                "A step that resumes on an exclusive TaskScheduler starts its callee on that scheduler"
            <| fun () ->
                let n = depth ()
                let pair = ConcurrentExclusiveSchedulerPair()

                let gate =
                    TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

                let resumed = ref TaskScheduler.Default
                let entered = ref TaskScheduler.Default

                let callee: CancellableTask<int> =
                    tailCallCancellableTask {
                        entered.Value <- TaskScheduler.Current
                        return 42
                    }

                let step: CancellableTask<int> =
                    tailCallCancellableTask {
                        let! _ = gate.Task
                        resumed.Value <- TaskScheduler.Current
                        return! callee
                    }

                let started =
                    Task.Factory.StartNew(
                        (fun () -> chain n -1 ignore step CancellationToken.None),
                        CancellationToken.None,
                        TaskCreationOptions.None,
                        pair.ExclusiveScheduler
                    )

                let task = resultOf started
                gate.SetResult 1
                let result = resultOf task
                pair.Complete()
                Expect.equal result 42 "The result of the callee"

                Expect.isTrue
                    (Object.ReferenceEquals(resumed.Value, pair.ExclusiveScheduler))
                    "The step resumes on the exclusive scheduler"

                Expect.isTrue
                    (Object.ReferenceEquals(entered.Value, pair.ExclusiveScheduler))
                    "The callee starts on the exclusive scheduler"

            testCase
                "A step that resumes inline while the loop calls an older step of the chain continues to the last step"
            <| fun () ->
                let n = depth ()
                let first = TaskCompletionSource<int>()
                let second = TaskCompletionSource<int>()
                let last = TaskCompletionSource<int>()
                let armed = ref true
                let held = ref None

                let completedEarly, task =
                    onThread
                        largeStack
                        (fun () ->
                            let caller = Thread.CurrentThread.ManagedThreadId

                            // After the first step suspends, another thread resumes it, and the caller thread then resumes the second step inline.
                            let marker =
                                AsyncLocal<int>(fun change ->
                                    if
                                        armed.Value
                                        && Thread.CurrentThread.ManagedThreadId = caller
                                        && change.ThreadContextChanged
                                        && change.PreviousValue = 1
                                        && change.CurrentValue = 0
                                    then
                                        armed.Value <- false

                                        // An exception from this callback stops the process (ExecutionContext.OnValuesChanged).
                                        held.Value <-
                                            Some(
                                                try
                                                    let sender =
                                                        Thread(fun () -> first.SetResult 1)

                                                    sender.Start()
                                                    let joined = sender.Join deadline

                                                    if joined then
                                                        second.SetResult 2

                                                    Ok joined
                                                with e ->
                                                    Error e
                                            )
                                )

                            let leaf: CancellableTask<int> =
                                tailCallCancellableTask { return! last.Task }

                            let secondStep: CancellableTask<int> =
                                tailCallCancellableTask {
                                    let! _ = second.Task.ConfigureAwait(false)
                                    return! leaf
                                }

                            let firstStep: CancellableTask<int> =
                                tailCallCancellableTask {
                                    marker.Value <- 1
                                    let! _ = first.Task.ConfigureAwait(false)
                                    return! secondStep
                                }

                            let task = chain n -1 ignore firstStep CancellationToken.None
                            task.IsCompleted, task
                        )

                last.SetResult 87

                Expect.equal
                    held.Value
                    (Some(Ok true))
                    "Both steps resumed while the caller thread returned from the first step"

                Expect.isFalse completedEarly "The chain does not complete before the last step"
                Expect.equal (resultOf task) 87 "The result of the last step"

            testCase
                "A step that resumes inline on another TaskScheduler before its call returns starts its callee there"
            <| fun () ->
                for bindInnerChain in
                    [
                        false
                        true
                    ] do
                    // A synchronous chain past the limit runs an inner loop on the scheduler where the step resumed.
                    let case =
                        if bindInnerChain then
                            "With a synchronous chain past the limit before the tail call"
                        else
                            "Without an inner chain"

                    let n = depth ()
                    let pair = ConcurrentExclusiveSchedulerPair()
                    let gate = TaskCompletionSource<int>()
                    let armed = ref true
                    let released = ref None
                    let resumed = ref None
                    let entered = ref None
                    let callerThread = ref -1
                    let resumedThread = ref -2

                    let callee: CancellableTask<int> =
                        tailCallCancellableTask {
                            entered.Value <- Some TaskScheduler.Current
                            return 42
                        }

                    let run () =
                        let caller = Thread.CurrentThread.ManagedThreadId
                        callerThread.Value <- caller

                        // After the step suspends, the caller thread resumes it inline in a task on the default scheduler.
                        let marker =
                            AsyncLocal<int>(fun change ->
                                if
                                    armed.Value
                                    && Thread.CurrentThread.ManagedThreadId = caller
                                    && change.ThreadContextChanged
                                    && change.PreviousValue = 1
                                    && change.CurrentValue = 0
                                then
                                    armed.Value <- false

                                    // An exception from this callback stops the process (ExecutionContext.OnValuesChanged).
                                    released.Value <-
                                        Some(
                                            try
                                                let release = new Task(fun () -> gate.SetResult 1)
                                                release.RunSynchronously TaskScheduler.Default
                                                Ok entered.Value.IsSome
                                            with e ->
                                                Error e
                                        )
                            )

                        let step: CancellableTask<int> =
                            tailCallCancellableTask {
                                marker.Value <- 1
                                let! _ = gate.Task.ConfigureAwait(false)
                                resumed.Value <- Some TaskScheduler.Current
                                resumedThread.Value <- Thread.CurrentThread.ManagedThreadId

                                // The inner chain has the result type of the outer chain, so that both use the same loop state.
                                if bindInnerChain then
                                    let! _ =
                                        chain
                                            (CancellableTaskTailCallDepth.Bind
                                             + 20)
                                            -1
                                            ignore
                                            (tailCallCancellableTask { return 1 })

                                    ()

                                return! callee
                            }

                        chain n -1 ignore step CancellationToken.None

                    let started =
                        Task.Factory.StartNew(
                            run,
                            CancellationToken.None,
                            TaskCreationOptions.None,
                            pair.ExclusiveScheduler
                        )

                    let result = resultOf (resultOf started)
                    pair.Complete()

                    Expect.equal
                        released.Value
                        (Some(Ok true))
                        $"{case}: the callee starts before the release of the step returns"

                    Expect.equal result 42 $"{case}: the result of the callee"

                    Expect.equal
                        resumedThread.Value
                        callerThread.Value
                        $"{case}: the step resumes inline on the thread of the chain"

                    Expect.equal
                        resumed.Value
                        (Some TaskScheduler.Default)
                        $"{case}: the step resumes on the default scheduler"

                    Expect.equal
                        entered.Value
                        (Some TaskScheduler.Default)
                        $"{case}: the callee starts on the scheduler where the step resumed"

            testCase
                "A step that resumes inline before its call returns starts its callee before the code that resumed it returns"
            <| fun () ->
                for case, makeStep in inlineResumeSteps do
                    let n = depth ()
                    let gate = TaskCompletionSource<int>()
                    let armed = ref true
                    let released = ref None
                    let resumedThread = ref None
                    let entered = ref false

                    let callee: CancellableTask<int> =
                        tailCallCancellableTask {
                            entered.Value <- true
                            return 42
                        }

                    let caller, task =
                        onThread
                            largeStack
                            (fun () ->
                                let caller = Thread.CurrentThread.ManagedThreadId

                                // After the step suspends, the caller thread resumes it inline on the same scheduler.
                                let marker =
                                    AsyncLocal<int>(fun change ->
                                        if
                                            armed.Value
                                            && Thread.CurrentThread.ManagedThreadId = caller
                                            && change.ThreadContextChanged
                                            && change.PreviousValue = 1
                                            && change.CurrentValue = 0
                                        then
                                            armed.Value <- false

                                            // An exception from this callback stops the process (ExecutionContext.OnValuesChanged).
                                            released.Value <-
                                                Some(
                                                    try
                                                        gate.SetResult 1
                                                        Ok entered.Value
                                                    with e ->
                                                        Error e
                                                )
                                    )

                                let step =
                                    makeStep
                                        (fun () -> marker.Value <- 1)
                                        gate.Task
                                        (fun () ->
                                            resumedThread.Value <-
                                                Some Thread.CurrentThread.ManagedThreadId
                                        )
                                        callee

                                caller, chain n -1 ignore step CancellationToken.None
                            )

                    Expect.equal
                        released.Value
                        (Some(Ok true))
                        $"{case}: the callee starts before the code that resumed the step returns"

                    Expect.equal
                        resumedThread.Value
                        (Some caller)
                        $"{case}: the step resumes inline on the thread of the chain"

                    Expect.equal (resultOf task) 42 $"{case}: the result of the callee"

            testCase "A try/with around a tail chain catches the exception of the last step"
            <| fun () ->
                let n = depth ()

                let gate =
                    TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

                let error = InvalidOperationException "save failed"

                let last: CancellableTask<int> =
                    tailCallCancellableTask { return! gate.Task.WaitAsync(deadline) }

                let work: CancellableTask<int> =
                    tailCallCancellableTask {
                        try
                            return! chain n -1 ignore last
                        with e when Object.ReferenceEquals(e, error) ->
                            return 37
                    }

                let task = work CancellationToken.None
                let completed = task.IsCompleted
                gate.SetException error
                Expect.isFalse completed "The task waits for the last step"
                Expect.equal (resultOf task) 37 "The result of the handler"

            testCase "A tail return! in a with handler runs the chain"
            <| fun () ->
                let n = depth ()

                let work: CancellableTask<int> =
                    tailCallCancellableTask {
                        try
                            return failwith "first"
                        with _ ->
                            return! chainWithYield n 1 ignore (plusOne 4)
                    }

                Expect.equal (resultOf (work CancellationToken.None)) 5 "The result of the chain"

            testCase
                "A try/finally around a tail chain runs the finally block once, after the last step"
            <| fun () ->
                let n = depth ()
                let events = ConcurrentQueue<string>()
                let gate, last = gatedLast events

                let work: CancellableTask<int> =
                    tailCallCancellableTask {
                        try
                            return! chain n -1 ignore last
                        finally
                            events.Enqueue "finally"
                    }

                let task = startBeforeCleanup gate events work
                Expect.equal (resultOf task) 5 "The result of the chain"

                Expect.sequenceEqual
                    events
                    [
                        "last"
                        "finally"
                    ]
                    "The order of the events"

            testCase "An outer cancellableTask runs cleanup once after the tail chain finishes"
            <| fun () ->
                let events = ConcurrentQueue<string>()
                let gate, last = gatedLast events

                let work =
                    cancellableTask {
                        try
                            return! chain (depth ()) -1 ignore last
                        finally
                            events.Enqueue "cleanup"
                    }

                let task = startBeforeCleanup gate events work
                Expect.equal (resultOf task) 5 "The outer task returns the leaf result."

                Expect.sequenceEqual
                    events
                    [
                        "last"
                        "cleanup"
                    ]
                    "Cleanup follows the leaf."

            testCase "A use around a tail chain disposes once, after the last step"
            <| fun () ->
                let n = depth ()
                let events = ConcurrentQueue<string>()
                let gate, last = gatedLast events

                let work: CancellableTask<int> =
                    tailCallCancellableTask {
                        use _ =
                            { new IDisposable with
                                member _.Dispose() = events.Enqueue "dispose"
                            }

                        return! chain n -1 ignore last
                    }

                let task = startBeforeCleanup gate events work
                Expect.equal (resultOf task) 5 "The result of the chain"

                Expect.sequenceEqual
                    events
                    [
                        "last"
                        "dispose"
                    ]
                    "The order of the events"

            testCase
                "A use of an IAsyncDisposable around a tail chain disposes once, and the task waits for the disposal"
            <| fun () ->
                let n = depth ()
                let events = ConcurrentQueue<string>()

                let disposal = AsyncDisposalOutcome.ObservedDisposalSource()
                let gate, last = gatedLast events

                let work: CancellableTask<int> =
                    tailCallCancellableTask {
                        use _ =
                            { new IAsyncDisposable with
                                member _.DisposeAsync() =
                                    events.Enqueue "dispose"
                                    disposal.ValueTask()
                            }

                        return! chain n -1 ignore last
                    }

                let task =
                    try
                        let task = startBeforeCleanup gate events work

                        resultOf (Task.WhenAny(disposal.ContinuationRegistered, task :> Task))
                        |> ignore

                        Expect.isTrue
                            disposal.ContinuationRegistered.IsCompleted
                            "The builder awaits disposal"

                        Expect.isFalse task.IsCompleted "The task waits for the disposal"
                        task
                    finally
                        disposal.Complete AsyncDisposalOutcome.DisposalSucceeds

                Expect.equal (resultOf task) 5 "The result of the chain"
                Expect.equal disposal.GetResultCalls 1 "The builder reads the disposal result once"

                Expect.sequenceEqual
                    events
                    [
                        "last"
                        "dispose"
                    ]
                    "The order of the events"
        ]

    let private checkMerge
        expectedStarts
        (combine:
            Task<int> -> CancellableTask<int> -> CancellableTask<int> -> CancellableTask<int * int>)
        =
        use timeout = new CancellationTokenSource(deadline)

        let gate =
            TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

        let starts = ResizeArray<string * CancellationToken>()

        let left ct =
            starts.Add(("left", ct))
            gate.Task

        let right ct =
            starts.Add(("right", ct))
            Task.FromResult 29

        let work = combine gate.Task left right

        let expected =
            expectedStarts
            |> List.map (fun name -> name, timeout.Token)

        try
            Expect.equal starts.Count 0 "Cold operands wait for the computation to start."
            let pending = work timeout.Token
            let early = List.ofSeq starts
            let completed = pending.IsCompleted
            gate.SetResult 13
            let result = resultOf pending
            Expect.isFalse completed "The computation waits for the left operand."

            Expect.equal
                early
                expected
                "Cold operands start with the token before the left finishes."

            Expect.equal (List.ofSeq starts) expected "Each cold operand starts once."
            Expect.equal result (13, 29) "The two results stay in operand order."
        finally
            timeout.Cancel()

            gate.TrySetCanceled(timeout.Token)
            |> ignore

    let private asValueTask (work: CancellableTask<int>) ct = ValueTask<int>(work ct)

    let private sourceTests =
        testList "Sources" [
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
                                tailCallCancellableTask {
                                    let! x = gate.Task.ConfigureAwait(false)
                                    return! plusOne x
                                }

                            let task = work CancellationToken.None

                            ThreadPool.QueueUserWorkItem(fun _ -> gate.SetResult 41)
                            |> ignore

                            let completed = task.Wait(deadline)
                            completed, context.Posts.Count, (if completed then task.Result else -1)
                        )

                Expect.isTrue completed "The task completes while the thread blocks"
                Expect.equal posts 0 "No post to the SynchronizationContext"
                Expect.equal result 42 "The result of the callee"

            testCase "A tail return! of a plain function and of a Task returns their results"
            <| fun () ->
                let ofFunction: CancellableTask<int> =
                    tailCallCancellableTask {
                        return! fun (_: CancellationToken) -> Task.FromResult 1
                    }

                let ofTask: CancellableTask<int> =
                    tailCallCancellableTask { return! Task.FromResult 2 }

                Expect.equal (resultOf (ofFunction CancellationToken.None)) 1 "Plain function"
                Expect.equal (resultOf (ofTask CancellationToken.None)) 2 "Task"

            testCase "and! combines a CancellableTask with a hot Task"
            <| fun () ->
                checkMerge [ "left" ]
                <| fun _ left _ ->
                    tailCallCancellableTask {
                        let! a = left
                        and! b = Task.FromResult 29
                        return a, b
                    }

            testCase "and! starts a CancellableTask while a hot Task is pending"
            <| fun () ->
                checkMerge [ "right" ]
                <| fun hot _ right ->
                    tailCallCancellableTask {
                        let! a = hot
                        and! b = right
                        return a, b
                    }

            testCase "and! starts a cancellable ValueTask while a CancellableTask is pending"
            <| fun () ->
                checkMerge [
                    "left"
                    "right"
                ]
                <| fun _ left right ->
                    tailCallCancellableTask {
                        let! a = left
                        and! b = asValueTask right
                        return a, b
                    }

            testCase "and! starts a CancellableTask while a cancellable ValueTask is pending"
            <| fun () ->
                checkMerge [
                    "left"
                    "right"
                ]
                <| fun _ left right ->
                    tailCallCancellableTask {
                        let! a = asValueTask left
                        and! b = right
                        return a, b
                    }

            testCase "let! and and! of cancellable tasks still combine"
            <| fun () ->
                let work: CancellableTask<int> =
                    tailCallCancellableTask {
                        let! a = plusOne 1
                        and! b = plusOne 2
                        return a + b
                    }

                Expect.equal (resultOf (work CancellationToken.None)) 5 "2 + 3"
        ]

    let private checkHandoverCancellation (makeCallee: (unit -> unit) -> CancellableTask<int>) =
        use source = new CancellationTokenSource()
        let mutable entered = false

        let marker =
            AsyncLocal<int>(fun change ->
                if
                    change.ThreadContextChanged
                    && change.CurrentValue = 1
                then
                    source.Cancel()
            )

        let callee = makeCallee (fun () -> entered <- true)

        let step =
            tailCallCancellableTask {
                marker.Value <- 1
                return! callee
            }

        let work = chain (beyondLimit ()) -1 ignore step source.Token
        let error = exceptionOf work :?> OperationCanceledException

        Expect.isTrue source.IsCancellationRequested "Restoring the context cancels the token."

        Expect.isFalse entered "The loop does not start the cancelled callee."
        Expect.isTrue work.IsCanceled "The chain is cancelled."

        Expect.equal error.CancellationToken source.Token "The chain keeps the original token."

    let private reentrancyTests =
        testList "Reentrancy" [
            testCase "Cancellation during hand-over stops the next step"
            <| fun () ->
                checkHandoverCancellation (fun enter ->
                    tailCallCancellableTask {
                        enter ()
                        return 42
                    }
                )

            testCase "A hand-over callback sees the new context and suppressed flow"
            <| fun () -> checkProbe "suppressed" 0

            testCase "A hand-over callback sees the new context and enabled flow"
            <| fun () -> checkProbe "flowing" 0

            testCase
                "A synchronous hand-over can restore the caller context before the callee starts"
            <| fun () ->
                let depth = beyondLimit ()

                checkCallbackOrder depth

            testCase
                "A chain that an AsyncLocal change callback starts during a hand-over does not take the pending step"
            <| fun () ->
                let depth = beyondLimit ()

                let outer, nested =
                    onThread
                        largeStack
                        (fun () ->
                            let inner =
                                chain depth -1 ignore (tailCallCancellableTask { return 222 })

                            let mutable nested = None

                            let marker =
                                AsyncLocal<int>(fun change ->
                                    if
                                        change.ThreadContextChanged
                                        && change.PreviousValue = 1
                                        && change.CurrentValue = 0
                                        && nested.IsNone
                                    then
                                        // An exception from this callback stops the process (ExecutionContext.OnValuesChanged).
                                        nested <-
                                            Some(
                                                try
                                                    Ok(resultOf (inner CancellationToken.None))
                                                with e ->
                                                    Error e
                                            )
                                )

                            let mark: CancellableTask<int> =
                                tailCallCancellableTask {
                                    marker.Value <- 1
                                    return! tailCallCancellableTask { return 111 }
                                }

                            let outer =
                                resultOf (chain depth -1 ignore mark CancellationToken.None)

                            outer, nested
                        )

                Expect.equal nested (Some(Ok 222)) "The chain that the callback starts"
                Expect.equal outer 111 "The chain that was handing over"

            testCase
                "The same cold value started twice with a pending tail call gives each start its own result"
            <| fun () ->
                let depth = beyondLimit ()
                use one = new CancellationTokenSource()
                use two = new CancellationTokenSource()

                let first =
                    TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

                let second =
                    TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

                let last: CancellableTask<int> =
                    tailCallCancellableTask {
                        let! token = CancellableTask.getCancellationToken ()
                        let gate = if token = one.Token then first else second
                        let! value = gate.Task
                        return! plusOne value
                    }

                let common = chain depth -1 ignore last
                let a, b = onThread largeStack (fun () -> common one.Token, common two.Token)
                second.SetResult 20
                Expect.equal (resultOf b) 21 "The second start"
                Expect.isFalse a.IsCompleted "The first start waits for its own gate"
                first.SetResult 10
                Expect.equal (resultOf a) 11 "The first start"
        ]

#if TEST_RUNTIME_ASYNC
    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private runAdapterChain (depth: int) =
        let adapter = RuntimeTailCallable<int>()
        adapter.Body <- fun _ -> Task.FromResult 49
        let asFunction: CancellableTask<int> = unbox (box adapter)

        resultOf (chain depth -1 ignore asFunction CancellationToken.None)
        |> ignore

        resultOf (chain 3 -1 ignore asFunction CancellationToken.None)
        |> ignore

        WeakReference(adapter)

    type private CustomRunBuilder() =
        inherit RuntimeTailCallCancellableTaskBuilder()

        member inline _.Run
            ([<InlineIfLambda>] code: CancellationToken -> 'T)
            : CancellableTask<'T> =
            fun ct -> __runtimeAsyncReturn (code ct)

    let private checkThreadState () =
        Expect.isNull (RuntimeTailCallState.Current.TakeNext()) "No callee remains on this thread."
        let fresh = tailCallCancellableTask { return 71 }
        let work = chain 2 -1 ignore fresh CancellationToken.None
        Expect.equal (resultOf work) 71 "A new chain on the same thread owns its result."

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private runFailingAdapter depth =
        let adapter = RuntimeTailCallable<int>()
        adapter.Body <- fun _ -> raise (InvalidOperationException "adapter")
        let asFunction: CancellableTask<int> = unbox (box adapter)
        let error = exceptionOf (chain depth -1 ignore asFunction CancellationToken.None)

        Expect.isTrue
            (error :? InvalidOperationException)
            $"Depth {depth}: the exception of the adapter: {error}"

        WeakReference(adapter)

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private startWithMarker depth (gate: Task<int>) =
        let marker = AsyncLocal<obj>()
        let mutable reference = None

        let last =
            tailCallCancellableTask {
                marker.Value <- null
                return! gate
            }

        let step =
            tailCallCancellableTask {
                marker.Value <- obj ()
                reference <- Some(WeakReference(marker.Value))
                return! last
            }

        let work = chain depth -1 ignore step CancellationToken.None

        match reference with
        | None -> failtest "The step did not install the marker."
        | Some value -> value, work

    let private checkReleased (reference: WeakReference) =
        GC.Collect(2, GCCollectionMode.Forced, true, true)
        GC.WaitForPendingFinalizers()
        GC.Collect(2, GCCollectionMode.Forced, true, true)
        Expect.isFalse reference.IsAlive "The thread must release the object."

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private releaseGate (gate: TaskCompletionSource<int>) = gate.SetResult 1

    let private runtimeTests =
        testList "Runtime async" [
            testCase "Alternating threads give the last step a fresh stack"
            <| fun () -> checkProbe "alternating" 0

            testCase "Alternating threads can cancel the queued step"
            <| fun () -> checkProbe "alternating-cancel" 0

            testCase
                "A pre-cancelled invocation skips the body and returns a cancelled task with the same token"
            <| fun () ->
                use cts = new CancellationTokenSource()
                cts.Cancel()
                let mutable starts = 0

                let body =
                    tailCallCancellableTask {
                        starts <- starts + 1
                        return 23
                    }

                let adapter = RuntimeTailCallable<int>()

                adapter.Body <-
                    fun _ ->
                        starts <- starts + 1
                        Task.FromResult 23

                let asFunction: CancellableTask<int> = unbox (box adapter)

                for start in
                    [
                        body
                        asFunction
                    ] do
                    let work = start cts.Token
                    Expect.equal starts 0 "The cancelled invocation did not start the body."
                    Expect.isTrue work.IsCanceled "The invocation returned a cancelled task."

                    match exceptionOf work with
                    | :? OperationCanceledException as error ->
                        Expect.equal
                            error.CancellationToken
                            cts.Token
                            "The task keeps the caller's token."
                    | error -> failtest $"Expected cancellation. Got {error}."

            testCase "A derived builder with a custom Run awaits its tail callee"
            <| fun () ->
                let derived = CustomRunBuilder()
                let gate = TaskCompletionSource<int>()
                let leaf = tailCallCancellableTask { return! gate.Task.WaitAsync(deadline) }
                let work = derived { return! leaf }
                let pending = work CancellationToken.None
                Expect.isFalse pending.IsCompleted "The custom Run waits for the leaf"
                gate.SetResult 37

                Expect.equal (resultOf pending) 37 "The leaf supplied the result"

                checkThreadState ()

            testCase "A pending plain task in each step does not grow the stack of the tail chain"
            <| fun () ->
                requireLimitBetween 0 1000
                let gate = TaskCompletionSource<int>()

                let pending = ResizeArray<Task<int>>()

                let start () =
                    let work = task { return! gate.Task }
                    pending.Add work
                    work :> Task

                let shallow, deep, growth =
                    try
                        frameGrowth (fun n ->
                            let before = pending.Count
                            let frames = resultOf (framesAfterStart start n CancellationToken.None)

                            Expect.equal
                                (pending.Count
                                 - before)
                                (n + 1)
                                $"Each step at depth {n} starts a task, including the final step."

                            frames
                        )
                    finally
                        gate.SetResult 1

                        resultOf (Task.WhenAll pending)
                        |> ignore

                Expect.isLessThan
                    growth
                    100
                    $"Frames at depth 1000: {shallow}, at depth 5000: {deep}."

            testCase "A callable whose body is not from Run is awaited and does not take a handoff"
            <| fun () ->
                let depth = beyondLimit ()
                let leaf = tailCallCancellableTask { return 111 }
                let adapter = RuntimeTailCallable<int>()

                adapter.Body <-
                    fun token ->
                        task {
                            let! x = (chain 3 -1 ignore leaf) token
                            return x + 1
                        }

                let asFunction: CancellableTask<int> = unbox (box adapter)

                let direct, throughChain =
                    onThread
                        largeStack
                        (fun () ->
                            resultOf (asFunction CancellationToken.None),
                            resultOf (chain depth -1 ignore asFunction CancellationToken.None)
                        )

                Expect.equal direct 112 "The adapter result"
                Expect.equal throughChain 112 "The adapter result at the end of a chain"

            testCase "A pending step releases the AsyncLocal value that it cleared"
            <| fun () ->
                let depth = beyondLimit ()

                onThread
                    largeStack
                    (fun () ->
                        let gate = TaskCompletionSource<int>()
                        let reference, work = startWithMarker depth gate.Task

                        try
                            Expect.isFalse work.IsCompleted "The last step is waiting."
                            checkReleased reference
                        finally
                            gate.SetResult 47

                        Expect.equal (resultOf work) 47 "The last step completes the chain."
                    )

            testCase "The thread does not keep an adapter body alive after the chain"
            <| fun () ->
                let depth = beyondLimit ()

                onThread largeStack (fun () -> checkReleased (runAdapterChain depth))

            testCase "A throwing adapter faults the chain and is released below and above the limit"
            <| fun () ->
                for depth in
                    [
                        0
                        3
                        beyondLimit ()
                    ] do
                    onThread
                        largeStack
                        (fun () ->
                            let adapter = runFailingAdapter depth
                            checkReleased adapter
                            checkThreadState ()
                        )

            testCase "A null task from an adapter after resumption faults the chain"
            <| fun () ->
                for depth in
                    [
                        0
                        beyondLimit ()
                    ] do
                    let gate =
                        TaskCompletionSource<int>(
                            TaskCreationOptions.RunContinuationsAsynchronously
                        )

                    let adapter = RuntimeTailCallable<int>()
                    adapter.Body <- fun _ -> Unchecked.defaultof<Task<int>>
                    let asFunction: CancellableTask<int> = unbox (box adapter)

                    Expect.throwsT<InvalidOperationException>
                        (fun () ->
                            asFunction CancellationToken.None
                            |> ignore
                        )
                        "A direct call must reject a null task before it returns."

                    let step =
                        tailCallCancellableTask {
                            let! _ = gate.Task.ConfigureAwait(false)
                            return! asFunction
                        }

                    let work = chain depth -1 ignore step CancellationToken.None
                    Expect.isFalse work.IsCompleted "The step waits for the gate."
                    gate.SetResult 1
                    let error = exceptionOf (work.WaitAsync(TimeSpan.FromSeconds 10.))

                    Expect.isTrue
                        (error :? InvalidOperationException)
                        $"Depth {depth}: the adapter fault was {error}."

                    Expect.isTrue work.IsFaulted "The chain must publish the fault."

            testCase
                "The thread that resumes a driven step releases the marker and can run a fresh chain"
            <| fun () ->
                let depth = beyondLimit ()
                let gate = TaskCompletionSource<int>()
                let resumed = ref -1
                let adapter = RuntimeTailCallable<int>()
                adapter.Body <- fun _ -> Task.FromResult 49
                let asFunction: CancellableTask<int> = unbox (box adapter)

                let marker = AsyncLocal<obj>()
                let mutable reference = None

                let step: CancellableTask<int> =
                    tailCallCancellableTask {
                        let! _ = gate.Task.ConfigureAwait(false)
                        resumed.Value <- Thread.CurrentThread.ManagedThreadId
                        marker.Value <- obj ()
                        reference <- Some(WeakReference(marker.Value))
                        return! chain 3 -1 ignore asFunction
                    }

                let task =
                    onThread
                        largeStack
                        (fun () -> chain depth -1 ignore step CancellationToken.None)

                let releaser =
                    onThread
                        largeStack
                        (fun () ->
                            releaseGate gate

                            match reference with
                            | Some value -> checkReleased value
                            | None -> failtest "The resumed step did not install the marker."

                            checkThreadState ()
                            Thread.CurrentThread.ManagedThreadId
                        )

                Expect.equal
                    resumed.Value
                    releaser
                    "The step resumes on the thread that opens the gate"

                Expect.equal (resultOf task) 49 "The result of the adapter"

            testCase "A ReturnFromFinal outside Run does not change the next body on the thread"
            <| fun () ->
                let unrelated =
                    onThread
                        largeStack
                        (fun () ->
                            let leaf = tailCallCancellableTask { return 111 }

                            let orphan (token: CancellationToken) : Task<int> =
                                __runtimeAsyncReturn (
                                    tailCallCancellableTask.ReturnFromFinal
                                        (tailCallCancellableTask.Source leaf)
                                        token
                                )

                            resultOf (orphan CancellationToken.None)
                            |> ignore

                            resultOf (
                                (tailCallCancellableTask { return 37 }) CancellationToken.None
                            )
                        )

                Expect.equal unrelated 37 "The result of the unrelated body"
        ]
#else
    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private runChainWithOwnSource (depth: int) =
        let source = new CancellationTokenSource()

        resultOf (chain depth -1 ignore (tailCallCancellableTask { return 1 }) source.Token)
        |> ignore

        WeakReference(source)

    type private InheritedBuilder() =
        inherit TailCallCancellableTaskBuilder()

    type private CleanupBuilder(cleanup: unit -> unit) =
        inherit TailCallCancellableTaskBuilder()

        member _.Cleanup() = cleanup ()

        [<NoDynamicInvocation>]
        member inline this.Run(code: CancellableTaskBaseCode<'T, 'T, TailCallMethodBuilder<'T>>) =
            tailCallCancellableTask.Run(this.TryFinally(code, fun () -> this.Cleanup()))

    let private checkDerivedCleanup dynamic depth =
        let check (callee: Task<int>) verify =
            let mutable calls = 0
            let builder = CleanupBuilder(fun () -> calls <- calls + 1)
            let leaf = tailCallCancellableTask { return! callee }

            let step =
                if dynamic then
                    TailCallCancellableTaskBuilder.RunDynamic(
                        builder.TryFinally(
                            builder.Delay(fun () -> builder.ReturnFromFinal(builder.Source leaf)),
                            builder.Cleanup
                        )
                    )
                else
                    builder { return! leaf }

            let work = chain depth -1 ignore step CancellationToken.None

            let early =
                not callee.IsCompleted
                && calls <> 0

            verify work
            Expect.isFalse early "Cleanup waits for the callee."
            Expect.equal calls 1 "The derived builder runs cleanup once."

        let gate =
            TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)

        check
            gate.Task
            (fun work ->
                gate.SetResult 42
                Expect.equal (resultOf work) 42 "The result comes from the callee."
            )

        check
            (Task.FromResult 37)
            (fun work -> Expect.equal (resultOf work) 37 "A completed callee supplies its result.")

        let failure = InvalidOperationException()

        check
            (Task.FromException<int> failure)
            (fun work ->
                Expect.isTrue
                    (Object.ReferenceEquals(failure, exceptionOf work))
                    "The original failure propagates."
            )

        let token = CancellationToken(true)

        check
            (Task.FromCanceled<int> token)
            (fun work ->
                let error = exceptionOf work :?> OperationCanceledException
                Expect.isTrue work.IsCanceled "The chain is cancelled."
                Expect.equal error.CancellationToken token "The cancellation token propagates."
            )

    let private depthProbe: CancellableTask<int> =
        let callee =
            { new TailCallableCancellableTask<int>() with
                override _.InvokeAtDepth(_, depth) = Task.FromResult depth

                override _.StartTailCall(_, promise) =
                    let mutable result = promise
                    result.SetResult -1
            }

        unbox (box callee)

    let inline private nestedUse outer inner (last: CancellableTask<int>) =
        let b = tailCallCancellableTask

        b.Delay(fun () ->
            b.Using(
                (outer: IDisposable),
                fun _ ->
                    b.Using((inner: IAsyncDisposable), fun _ -> b.ReturnFromFinal(b.Source last))
            )
        )

    let inline private afterInner
        (outer: IDisposable)
        (inner: IAsyncDisposable)
        (last: CancellableTask<int>)
        =
        let b = tailCallCancellableTask

        b.Delay(fun () ->
            b.Using(
                outer,
                fun _ ->
                    b.Combine(
                        b.Using(inner, fun _ -> b.Zero()),
                        b.Delay(fun () -> b.ReturnFromFinal(b.Source last))
                    )
            )
        )

    let inline private leaveScopes
        (fault: exn)
        (caught: ResizeArray<exn>)
        (inner: IAsyncDisposable)
        =
        let b = tailCallCancellableTask

        b.Delay(fun () ->
            b.Combine(
                b.TryWith(
                    b.Using(
                        TestHelpers.makeDisposable ignore,
                        fun _ ->
                            b.Using(
                                inner,
                                fun _ ->
                                    raise fault
                                    b.Zero()
                            )
                    ),
                    fun e ->
                        caught.Add e
                        b.Zero()
                ),
                b.Delay(fun () -> b.ReturnFromFinal(b.Source depthProbe))
            )
        )

    let private visits (events: ResizeArray<int>) i =
        tailCallCancellableTask { return events.Add i }

    let inline private loopCode (items: seq<int>) events =
        let b = tailCallCancellableTask
        b.Delay(fun () -> b.For(items, fun i -> b.ReturnFromFinal(b.Source(visits events i))))

    let inline private asyncLoopCode (items: IAsyncEnumerable<int>) events =
        let b = tailCallCancellableTask
        b.Delay(fun () -> b.For(items, fun i -> b.ReturnFromFinal(b.Source(visits events i))))

    let private trackedItems (events: ResizeArray<int>) =
        { new IEnumerable<int> with
            member _.GetEnumerator() =
                let mutable current = 0

                { new IEnumerator<int> with
                    member _.Current = current
                  interface System.Collections.IEnumerator with
                      member _.Current = box current

                      member _.MoveNext() =
                          current <-
                              current
                              + 1

                          current
                          <= 3

                      member _.Reset() = current <- 0
                  interface IDisposable with
                      member _.Dispose() = events.Add 4
                }
          interface System.Collections.IEnumerable with
              member this.GetEnumerator() =
                  (this :?> IEnumerable<int>).GetEnumerator()
        }

    let private stateMachineTests =
        testList "State machine" [
            testCase "Cancellation during hand-over stops a dynamic callee"
            <| fun () ->
                checkHandoverCancellation (fun enter ->
                    TailCallCancellableTaskBuilder.RunDynamic(
                        tailCallCancellableTask.Delay(fun () ->
                            enter ()
                            tailCallCancellableTask.Return 42
                        )
                    )
                )

            testCase "A derived builder with inherited Run starts its callee at depth zero"
            <| fun () ->
                let builder: TailCallCancellableTaskBuilder = InheritedBuilder()

                let work = builder { return! depthProbe }

                Expect.equal
                    (resultOf (work CancellationToken.None))
                    0
                    "An ordinary await starts a new chain."


                let scoped =
                    builder {
                        use _ = TestHelpers.makeDisposable ignore
                        return! depthProbe
                    }

                Expect.equal
                    (resultOf (scoped CancellationToken.None))
                    0
                    "A scoped subclass also starts at depth zero."

            for dynamic in
                [
                    false
                    true
                ] do
                testCase
                    $"A derived builder runs cleanup after its tail callee (dynamic = {dynamic})"
                <| fun () ->
                    let depth = beyondLimit ()

                    checkDerivedCleanup
                        dynamic
                        (CancellableTaskTailCallDepth.Bind
                         - 1)

                    checkDerivedCleanup dynamic depth

                testCase
                    $"A driven step hands over after a fault and pending disposal (dynamic = {dynamic})"
                <| fun () ->
                    let gate =
                        TaskCompletionSource<unit>(
                            TaskCreationOptions.RunContinuationsAsynchronously
                        )

                    let inner =
                        TestHelpers.makeAsyncDisposable (fun () ->
                            ValueTask(gate.Task.WaitAsync(deadline))
                        )

                    let fault = InvalidOperationException()
                    let caught = ResizeArray<exn>()

                    let step =
                        if dynamic then
                            TailCallCancellableTaskBuilder.RunDynamic(
                                leaveScopes fault caught inner
                            )
                        else
                            tailCallCancellableTask.Run(leaveScopes fault caught inner)

                    let work = chain (beyondLimit ()) -1 ignore step CancellationToken.None

                    try
                        Expect.isFalse work.IsCompleted "Disposal must complete before hand-over."
                    finally
                        gate.SetResult()

                    Expect.equal (resultOf work) -1 "The handler has left both scopes."
                    Expect.equal caught.Count 1 "The handler receives one fault."

                    Expect.isTrue
                        (Object.ReferenceEquals(fault, caught[0]))
                        "Disposal preserves the original fault."

                testCase
                    $"A driven step awaits ReturnFromFinal inside nested use bindings (dynamic = {dynamic})"
                <| fun () ->
                    let events = ConcurrentQueue<string>()
                    let gate, last = gatedLast events
                    let outer = TestHelpers.makeDisposable (fun () -> events.Enqueue "outer")

                    let inner =
                        TestHelpers.makeAsyncDisposable (fun () ->
                            events.Enqueue "inner"
                            ValueTask()
                        )

                    let step =
                        if dynamic then
                            TailCallCancellableTaskBuilder.RunDynamic(nestedUse outer inner last)
                        else
                            tailCallCancellableTask.Run(nestedUse outer inner last)

                    let task =
                        startBeforeCleanup gate events (chain (beyondLimit ()) -1 ignore step)

                    Expect.equal (resultOf task) 5 "The step returns the result of the leaf."

                    Expect.sequenceEqual
                        events
                        [
                            "last"
                            "inner"
                            "outer"
                        ]
                        "Both resources outlive the leaf."

                testCase
                    $"A driven step awaits the leaf after only the inner scope closes (dynamic = {dynamic})"
                <| fun () ->
                    let events = ConcurrentQueue<string>()
                    let gate, last = gatedLast events
                    let outer = TestHelpers.makeDisposable (fun () -> events.Enqueue "outer")

                    let inner =
                        TestHelpers.makeAsyncDisposable (fun () ->
                            events.Enqueue "inner"
                            ValueTask()
                        )

                    let step =
                        if dynamic then
                            TailCallCancellableTaskBuilder.RunDynamic(afterInner outer inner last)
                        else
                            tailCallCancellableTask.Run(afterInner outer inner last)

                    let task = chain (beyondLimit ()) -1 ignore step CancellationToken.None

                    try
                        Expect.isFalse task.IsCompleted "The step waits for the leaf."
                        Expect.sequenceEqual events [ "inner" ] "Only the inner scope has closed."
                    finally
                        gate.SetResult 5

                    Expect.equal (resultOf task) 5 "The step returns the result of the leaf."

                    Expect.sequenceEqual
                        events
                        [
                            "inner"
                            "last"
                            "outer"
                        ]
                        "The outer scope closes once after the leaf finishes."

                for asyncLoop in
                    [
                        false
                        true
                    ] do
                    testCase
                        $"A driven for loop awaits each ReturnFromFinal and disposes the enumerator (async = {asyncLoop}, dynamic = {dynamic})"
                    <| fun () ->
                        let events = ResizeArray<int>()
                        let items = trackedItems events

                        let step =
                            if asyncLoop then
                                let source =
                                    AsyncEnumerable.AsyncEnumerable(
                                        items,
                                        Func<_, _>(fun _ -> ValueTask<unit>(()))
                                    )

                                if dynamic then
                                    TailCallCancellableTaskBuilder.RunDynamic(
                                        asyncLoopCode source events
                                    )
                                else
                                    tailCallCancellableTask.Run(asyncLoopCode source events)
                            elif dynamic then
                                TailCallCancellableTaskBuilder.RunDynamic(loopCode items events)
                            else
                                tailCallCancellableTask.Run(loopCode items events)

                        resultOf (chain (beyondLimit ()) -1 ignore step CancellationToken.None)

                        Expect.sequenceEqual
                            events
                            [
                                1
                                2
                                3
                                4
                            ]
                            "The enumerator is disposed after all visits."

            for name in
                [
                    "caller"
                    "dynamic-caller"
                    "tracking"
                    "dynamic-tracking"
                ] do
                testCase $"A suspended step releases its state after hand-over ({name})"
                <| fun () -> checkProbe name 0

            testCase "A dynamic tail recursion of 1,000,000 levels completes on a 1 MB stack"
            <| fun () ->
                requireLimitBetween 0 1000

                checkProbe "dynamic" CancellableTaskTailCallDepth.Bind

            testCase "The loop does not keep the token of a finished chain"
            <| fun () ->
                let depth = beyondLimit ()

                let alive =
                    onThread
                        largeStack
                        (fun () ->
                            let source = runChainWithOwnSource depth
                            GC.Collect(2, GCCollectionMode.Forced, true, true)
                            GC.WaitForPendingFinalizers()
                            GC.Collect(2, GCCollectionMode.Forced, true, true)
                            source.IsAlive
                        )

                Expect.isFalse
                    alive
                    "The CancellationTokenSource is collected while the loop thread is alive"
        ]
#endif

    [<Tests>]
    let tailCallTests =
        testList "IcedTasks.CancellableTask tail calls" [
            testCase "Only the opt-in builder creates a tail-call step"
            <| fun () ->
                let plain = cancellableTask { return 42 }
                let recursive = tailCallCancellableTask { return! plain }
                let outer = cancellableTask { return! recursive }
#if TEST_RUNTIME_ASYNC
                let isStep (work: CancellableTask<int>) = box work :? RuntimeTailCallable<int>
#else
                let isStep (work: CancellableTask<int>) =
                    box work :? TailCallableCancellableTask<int>
#endif
                Expect.isFalse (isStep plain) "The ordinary builder uses the original function."
                Expect.isTrue (isStep recursive) "The opt-in builder creates a tail-call step."

                Expect.isFalse
                    (isStep outer)
                    "An ordinary caller does not enter the tail-call chain."

                Expect.equal
                    (resultOf (outer CancellationToken.None))
                    42
                    "Both builders pass on the result."

            stackTests
            exceptionTests
            flowTests
                "Flow below the depth limit"
                (fun () ->
                    requireLimitBetween 11 Int32.MaxValue
                    10
                )
            flowTests "Flow above the depth limit" beyondLimit
            sourceTests
            reentrancyTests
#if TEST_RUNTIME_ASYNC
            runtimeTests
#else
            stateMachineTests
#endif
        ]
