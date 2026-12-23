module BlockingCallExamples

open System
open System.Threading
open System.Threading.Tasks
open IcedTasks

#if RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

let result (first: Task<int>) =
    cancellableTask {
        let value = first.Result // ICED005: Result
        return value + 1
    }

let inTask (first: Task<int>) (second: Task) (third: ValueTask<int>) (work: Async<int>) =
    task {
        second.Wait() // ICED005: Wait
        first.Wait() // ICED005: Wait
        Task.WaitAll [| second |] // ICED005: WaitAll
        let _ = Task.WaitAny [| second |] // ICED005: WaitAny
        let a = third.Result // ICED005: Result
        let b = first.GetAwaiter().GetResult() // ICED005: GetResult
        let c = Async.RunSynchronously work // ICED005: RunSynchronously
        second.GetAwaiter().GetResult() // ICED005: GetResult
        second.ConfigureAwait(false).GetAwaiter().GetResult() // ICED005: GetResult

        let d =
            work
            |> Async.RunSynchronously // ICED005: RunSynchronously

        return
            a
            + b
            + c
            + d
    }

let inAsync (first: Task<int>) =
    async {
        return first.Result // ICED005: Result
    }

let inFSharpCoreTask (first: Task<int>) =
    Microsoft.FSharp.Control.TaskBuilder.task {
        return first.Result // ICED005: Result
    }

let inColdTask (first: Task<int>) =
    coldTask {
        return first.Result // ICED005: Result
    }

let inCancellableValueTask (first: Task<int>) =
    cancellableValueTask {
        return first.Result // ICED005: Result
    }

let inLambda (items: Task<int> list) =
    task {
        return
            items
            |> List.map (fun item -> item.Result) // ICED005: Result
    }

let whenAny (first: Task<int>) (second: Task<int>) =
    task {
        let! _ = Task.WhenAny(first, second)
        return first.Result // ICED005: Result
    }

let elseBranch (first: Task<int>) =
    task {
        if first.IsCompleted then return 0 else return first.Result // ICED005: Result
    }

let eitherComplete (first: Task<int>) (second: Task<int>) =
    task {
        if
            first.IsCompleted
            || second.IsCompleted
        then
            return first.Result // ICED005: Result
        else
            return 0
    }

let outside (first: Task<int>) (work: Async<int>) =
    first.Wait()

    first.Result
    + first.GetAwaiter().GetResult()
    + Async.RunSynchronously work

let inSequence (items: Task<int> list) =
    seq {
        for item in items do
            yield item.Result
    }

let checkedFirst (first: Task<int>) (second: ValueTask<int>) =
    task {
        let a = if first.IsCompleted then first.Result else 0

        let b = if second.IsCompletedSuccessfully then second.Result else 0

        let c = if not first.IsCompleted then 0 else first.Result

        let d =
            if
                first.IsCompleted
                && a > 0
            then
                first.GetAwaiter().GetResult()
            else
                0

        return
            a
            + b
            + c
            + d
    }

let checkedAwaiter (first: Task<int>) =
    task {
        let awaiter = first.GetAwaiter()

        if awaiter.IsCompleted then
            return awaiter.GetResult()
        else
            return! first
    }

let afterWhenAll (first: Task<int>) (second: Task<string>) =
    cancellableTask {
        let! _ = Task.WhenAll(first, second)
        return $"{first.Result} {second.Result}"
    }

let afterAwait (first: Task<int>) =
    task {
        let! value = first

        return
            value
            + first.Result
    }

let awaited (first: Task<int>) (second: ValueTask<int>) (work: Async<int>) =
    cancellableTask {
        let! a = first
        let! b = second
        let! c = work

        return a + b + c
    }

let notCompleteOrOther flag (first: Task<int>) =
    task {
        if
            not first.IsCompleted
            || flag
        then
            return 0
        else
            return first.Result
    }

let nestedCondition flag (first: Task<int>) =
    task {
        if (if not first.IsCompleted then false else flag) then
            return 0
        else
            return first.Result // ICED005: Result
    }

let assigned (first: Task<int>) (second: Task<int>) =
    task {
        let mutable current = first
        let! _ = current
        current <- second
        return current.Result // ICED005: Result
    }

let polls (first: Task<int>) =
    task {
        let isComplete = first.Wait 0
        let _ = Task.WaitAny([| first :> Task |], 0)
        let _ = first.Wait 1 // ICED005: Wait
        return isComplete
    }

