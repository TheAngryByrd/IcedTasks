module TailCallExamples

open System.Threading
open IcedTasks

#if RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

let rec direct n : CancellableTask<int> =
    tailCallCancellableTask { if n = 0 then return 1 else return! direct (n - 1) }

let rec even n : CancellableTask<bool> =
    tailCallCancellableTask { if n = 0 then return true else return! odd (n - 1) }

and odd n : CancellableTask<bool> =
    tailCallCancellableTask { if n = 0 then return false else return! even (n - 1) }

let rec remainingWork n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            let! rest = remainingWork (n - 1) // ICED001: remainingWork
            return rest + 1
    }

let rec wrapped n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            return! CancellableTask.map id (wrapped (n - 1)) // ICED001: wrapped
    }

let rec cleanup n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            try
                return! cleanup (n - 1) // ICED001: cleanup
            finally
                ignore n
    }

let rec started n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            return! started (n - 1) CancellationToken.None // ICED001: started
    }

let rec first n : CancellableTask<int> =
    tailCallCancellableTask { if n = 0 then return 0 else return! second (n - 1) }

and second n : CancellableTask<int> =
    tailCallCancellableTask {
        let! result = first n // ICED001: first
        return result + 1
    }

let rec mixed n : CancellableTask<int> =
    tailCallCancellableTask { if n = 0 then return 0 else return! ordinary (n - 1) } // ICED001: ordinary

and ordinary n : CancellableTask<int> = cancellableTask { return! mixed n }

let nonRecursiveInput n : CancellableTask<int> =
    tailCallCancellableTask {
        let! value = ordinary n
        return! direct value
    }

let rec plain n : CancellableTask<int> =
    cancellableTask {
        if n = 0 then
            return 0
        else
            let! value = plain (n - 1)
            return value + 1
    }

let local n =
    let rec loop i : CancellableTask<int> =
        tailCallCancellableTask { if i = 0 then return 1 else return! loop (i - 1) }

    loop n

let localBad n =
    let rec count i : CancellableTask<int> =
        tailCallCancellableTask {
            if i = 0 then
                return 1
            else
                let! x = count (i - 1) // ICED001: count
                return 1 + x
        }

    count n

let rec nested n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            let! value = tailCallCancellableTask { return! nested (n - 1) } // ICED001: nested
            return value + 1
    }

let rec forwarded n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            return! tailCallCancellableTask { return! forwarded (n - 1) }
    }

#if RUNTIME_ASYNC
let rec state n : CancellableTask<int> =
    IcedTasks.CancellableTasks.CancellableTaskBuilder.tailCallCancellableTask {
        if n = 0 then return 0 else return! runtime (n - 1) // ICED001: runtime
    }

and runtime n : CancellableTask<int> =
    tailCallCancellableTask { return! state n } // ICED001: state
#endif

let rec outside n : CancellableTask<int> =
    if n = 0 then
        tailCallCancellableTask { return 0 }
    else
        tailCallCancellableTask {
            let! value = outside (n - 1) // ICED001: outside
            return value + 1
        }

let rec qualified n : CancellableTask<int> =
    IcedTasks.CancellableTasks.CancellableTaskBuilder.tailCallCancellableTask {
        if n = 0 then return 0 else return! qualified (n - 1)
    }

module Shadow =
    let tailCallCancellableTask = cancellableTask

    let rec unrelated n : CancellableTask<int> =
        tailCallCancellableTask {
            if n = 0 then
                return 0
            else
                let! value = unrelated (n - 1)
                return value + 1
        }

let rec guarded n : CancellableTask<int> =
    if n < 0 then
        invalidArg "n" "negative"
    else
        tailCallCancellableTask { if n = 0 then return 1 else return! guarded (n - 1) }

let rec guardedBad n : CancellableTask<int> =
    if n < 0 then
        invalidArg "n" "negative"
    else
        tailCallCancellableTask {
            if n = 0 then
                return 1
            else
                let! result = guardedBad (n - 1) // ICED001: guardedBad
                return result + 1
        }

