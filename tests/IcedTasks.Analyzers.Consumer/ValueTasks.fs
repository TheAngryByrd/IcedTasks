module ValueTaskExamples

open System
open System.Threading
open System.Threading.Tasks
open IcedTasks

#if RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

let twice (source: unit -> ValueTask<int>) =
    task {
        let pending = source ()
        let! a = pending
        let! b = pending // ICED002: pending
        return a + b
    }

let twiceFSharpCore (pending: ValueTask<int>) =
    Microsoft.FSharp.Control.TaskBuilder.task {
        let! a = pending
        let! b = pending // ICED002: pending
        return a + b
    }

let bindAndReturn (pending: ValueTask<int>) =
    cancellableTask {
        let! _ = pending
        return! pending // ICED002: pending
    }

let unitTwice (pending: ValueTask) =
    valueTask {
        do! pending
        do! pending // ICED002: pending
    }

let inAsync (pending: ValueTask<int>) =
    async {
        let! a =
            pending.AsTask()
            |> Async.AwaitTask

        return
            a
            + pending.Result // ICED002: pending, ICED005: Result
    }

let members (first: ValueTask<int>) (second: ValueTask<int>) (third: ValueTask<int>) =
    let task = first.AsTask()
    let awaiter = second.GetAwaiter()
    let kept = third.Preserve()

    [
        first.Result // ICED002: first
        second.Result // ICED002: second
        third.Result // ICED002: third
        task.Result
        awaiter.GetResult()
        kept.Result
        kept.Result
    ]

let configured (pending: ValueTask<int>) =
    task {
        let! a = pending.ConfigureAwait false
        let! b = pending // ICED002: pending
        return a + b
    }

let whenAny (pending: ValueTask<int>) =
    task {
        let! _ = Task.WhenAny(pending.AsTask(), Task.FromResult 0)
        return pending.Result // ICED002: pending, ICED005: Result
    }

let loop (pending: ValueTask<int>) =
    task {
        let mutable total = 0

        while total < 3 do
            let! next = pending // ICED002: pending

            total <-
                total
                + next

        return total
    }

let forLoop (pending: ValueTask<int>) =
    task {
        for _ in
            [
                1
                2
            ] do
            let! _ = pending // ICED002: pending
            ()
    }

let plainLoop (pending: ValueTask<int>) =
    let mutable total = 0

    for _ in 1..2 do
        total <-
            total
            + pending.Result // ICED002: pending

    total

let afterBranch flag (pending: ValueTask<int>) =
    task {
        let mutable total = 0

        if flag then
            let! first = pending
            total <- first

        let! last = pending // ICED002: pending

        return
            total
            + last
    }

let inHandler (pending: ValueTask<int>) =
    task {
        try
            return! pending
        with _ ->
            return! pending // ICED002: pending
    }

let nestedHot (pending: ValueTask<int>) =
    let first = task { return! pending }
    let second = task { return! pending } // ICED002: pending
    first, second

let nestedCold (pending: ValueTask<int>) =
    task {
        let! first = pending
        let! second = coldTask { return! pending } // ICED002: pending

        return
            first
            + second
    }

let both (pending: ValueTask<int>) =
    task {
        let! a = pending
        and! b = pending // ICED002: pending
        return a + b
    }

let onceInEachBranch flag (pending: ValueTask<int>) =
    task { if flag then return! pending else return! pending }

let onceInEachCase value (pending: ValueTask<int>) =
    cancellableTask {
        match value with
        | Some extra ->
            let! a = pending
            return a + extra
        | None -> return! pending
    }

let fastPath (pending: ValueTask<int>) =
    task {
        if pending.IsCompletedSuccessfully then
            return pending.Result
        else
            return! pending
    }

let converted (pending: ValueTask<int>) =
    task {
        let shared = pending.AsTask()
        let! a = shared
        let! b = shared
        return a + b
    }

let preserved (source: ValueTask<int>) =
    task {
        let shared = source.Preserve()
        let! a = shared
        let! b = shared
        return a + b
    }

let cancellable (work: CancellableValueTask<int>) =
    cancellableTask {
        let! a = work
        let! b = work
        return a + b
    }