let configured (first: Task<int>) =
    task {
        let! _ = first.ConfigureAwait false
        return first.Result
    }

let configuredReceiver (first: Task<int>) =
    task {
        if first.IsCompleted then
            return first.ConfigureAwait(false).GetAwaiter().GetResult()
        else
            return 0
    }

let awaitTask (first: Task<int>) (second: Task<int>) =
    async {
        let! _ = Async.AwaitTask first

        let! _ =
            second
            |> Async.AwaitTask

        return
            first.Result
            + second.Result
    }

let whenAllList (first: Task<int>) (second: Task<int>) =
    task {
        let! _ =
            Task.WhenAll [
                first
                second
            ]

        return
            first.Result
            + second.Result
    }

let winner (first: Task<int>) (second: Task<int>) =
    task {
        let! complete = Task.WhenAny(first, second)
        return complete.Result
    }

let continueWith (first: Task<int>) =
    task {
        return!
            first.ContinueWith(fun (complete: Task<int>) ->
                complete.Result
                + 1
            )
    }

let faultedOrCanceled (first: Task<int>) =
    task {
        if first.IsFaulted then return first.Result
        elif first.IsCanceled then return first.Result
        else return 0
    }

let wrappedWhenAll (first: Task<int>) (second: Task<int>) =
    async {
        let! _ =
            Task.WhenAll(first, second)
            |> Async.AwaitTask

        return
            first.Result
            + second.Result
    }

let wrappedWhenAny (first: Task<int>) (second: Task<int>) =
    task {
        let! winner = Task.WhenAny(first, second).ConfigureAwait false
        return winner.Result
    }

let timeout (work: Task<int>) (limit: Task) =
    task {
        let! winner = Task.WhenAny(work, limit)

        if obj.ReferenceEquals(winner, work) then
            return work.Result
        else
            return 0
    }

let timeoutOperator (work: Task<int>) (limit: Task) =
    task {
        let! winner = Task.WhenAny(work, limit)

        if
            winner
            <> work
        then
            return work.Result // ICED005: Result
        else
            return work.Result
    }

let equalToUnknown (work: Task<int>) (other: Task<int>) =
    task {
        if work = other then
            return work.Result // ICED005: Result
        else
            return 0
    }

type Custom() =
    member _.ContinueWith(action: Func<Task<int>, int>, work: Task<int>) = action.Invoke work
    static member AwaitTask(work: Task<int>) = async { return work.Id }

let customAwaitTask (work: Task<int>) =
    async {
        let! _ = Custom.AwaitTask work
        return work.Result // ICED005: Result
    }

let customContinueWith (custom: Custom) (work: Task<int>) =
    task {
        return custom.ContinueWith((fun value -> value.Result), work) // ICED005: Result
    }

let pipes (first: Task<int>) (second: Task<int>) =
    task {
        let! winner =
            [|
                first
                second
            |]
            |> Task.WhenAny

        let! _ =
            [|
                first
                second
            |]
            |> Task.WhenAll

        return
            winner.Result
            + first.Result
            + second.Result
    }

let pipedWhenAny (first: Task<int>) (second: Task<int>) =
    task {
        let! _ =
            [
                first
                second
            ]
            |> Task.WhenAny

        return first.Result // ICED005: Result
    }

let pipedLambda (first: Task<int>) (second: Task<int>) =
    async {
        let! _ =
            first
            |> (fun value -> Async.AwaitTask(Task.WhenAny(value, second)))

        return first.Result // ICED005: Result
    }

let comparedWithBoolean (first: Task<int>) (second: Task<int>) =
    task {
        let a = if first.IsCompleted = true then first.Result else 0

        let b =
            if
                second.IsCompletedSuccessfully
                <> false
            then
                second.Result
            else
                0

        let c = if false = first.IsCompleted then 0 else first.Result
        let d = if first.IsCompleted = false then first.Result else 0 // ICED005: Result

        return
            a
            + b
            + c
            + d
    }

type Comparer() =
    static member ReferenceEquals(left: Task<int>, right: Task<int>) =
        left.AsyncState = right.AsyncState

let customEquality (first: Task<int>) (second: Task<int>) =
    task {
        let! winner = Task.WhenAny(first, second)

        if Comparer.ReferenceEquals(winner, first) then
            return first.Result // ICED005: Result
        else
            return 0
    }