let rec guardedTry n : CancellableTask<int> =
    try
        tailCallCancellableTask { if n = 0 then return 1 else return! guardedTry (n - 1) }
    with _ ->
        tailCallCancellableTask { return 0 }

let rec guardedTryBad n : CancellableTask<int> =
    try
        tailCallCancellableTask {
            if n = 0 then
                return 1
            else
                let! result = guardedTryBad (n - 1) // ICED001: guardedTryBad
                return result + 1
        }
    with _ ->
        tailCallCancellableTask { return 0 }

let rec guardedFinallyBad n : CancellableTask<int> =
    try
        tailCallCancellableTask {
            if n = 0 then
                return 1
            else
                let! result = guardedFinallyBad (n - 1) // ICED001: guardedFinallyBad
                return result + 1
        }
    finally
        ignore n

do
    let rec initLoop n : CancellableTask<int> =
        tailCallCancellableTask {
            if n = 0 then
                return 1
            else
                let! result = initLoop (n - 1) // ICED001: initLoop
                return result + 1
        }

    ignore initLoop

type DerivedState() =
    inherit IcedTasks.CancellableTasks.TailCallCancellableTaskBuilder()

let derivedStateBuilder = DerivedState()

let rec derivedState n : CancellableTask<int> =
    derivedStateBuilder { if n = 0 then return 1 else return! derivedState (n - 1) } // ICED001: derivedState

type CustomRun() =
    inherit IcedTasks.CancellableTasks.TailCallCancellableTaskBuilder()

    [<NoDynamicInvocation>]
    member inline _.Run
        (code: CancellableTaskBase.CancellableTaskBaseCode<'T, 'T, TailCallMethodBuilder<'T>>)
        : CancellableTask<'T> =
        IcedTasks.CancellableTasks.CancellableTaskBuilder.tailCallCancellableTask.Run code

let customRunBuilder = CustomRun()

let rec customRun n : CancellableTask<int> =
    customRunBuilder { if n = 0 then return 1 else return! customRun (n - 1) } // ICED001: customRun

#if RUNTIME_ASYNC
type Derived() =
    inherit RuntimeCancellableTasks.RuntimeTailCallCancellableTaskBuilder()

let derivedBuilder = Derived()

let rec derived n : CancellableTask<int> =
    derivedBuilder { if n = 0 then return 1 else return! derived (n - 1) } // ICED001: derived
#endif

let rec afterYield n : CancellableTask<int> =
    tailCallCancellableTask {
        do! System.Threading.Tasks.Task.Yield()

        match n with
        | 0 -> return 1
        | _ -> return! afterYield (n - 1)
    }

let rec resource n : CancellableTask<int> =
    tailCallCancellableTask {
        use scope = new System.IO.MemoryStream()
        if n = 0 then return 1 else return! resource (n - 1) // ICED001: resource
    }

let rec handler n : CancellableTask<int> =
    tailCallCancellableTask {
        try
            if n = 0 then return 1 else return! handler (n - 1) // ICED001: handler
        with _ ->
            return 0
    }

let rec mixedPaths n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 1
        elif n % 2 = 0 then
            return! mixedPaths (n - 1)
        else
            let! x = mixedPaths (n - 1) // ICED001: mixedPaths
            return x + 1
    }

let rec wrappedResult n : CancellableTask<int> =
    CancellableTask.map
        id
        (tailCallCancellableTask { if n = 0 then return 0 else return! wrappedResult (n - 1) }) // ICED001: wrappedResult

let rec derivedEnd n : CancellableTask<int> =
    if n = 0 then
        derivedStateBuilder { return 0 }
    else
        IcedTasks.CancellableTasks.CancellableTaskBuilder.tailCallCancellableTask {
            return! derivedEnd (n - 1)
        }

let rec returned n : CancellableTask<int> =
    if n < 0 then
        returned 0
    else
        tailCallCancellableTask { if n = 0 then return 0 else return! returned (n - 1) }

let rec returnsOrdinary n : CancellableTask<int> =
    if n % 2 = 0 then
        ordinaryStep (n - 1) // ICED001: ordinaryStep
    else
        tailCallCancellableTask { if n < 0 then return 0 else return! returnsOrdinary (n - 1) }

