namespace IcedTasks.Polyfill.RuntimeTask

#if NET11_0_OR_GREATER

open System
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks
open IcedTasks

/// <summary>A runtime-async <c>tailCallCancellableTask</c> that a tail <c>return!</c> can run as a step of a chain.</summary>
[<Sealed>]
type RuntimeTailCallable<'T>() =
    inherit FSharpFunc<CancellationToken, Task<'T>>()

    /// <summary>The runtime-async method of the computation. <c>Run</c> sets it once, after it makes the object.</summary>
    /// <remarks>Invoke the callable as a function. The callable checks cancellation before it calls <c>Body</c>.
    /// Only the builder and its driver supply the state for a tail call.</remarks>
    [<DefaultValue(false)>]
    val mutable Body: CancellationToken -> Task<'T>

    member internal this.InvokeStep(cancellationToken: CancellationToken) =
        let task =
            if cancellationToken.IsCancellationRequested then
                Task.FromCanceled<'T>(cancellationToken)
            else
                this.Body cancellationToken

        if isNull (box task) then
            invalidOp "A runtime tail-call step returned a null task."

        task

    /// <summary>Starts the computation with the supplied token.</summary>
    override this.Invoke(cancellationToken) = this.InvokeStep(cancellationToken)

[<Sealed>]
type internal RuntimeTailCallLoop(driver: obj, parent: RuntimeTailCallLoop | null) =
    member _.Driver = driver
    member _.Parent = parent
    member val Step = 0L with get, set
    member val Frame = 0n with get, set
    member val Handback: obj | null = null with get, set
    member val Flow = Unchecked.defaultof<TailCallFlow> with get, set

    member this.GiveBack(next: RuntimeTailCallable<'T>) =
        this.Flow <- TailCallFlow.Capture()
        this.Handback <- box next

    member this.Owns(driver, step) =
        Object.ReferenceEquals(this.Driver, driver)
        && this.Step = step

/// <summary>The tail-call state of one thread. It carries a tail call from <c>ReturnFromFinal</c> to <c>Run</c>,
/// the depth and the driver from a caller to the <c>Body</c> that it calls next,
/// and a tail call from a driven step back to the loop that calls it.</summary>
/// <remarks>Each value is set and read on the same thread.</remarks>
[<Sealed>]
type RuntimeTailCallState private () =
    [<ThreadStatic; DefaultValue>]
    static val mutable private current: RuntimeTailCallState | null

    [<DefaultValue>]
    val mutable internal Owner: obj | null

    [<DefaultValue>]
    val mutable internal Depth: int

    [<DefaultValue>]
    val mutable internal Driver: obj | null

    [<DefaultValue>]
    val mutable internal Step: int64

    [<DefaultValue>]
    val mutable internal Next: obj | null

    [<DefaultValue>]
    val mutable internal Active: RuntimeTailCallLoop | null

    // A runtime-async continuation restores the step number in a new frame. Never dereference the saved address.
    static member internal Frame(step: byref<int64>) =
        Unsafe.ByteOffset(&Unsafe.NullRef<int64>(), &step)

    member private this.ClearEntry() =
        this.Owner <- null
        this.Depth <- 0
        this.Driver <- null
        this.Step <- 0L

    /// <summary>Takes the depth and driver for this body and clears the entry before user code runs.</summary>
    member this.EnterStep(owner: obj, step: byref<int64>) =
        let owned = Object.ReferenceEquals(this.Owner, owner)
        let depth = if owned then this.Depth else 0
        let driver = if owned then this.Driver else null

        if not (isNull driver) then
            step <- this.Step
            (nonNull this.Active).Frame <- RuntimeTailCallState.Frame(&step)

        this.ClearEntry()
        this.Next <- null
        struct (depth, driver)

    /// <summary>Gives the tail call to the current body of the builder.</summary>
    member this.SetNext(callee: RuntimeTailCallable<'T>) = this.Next <- box callee

    /// <summary>Takes the tail call from the current body of the builder.</summary>
    member this.TakeNext() =
        let next = this.Next
        this.Next <- null
        next

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member private Create() =
        let state = RuntimeTailCallState()
        RuntimeTailCallState.current <- state
        state

    /// <summary>The state of the current thread.</summary>
    static member Current: RuntimeTailCallState =
        match RuntimeTailCallState.current with
        | null -> RuntimeTailCallState.Create()
        | state -> state

    /// <summary>Calls the <c>Body</c> of <paramref name="callee"/> as step <paramref name="step"/> of the chain of
    /// <paramref name="driver"/>.</summary>
    [<System.Diagnostics.StackTraceHidden>]
    member internal state.CallStep
        (
            callee: RuntimeTailCallable<'T>,
            depth: int,
            driver: obj | null,
            step: int64,
            cancellationToken: CancellationToken
        ) : Task<'T> =
        state.Owner <- box callee
        state.Depth <- depth
        state.Driver <- driver
        state.Step <- step

        try
            callee.InvokeStep(cancellationToken)
        finally
            // A body that is not from Run does not clear the state at its start.
            state.ClearEntry()

/// <summary>Runs the steps of a tail-call chain with bounded stack use.</summary>
/// <remarks>A synchronous step gives the next step back to the loop.
/// A resumed step with enough stack space starts the callee where it resumed.
/// With little stack space, the step gives the callee back to its loop on this thread if possible.
/// Otherwise, a thread pool worker starts the callee with the flow state of the step.
/// Only the latest step can publish a result. A queue or worker setup failure faults the chain.</remarks>
[<Sealed>]
type RuntimeTailCallDriver<'T> private (cancellationToken: CancellationToken) =
    let mutable promise = AsyncTaskMethodBuilder<'T>.Create()

    // A step number or queue reservation must not repeat while an earlier observer waits.
    let mutable started = 0L

    /// Completes the chain with the outcome of step number `number`, if no later step has started or reserved a number.
    member private this.Complete(step: Task<'T>, number: int64) =
        if Volatile.Read(&started) = number then
            match
                (try
                    Ok(step.GetAwaiter().GetResult())
                 with e ->
                     Error e)
            with
            | Ok result -> promise.SetResult result
            | Error e -> promise.SetException e

    member private this.Loop(first: RuntimeTailCallable<'T>) =
        let state = RuntimeTailCallState.Current
        let entry = TailCallFlow.Capture()
        let loop = RuntimeTailCallLoop(this, state.Active)
        let mutable current = first
        let mutable running = true

        while running do
            let number =
                Volatile.Read(&started)
                + 1L

            Volatile.Write(&started, number)
            loop.Step <- number
            state.Active <- loop

            let step =
                try
                    try
                        state.CallStep(current, 0, box this, number, cancellationToken)
                    with e ->
                        Task.FromException<'T> e
                finally
                    state.Active <- loop.Parent

            match loop.Handback with
            | null ->
                running <- false

                if step.IsCompleted then
                    this.Complete(step, number)
                else
                    // An observer that captures the loop context keeps the previous step's AsyncLocal values alive.
                    step
                        .ConfigureAwait(false)
                        .GetAwaiter()
                        .UnsafeOnCompleted(fun () -> this.Complete(step, number))
            | next ->
                loop.Handback <- null
                loop.Flow.Apply()
                current <- next :?> RuntimeTailCallable<'T>

        entry.Apply()

    member private this.Queue(next: RuntimeTailCallable<'T>, number: int64) =
        let flow = TailCallFlow.Capture()

        let reservation =
            number
            + 1L

        // The old observer can run before the worker starts its first step.
        Volatile.Write(&started, reservation)

        let run _ =
            try
                let entry = TailCallFlow.Capture()

                try
                    flow.Apply()
                    this.Loop next
                finally
                    entry.Apply()
            with error ->
                if Volatile.Read(&started) = reservation then
                    promise.SetException error

        try
            let queued = ThreadPool.UnsafeQueueUserWorkItem(WaitCallback(run), null)

            if not queued then
                promise.SetException(
                    InvalidOperationException("The thread pool rejected a tail call.")
                )
        with error ->
            promise.SetException error

    /// <summary>Continues the chain with <paramref name="next"/>, the tail call of step <paramref name="step"/>.</summary>
    /// <remarks>Pass the same local variable to <c>EnterStep</c> and <c>HandOver</c>.
    /// The original frame returns the callee to its loop.
    /// A continuation with little stack space uses the matching loop on this thread or queues the callee on the thread pool.</remarks>
    member this.HandOver(next: RuntimeTailCallable<'T>, step: byref<int64>) =
        let state = RuntimeTailCallState.Current

        let number = step

        match state.Active with
        | loop when
            not (isNull loop)
            && (nonNull loop).Owns(this, number)
            && (nonNull loop).Frame = RuntimeTailCallState.Frame(&step)
            ->
            (nonNull loop).GiveBack next
        | _ when CancellableTaskTailCallDepth.HasStackRoom() -> this.Loop next
        | active ->
            let mutable target = active

            while not (isNull target)
                  && not ((nonNull target).Owns(this, number)) do
                target <- (nonNull target).Parent

            match target with
            | null -> this.Queue(next, number)
            | loop -> loop.GiveBack next

    /// <summary>Binds the callee if the depth and stack permit it. Otherwise, starts a driver.</summary>
    static member BindOrDrive
        (state: RuntimeTailCallState, callee: RuntimeTailCallable<'T>, depth, ct)
        =
        // A direct await of a non-async helper adds a TransparentAwait frame at each depth on .NET 11.
        let task =
            if
                depth < CancellableTaskTailCallDepth.Bind
                && CancellableTaskTailCallDepth.HasStackRoom()
            then
                state.CallStep(callee, depth + 1, null, 0L, ct)
            else
                RuntimeTailCallDriver<'T>.Drive(callee, ct)

        ValueTuple<Task<'T>>(task)

    /// <summary>Runs <paramref name="first"/> and each step that it hands over, and returns the result of the last step.</summary>
    static member Drive
        (first: RuntimeTailCallable<'T>, cancellationToken: CancellationToken)
        : Task<'T> =
        let driver = RuntimeTailCallDriver<'T>(cancellationToken)
        let task = driver.Task
        driver.Loop first
        task

    member private _.Task = promise.Task

#endif