let newInEachPass (source: unit -> ValueTask<bool>) =
    task {
        for _ in
            [
                1
                2
            ] do
            let pending = source ()
            let! _ = pending
            ()

        let mutable go = true

        while go do
            let! next = source ()
            go <- next
    }

let eachElement (items: ValueTask<int> list) =
    task {
        for item in items do
            let! _ = item
            ()
    }

let assignedAgain (source: unit -> ValueTask<bool>) =
    let mutable pending = source ()

    while pending.Result do
        pending <- source ()

let assignedAfterUse (source: unit -> ValueTask<int>) =
    let mutable pending = source ()
    let first = pending.Result
    pending <- source ()

    first
    + pending.Result

let oneOfTwoFunctions flag (pending: ValueTask<int>) =
    let direct () = pending.Result
    let started () = pending.AsTask().Result
    if flag then direct () else started ()

let shadowed (pending: ValueTask<int>) (other: ValueTask<int>) =
    task {
        let! a = pending
        let pending = other
        let! b = pending
        return a + b
    }

type Reader() =
    member _.Twice(source: ValueTask<int>) =
        source.Result
        + source.Result // ICED002: source

    member _.Once(source: ValueTask<int>) = source.Result

let assignedInEachBranch flag (source: unit -> ValueTask<int>) =
    let mutable pending = source ()
    let first = pending.Result

    if flag then pending <- source () else pending <- source ()

    first
    + pending.Result

let assignedInOneBranch flag (source: unit -> ValueTask<int>) =
    let mutable pending = source ()
    let first = pending.Result

    if flag then
        pending <- source ()

    first
    + pending.Result // ICED002: pending

let mutableTwice (source: unit -> ValueTask<int>) =
    let mutable pending = source ()

    pending.Result
    + pending.Result // ICED002: pending

let preservedThenAssigned (first: ValueTask<int>) (source: unit -> ValueTask<int>) =
    let mutable pending = first.Preserve()

    let start =
        pending.Result
        + pending.Result

    pending <- source ()

    start
    + pending.Result
    + pending.Result // ICED002: pending