and ordinaryStep n : CancellableTask<int> =
    cancellableTask { return! returnsOrdinary n }

let rec plainWithInner n : CancellableTask<int> =
    cancellableTask {
        let! one = tailCallCancellableTask { return 1 }

        if n = 0 then
            return one
        else
            let! rest = plainWithInner (n - 1)
            return rest + one
    }

let rec storedStep n : CancellableTask<int> =
    let next = tailCallCancellableTask { return! storedStep (n - 1) } // ICED001: storedStep

    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            let! value = next
            return value + 1
    }

let rec curried a b : CancellableTask<int> =
    tailCallCancellableTask { if a = 0 then return b else return! curried (a - 1) (b + 1) }

let rec generic<'T> n (x: 'T) : CancellableTask<'T> =
    tailCallCancellableTask { if n = 0 then return x else return! generic (n - 1) x }

type Loops() =
    member this.Step n : CancellableTask<int> =
        tailCallCancellableTask { if n = 0 then return 0 else return! this.Step(n - 1) }

    member this.Pending n : CancellableTask<int> =
        tailCallCancellableTask {
            if n = 0 then
                return 0
            else
                let! value = this.Pending(n - 1) // ICED001: Pending
                return value + 1
        }

let rec concurrent n : CancellableTask<int> =
    tailCallCancellableTask {
        if n <= 0 then
            return 0
        else
            let! left = concurrent (n - 1) // ICED001: concurrent
            and! right = tailCallCancellableTask { return 1 }

            return
                left
                + right
    }

let rec repeated n : CancellableTask<unit> =
    tailCallCancellableTask {
        for _ in 1..n do
            do! repeated (n - 1) // ICED001: repeated
    }

let rec forwardedLoop n : CancellableTask<int> =
    tailCallCancellableTask { if n <= 0 then return 0 else return! forwardingStep n }

and forwardingStep n : CancellableTask<int> = forwardedLoop (n - 1)

let rec mixedLoop n : CancellableTask<int> =
    tailCallCancellableTask { if n <= 0 then return 0 else return! mixedStep n }

and mixedStep n : CancellableTask<int> =
    if n % 2 = 0 then
        mixedLoop (n - 1)
    else
        ordinaryMixedStep (n - 1) // ICED001: ordinaryMixedStep

and ordinaryMixedStep n : CancellableTask<int> = cancellableTask { return! mixedLoop n }

let rec ordinaryBranch n : CancellableTask<int> =
    if n % 2 = 0 then
        cancellableTask { return! ordinaryBranch (n - 1) } // ICED001: ordinaryBranch
    else
        tailCallCancellableTask { if n <= 0 then return 0 else return! ordinaryBranch (n - 1) }

let rec directInFinally n : CancellableTask<int> =
    try
        if n <= 0 then
            tailCallCancellableTask { return 0 }
        else
            directInFinally (n - 1) // ICED001: directInFinally
    finally
        ignore n

let rec directInTryWith n : CancellableTask<int> =
    try
        if n <= 0 then
            tailCallCancellableTask { return 0 }
        else
            directInTryWith (n - 1) // ICED001: directInTryWith
    with _ ->
        tailCallCancellableTask { return 1 }

let rec directInHandler n : CancellableTask<int> =
    try
        if n > 0 then
            invalidArg "n" "positive"

        tailCallCancellableTask { return 0 }
    with _ ->
        directInHandler (n - 1) // ICED001: directInHandler

let rec directAfterUse n : CancellableTask<int> =
    use scope = new System.IO.MemoryStream()

    if n <= 0 then
        tailCallCancellableTask { return 0 }
    else
        directAfterUse (n - 1) // ICED001: directAfterUse

let rec lazyLoop n : CancellableTask<int> =
    tailCallCancellableTask { if n <= 0 then return 0 else return! protectedStep n }

and protectedStep n : CancellableTask<int> =
    try
        lazyLoop (n - 1)
    finally
        ignore n
