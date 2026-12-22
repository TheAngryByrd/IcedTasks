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
            let! rest = remainingWork (n - 1)
            return rest + 1
    }

let rec wrapped n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            return! CancellableTask.map id (wrapped (n - 1))
    }

let rec cleanup n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            try
                return! cleanup (n - 1)
            finally
                ignore n
    }

let rec started n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            return! started (n - 1) CancellationToken.None
    }

let rec first n : CancellableTask<int> =
    tailCallCancellableTask { if n = 0 then return 0 else return! second (n - 1) }

and second n : CancellableTask<int> =
    tailCallCancellableTask {
        let! result = first n
        return result + 1
    }

let rec mixed n : CancellableTask<int> =
    tailCallCancellableTask { if n = 0 then return 0 else return! ordinary (n - 1) }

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
                let! x = count (i - 1)
                return 1 + x
        }

    count n

let rec nested n : CancellableTask<int> =
    tailCallCancellableTask {
        if n = 0 then
            return 0
        else
            let! value = tailCallCancellableTask { return! nested (n - 1) }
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
        if n = 0 then return 0 else return! runtime (n - 1)
    }

and runtime n : CancellableTask<int> =
    tailCallCancellableTask { return! state n }
#endif

let rec outside n : CancellableTask<int> =
    if n = 0 then
        tailCallCancellableTask { return 0 }
    else
        tailCallCancellableTask {
            let! value = outside (n - 1)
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
                let! result = guardedBad (n - 1)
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
                let! result = guardedTryBad (n - 1)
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
                let! result = guardedFinallyBad (n - 1)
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
                let! result = initLoop (n - 1)
                return result + 1
        }

    ignore initLoop

type DerivedState() =
    inherit IcedTasks.CancellableTasks.TailCallCancellableTaskBuilder()

let derivedStateBuilder = DerivedState()

let rec derivedState n : CancellableTask<int> =
    derivedStateBuilder { if n = 0 then return 1 else return! derivedState (n - 1) }

type CustomRun() =
    inherit IcedTasks.CancellableTasks.TailCallCancellableTaskBuilder()

    [<NoDynamicInvocation>]
    member inline _.Run
        (code: CancellableTaskBase.CancellableTaskBaseCode<'T, 'T, TailCallMethodBuilder<'T>>)
        : CancellableTask<'T> =
        IcedTasks.CancellableTasks.CancellableTaskBuilder.tailCallCancellableTask.Run code

let customRunBuilder = CustomRun()

let rec customRun n : CancellableTask<int> =
    customRunBuilder { if n = 0 then return 1 else return! customRun (n - 1) }

#if RUNTIME_ASYNC
type Derived() =
    inherit RuntimeCancellableTasks.RuntimeTailCallCancellableTaskBuilder()

let derivedBuilder = Derived()

let rec derived n : CancellableTask<int> =
    derivedBuilder { if n = 0 then return 1 else return! derived (n - 1) }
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
        if n = 0 then return 1 else return! resource (n - 1)
    }

let rec handler n : CancellableTask<int> =
    tailCallCancellableTask {
        try
            if n = 0 then return 1 else return! handler (n - 1)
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
            let! x = mixedPaths (n - 1)
            return x + 1
    }