let assignedThenPreserved (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first
    let start = pending.Result
    pending <- second.Preserve()

    start
    + pending.Result
    + pending.Result

let preservedFactory (source: unit -> ValueTask<int>) =
    let pending = (source ()).Preserve()

    pending.Result
    + pending.Result

let inMatchGuard flag (pending: ValueTask<int>) =
    match flag with
    | Some _ when pending.Result > 0 -> 1
    | None -> pending.Result
    | _ -> 0

let afterMatchGuard flag (pending: ValueTask<int>) =
    match flag with
    | Some _ when pending.Result > 0 -> 1
    | Some _ -> pending.Result // ICED002: pending
    | None -> 0

let conditionalOperand flag (first: ValueTask<int>) (second: ValueTask<int>) =
    task {
        let! _ = if flag then first else second
        return! first // ICED002: first
    }

let listLoop (pending: ValueTask<int>) = [
    for index in
        [
            1
            2
        ] do
        yield
            index
            + pending.Result // ICED002: pending
]

let sequenceLoop (pending: ValueTask<int>) =
    seq {
        for _ in
            [
                1
                2
            ] do
            yield pending.Result // ICED002: pending
    }

let sequenceWhile (next: unit -> bool) (pending: ValueTask<int>) =
    seq {
        while next () do
            yield pending.Result // ICED002: pending
    }

let collectionFunction (pending: ValueTask<int>) =
    [
        1
        2
    ]
    |> List.map (fun _ -> pending.Result) // ICED002: pending

let listOfNew (source: unit -> ValueTask<int>) = [
    for _ in
        [
            1
            2
        ] do
        let pending = source ()
        yield pending.Result
]

let sequenceOnce (pending: ValueTask<int>) = seq { yield pending.Result }

let mapFunction (items: ValueTask<int> list) =
    items
    |> List.map (fun pending -> pending.AsTask())

type IConsumer =
    abstract Take: ValueTask<int> -> int

let objectInLoop () = [
    for index in
        [
            1
            2
        ] do
        { new IConsumer with
            member _.Take pending =
                pending.Result
                + index
        }
]

let oneOfTwoMembers (pending: ValueTask<int>) =
    { new IConsumer with
        member _.Take _ = pending.Result
      interface IDisposable with
          member _.Dispose() =
              pending.Result
              |> ignore
    }

let oneMember (pending: ValueTask<int>) =
    { new IConsumer with
        member _.Take _ =
            pending.Result
            + pending.Result // ICED002: pending
    }

let boundCold (pending: ValueTask<int>) =
    task {
        let! first = coldTask { return! pending }
        let! second = pending // ICED002: pending

        return
            first
            + second
    }

let whileBang (pending: ValueTask<bool>) =
    task {
        while! pending do // ICED002: pending
            ()
    }

let delegates (pending: ValueTask<int>) =
    let first = Func<int>(fun () -> pending.Result)
    let second = Func<int>(fun () -> pending.Result)
    first, second

let preservedOnOnePath flag (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first.Preserve()

    if flag then
        pending.Result
        |> ignore
    else
        pending <- second

    pending.Result

let preservedInBothBranches flag (first: ValueTask<int>) (second: ValueTask<int>) =
    let pending = if flag then first.Preserve() else second.Preserve()

    pending.Result
    + pending.Result

let preservedInOneBranch flag (first: ValueTask<int>) (second: ValueTask<int>) =
    let pending = if flag then first.Preserve() else second

    pending.Result
    + pending.Result // ICED002: pending

[<AbstractClass>]
type Wrapper(value: int) =
    member _.Value = value
    abstract Run: unit -> int

let constructorArgument (pending: ValueTask<int>) =
    let wrapper =
        { new Wrapper(pending.Result) with
            member _.Run() = 0
        }

    wrapper.Value
    + pending.Result // ICED002: pending

let discardedConfiguration (pending: ValueTask<int>) =
    let _ = pending.ConfigureAwait false
    pending.AsTask()

let configuredTwice (pending: ValueTask<int>) =
    task {
        let! first = pending.ConfigureAwait false
        let! second = pending.ConfigureAwait false // ICED002: pending

        return
            first
            + second
    }

let configuredAwaiter (pending: ValueTask<int>) =
    let first = pending.ConfigureAwait(false).GetAwaiter().GetResult()

    first
    + pending.Result // ICED002: pending

let assignedInHandler (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first

    try
        pending.Result
        |> ignore
    with _ ->
        pending <- second

    pending.Result // ICED002: pending

let assignedInBuilderHandler (first: ValueTask<int>) (second: ValueTask<int>) =
    task {
        let mutable pending = first

        try
            let! _ = pending
            ()
        with _ ->
            pending <- second

        return! pending // ICED002: pending
    }

let assignedOnBothPaths (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first

    try
        pending.Result
        |> ignore

        pending <- second
    with _ ->
        pending <- second

    pending.Result

let assignedInWhile count (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first
    let mutable index = 0
    let value = pending.Result

    while index < count do
        pending <- next ()
        index <- index + 1

    value
    + pending.Result // ICED002: pending

let assignedInFor count (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first
    let value = pending.Result

    for _ in 1..count do
        pending <- next ()

    value
    + pending.Result // ICED002: pending

let assignedInBuilderWhile count (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    task {
        let mutable pending = first
        let mutable index = 0
        let! value = pending

        while index < count do
            pending <- next ()
            index <- index + 1

        let! last = pending // ICED002: pending

        return
            value
            + last
    }

let assignedAfterEachRead count (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first
    let mutable total = 0

    for _ in 1..count do
        total <-
            total
            + pending.Result

        pending <- next ()

    total
    + pending.Result

let returnedReader (pending: ValueTask<int>) =
    let _ = task { return fun () -> pending.Result } // ICED005: Result
    pending.Result

let assignmentCanFail (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first
    let value = pending.Result

    try
        pending <- next ()
        value
    with _ ->
        pending.Result // ICED002: pending

let consumedInBuilderHandler (first: Task<int>) (pending: ValueTask<int>) =
    task {
        try
            let! _ = first
            ()
        with _ ->
            let! _ = pending
            ()

        return! pending // ICED002: pending
    }

let assignmentFailsAfterRead (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first

    try
        let value = pending.Result
        pending <- next ()
        value
    with _ ->
        pending.Result // ICED002: pending

let assignmentFailsInBuilder (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    task {
        let mutable pending = first

        try
            let! value = pending
            pending <- next ()
            return value
        with _ ->
            return! pending // ICED002: pending
    }

let assignmentFailsBeforeFinally (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first

    try
        let value = pending.Result
        pending <- next ()
        value
    finally
        pending.Result // ICED002: pending
        |> ignore

let assignmentFailsBeforeBuilderFinally (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    task {
        let mutable pending = first

        try
            let! value = pending
            pending <- next ()
            return value
        finally
            pending.AsTask() // ICED002: pending
            |> ignore
    }

let assignedBeforeTry (first: ValueTask<int>) (second: ValueTask<int>) (work: unit -> int) =
    let mutable pending = first
    let value = pending.Result
    pending <- second

    try
        value
        + work ()
    with _ ->
        pending.Result

let assignedInTry (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first
    let value = pending.Result

    try
        pending <- second
    finally
        ignore value

    pending.Result

let resultOfTryFinally (pending: ValueTask<int>) =
    task {
        let! first =
            (try
                pending
             finally
                 ())

        let! second = pending // ICED002: pending

        return
            first
            + second
    }

let assignedInFinally (first: ValueTask<int>) (second: ValueTask<int>) =
    task {
        let mutable pending = first

        let! value =
            (try
                pending
             finally
                 pending <- second)

        let! last = pending

        return
            value
            + last
    }

let resultOfRecursiveBinding (pending: ValueTask<int>) =
    task {
        let! first =
            (let rec count value =
                if value = 0 then 0 else count (value - 1)

             if count 3 = 0 then pending else pending)

        let! second = pending // ICED002: pending

        return
            first
            + second
    }

let preservedInTry (first: ValueTask<int>) =
    let pending =
        try
            first.Preserve()
        finally
            ()

    pending.Result
    + pending.Result

let preservedAssignmentFails
    (first: ValueTask<int>)
    (second: ValueTask<int>)
    (next: unit -> ValueTask<int>)
    =
    let mutable pending = first.Preserve()

    try
        pending <- second
        let value = pending.Result
        pending <- next().Preserve()
        value
    with _ ->
        pending.Result // ICED002: pending

let branchThrows isCanceled (pending: ValueTask<int>) =
    if isCanceled then
        pending.AsTask()
        |> ignore

        raise (System.OperationCanceledException())

    pending.Result

let branchFails isCanceled (pending: ValueTask<int>) =
    task {
        if isCanceled then
            pending.AsTask()
            |> ignore

            failwith "canceled"

        return! pending
    }

let throwInHandledTry isCanceled (pending: ValueTask<int>) =
    try
        if isCanceled then
            pending.AsTask()
            |> ignore

            raise (System.OperationCanceledException())
    with _ ->
        ()

    pending.Result // ICED002: pending

let handlerReadsAfterThrow (pending: ValueTask<int>) =
    try
        pending.AsTask()
        |> ignore

        failwith "failed"
    with _ ->
        pending.Result // ICED002: pending

let failedTask isCanceled (pending: ValueTask<int>) =
    let failed =
        task {
            if isCanceled then
                pending.AsTask()
                |> ignore

                failwith "canceled"
        }

    failed, pending.Result // ICED002: pending

let assignedOnOnePath flag (first: ValueTask<int>) (source: unit -> ValueTask<int>) =
    let mutable pending = first
    let value = pending.Result
    pending <- if flag then source () else pending

    value
    + pending.Result // ICED002: pending

let replacedPreserved
    (first: ValueTask<int>)
    (second: ValueTask<int>)
    (work: unit -> unit)
    (next: unit -> ValueTask<int>)
    =
    let mutable pending = first.Preserve()

    try
        pending <- second
        work ()
        pending <- next().Preserve()
        0
    with _ ->
        pending.Result
        + pending.Result // ICED002: pending

let innerHandlerAssigns (first: ValueTask<int>) (second: ValueTask<int>) (work: unit -> unit) =
    let mutable pending = first

    try
        try
            pending.Result
            |> ignore

            work ()
        with _ ->
            pending <- second
    finally
        pending.Result // ICED002: pending
        |> ignore

let innerFinalizerAssigns (first: ValueTask<int>) (second: ValueTask<int>) (work: unit -> unit) =
    let mutable pending = first

    try
        try
            pending.Result
            |> ignore

            work ()
        finally
            pending <- second
    finally
        work ()

    pending.Result

let innerFinalizerReads (pending: ValueTask<int>) (work: unit -> unit) =
    try
        try
            work ()
            failwith "failed"
        finally
            pending.Result
            |> ignore
    with _ ->
        pending.Result // ICED002: pending

let tryInHandler (pending: ValueTask<int>) (work: unit -> int) =
    try
        work ()
    with _ ->
        try
            pending.Result
        with _ ->
            pending.Result // ICED002: pending

let tryInFinalizer (pending: ValueTask<int>) (work: unit -> unit) =
    try
        work ()
    finally
        try
            work ()
        finally
            pending.Result
            |> ignore

let assignedFromHandler (first: ValueTask<int>) (source: unit -> ValueTask<int>) =
    let mutable pending = first
    let value = pending.Result

    pending <-
        try
            source ()
        with _ ->
            pending

    value
    + pending.Result // ICED002: pending

let assignedFromTryFinally (first: ValueTask<int>) (work: unit -> unit) =
    let mutable pending = first
    let value = pending.Result

    pending <-
        try
            pending
        finally
            work ()

    value
    + pending.Result // ICED002: pending

let unreachableRead (pending: ValueTask<int>) =
    try
        failwith "stop"

        pending.AsTask()
        |> ignore
    with _ ->
        pending.Result
        |> ignore

let unreachableBranches flag (pending: ValueTask<int>) =
    try
        if flag then failwith "first" else failwith "second"

        match flag with
        | true ->
            pending.Result
            |> ignore
        | false -> ()
    with _ ->
        pending.Result
        |> ignore

let assignmentAfterRead flag (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first

    pending <-
        if flag then
            pending.AsTask()
            |> ignore

            next ()
        else
            pending

    pending.Result

let assignmentInHandler
    flag
    (first: ValueTask<int>)
    (next: unit -> ValueTask<int>)
    (work: unit -> unit)
    =
    let mutable pending = first

    pending <-
        if flag then
            try
                work ()
                next ()
            with _ ->
                pending.AsTask()
                |> ignore

                next ()
        else
            pending

    pending.Result

let assignmentKeepsRead flag (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first

    pending <-
        if flag then
            next ()
        else
            pending.AsTask()
            |> ignore

            pending

    pending.Result // ICED002: pending

let assignmentWithFinalizer (first: ValueTask<int>) (next: unit -> ValueTask<int>) =
    let mutable pending = first
    let value = pending.Result

    pending <-
        try
            next ()
        finally
            pending.AsTask() // ICED002: pending
            |> ignore

    value
    + pending.Result

let preservedOrThrows ok (first: ValueTask<int>) =
    let pending = if ok then first.Preserve() else failwith "closed"

    pending.Result
    + pending.Result

let preservedAssignment flag (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first.Preserve()

    if flag then
        pending <- if flag then second.Preserve() else pending

    pending.Result
    + pending.Result

let replacedInOneBranch flag (first: ValueTask<int>) (second: ValueTask<int>) =
    let mutable pending = first.Preserve()

    if flag then
        pending <- second

    pending.Result
    + pending.Result // ICED002: pending

let pipedRaise flag (error: exn) (pending: ValueTask<int>) =
    if flag then
        pending.AsTask()
        |> ignore

        error
        |> raise

    pending.Result

let leftPipedRaise flag (error: exn) (pending: ValueTask<int>) =
    if flag then
        pending.AsTask()
        |> ignore

        raise
        <| error

    pending.Result

let conditionalReceiver flag (pending: ValueTask<int>) (other: ValueTask<int>) =
    let first = (if flag then pending else other).Result

    first
    + pending.Result // ICED002: pending

let conditionalConfigured flag (pending: ValueTask<int>) (other: ValueTask<int>) =
    task {
        let! first = (if flag then pending else other).ConfigureAwait false

        return
            first
            + pending.Result // ICED002: pending, ICED005: Result
    }

let conditionalState flag (pending: ValueTask<int>) (other: ValueTask<int>) =
    let isComplete = (if flag then pending else other).IsCompleted

    isComplete, pending.Result

let finalizerReadsKeptValue (work: unit -> unit) (first: ValueTask<int>) =
    let mutable pending = first

    pending <-
        try
            work ()
            pending
        finally
            pending.AsTask()
            |> ignore

    pending.Result // ICED002: pending
