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
    /// <remarks>To run it as a step of a chain, set <see cref="P:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallState.Current"/>
    /// with this object as <c>Owner</c> just before the call.</remarks>
    [<DefaultValue(false)>]
    val mutable Body: CancellationToken -> Task<'T>

    member inline internal this.InvokeStep(cancellationToken) =
        let task = this.Body cancellationToken

        if isNull (box task) then
            invalidOp "A runtime tail-call step returned a null task."

        task

    /// <summary>Starts the computation with the supplied token.</summary>
    override this.Invoke(cancellationToken) = this.InvokeStep(cancellationToken)

/// <summary>The tail-call state of one thread. It carries a tail call from <c>ReturnFromFinal</c> to <c>Run</c>,
/// the depth and the driver from a caller to the <c>Body</c> that it calls next,
/// and a tail call from a driven step back to the loop that calls it.</summary>
/// <remarks>Each value is set and read on the same thread.</remarks>
[<Sealed>]
type RuntimeTailCallState private () =
    [<ThreadStatic; DefaultValue>]
    static val mutable private current: RuntimeTailCallState | null

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/> whose <c>Body</c> the caller calls next.
    /// Only that body reads <c>Depth</c> and <c>Driver</c>.</summary>
    [<DefaultValue>]
    val mutable Owner: obj | null

    /// <summary>The number of tail calls in a row that the next <c>Body</c> continues.</summary>
    [<DefaultValue>]
    val mutable Depth: int

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallDriver`1"/> of the next <c>Body</c>, or null.</summary>
    [<DefaultValue>]
    val mutable Driver: obj | null

    /// <summary>The number of the next <c>Body</c> in the chain of <c>Driver</c>.</summary>
    [<DefaultValue>]
    val mutable Step: int64

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/> that <c>ReturnFromFinal</c> gives to <c>Run</c>, or null.</summary>
    [<DefaultValue>]
    val mutable Next: obj | null

    /// <summary>The driver whose loop is in a <c>Body</c> call on this thread, or null.</summary>
    [<DefaultValue>]
    val mutable Calling: obj | null

    /// <summary>The number of the step that the loop of <c>Calling</c> calls.</summary>
    [<DefaultValue>]
    val mutable CallingStep: int64

    /// <summary>The location of the step number that <c>EnterStep</c> records and the loop restores after a nested call.</summary>
    [<DefaultValue>]
    val mutable internal CallingFrame: nativeint

    // A runtime-async continuation restores the step number in a new frame. Never dereference the saved address.
    static member internal Frame(step: byref<int64>) =
        Unsafe.ByteOffset(&Unsafe.NullRef<int64>(), &step)

    /// <summary>Records the location of the step number in the original call to the body.</summary>
    member this.EnterStep(step: byref<int64>) =
        step <- this.Step
        this.CallingFrame <- RuntimeTailCallState.Frame(&step)

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/> that step <c>CallingStep</c>
    /// gives back to the loop of <c>Calling</c> before the <c>Body</c> call returns, or null.</summary>
    [<DefaultValue>]
    val mutable Handback: obj | null

    /// <summary>The flow state of the step that set <c>Handback</c>, at its tail call.</summary>
    [<DefaultValue>]
    val mutable HandbackFlow: TailCallFlow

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
    static member internal CallStep
        (
            callee: RuntimeTailCallable<'T>,
            driver: obj | null,
            step: int64,
            cancellationToken: CancellationToken
        ) : Task<'T> =
        let state = RuntimeTailCallState.Current
        state.Owner <- box callee
        state.Depth <- 0
        state.Driver <- driver
        state.Step <- step

        try
            callee.InvokeStep(cancellationToken)
        finally
            // A body that is not from Run does not clear the state at its start.
            state.Owner <- null
            state.Driver <- null
            state.Step <- 0L

/// <summary>Runs the steps of a tail-call chain with bounded stack use.</summary>
/// <remarks>A synchronous step gives the next step back to the loop.
/// A resumed step starts the callee on the thread and scheduler where it resumed.
/// If stack space is low and the original loop still calls that step, the loop starts the callee after the step returns.
/// Only the loop that started the last step completes the task of the chain.</remarks>
[<Sealed>]
type RuntimeTailCallDriver<'T> private (cancellationToken: CancellationToken) =
    let mutable promise = AsyncTaskMethodBuilder<'T>.Create()

    // One loop at a time writes it, before it starts a step. Loops and continuations on other threads read it.
    // A number must not repeat while the observer of an older step waits.
    let mutable started = 0L

    /// Completes the chain with the outcome of step number `number`, if no later step started.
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
        let mutable current = first
        let mutable running = true

        while running do
            let number =
                Volatile.Read(&started)
                + 1L

            Volatile.Write(&started, number)
            // An AsyncLocal change callback can start another chain, or resume an older step, on this thread inside the Body call.
            let calling = state.Calling
            let callingStep = state.CallingStep
            let callingFrame = state.CallingFrame
            let handback = state.Handback
            let handbackFlow = state.HandbackFlow
            state.Calling <- box this
            state.CallingStep <- number
            state.Handback <- null
            let mutable next = null
            let mutable flow = Unchecked.defaultof<TailCallFlow>

            let step =
                try
                    try
                        RuntimeTailCallState.CallStep(current, box this, number, cancellationToken)
                    with e ->
                        Task.FromException<'T> e
                finally
                    next <- state.Handback
                    flow <- state.HandbackFlow
                    state.Calling <- calling
                    state.CallingStep <- callingStep
                    state.CallingFrame <- callingFrame
                    state.Handback <- handback
                    state.HandbackFlow <- handbackFlow

            match next with
            | null ->
                running <- false

                if step.IsCompleted then
                    this.Complete(step, number)
                else
                    step.ContinueWith(
                        (fun (completed: Task<'T>) -> this.Complete(completed, number)),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default
                    )
                    |> ignore
            | next ->
                flow.Apply()
                current <- next :?> RuntimeTailCallable<'T>

        entry.Apply()

    /// <summary>Continues the chain with <paramref name="next"/>, the tail call of step <paramref name="step"/>.</summary>
    /// <remarks>Pass the same local variable to <c>EnterStep</c> and <c>HandOver</c>.
    /// The original frame returns the callee to its loop.
    /// A continuation starts the callee where it resumed, unless the stack is low and the original loop can take the call.</remarks>
    member this.HandOver(next: RuntimeTailCallable<'T>, step: byref<int64>) =
        let state = RuntimeTailCallState.Current

        if
            Object.ReferenceEquals(state.Calling, this)
            && state.CallingStep = step
            && (state.CallingFrame = RuntimeTailCallState.Frame(&step)
                || not (CancellableTaskTailCallDepth.HasStackRoom()))
        then
            state.Handback <- box next
            state.HandbackFlow <- TailCallFlow.Capture()
        else
            this.Loop next

    /// <summary>Runs <paramref name="first"/> and each step that it hands over, and returns the result of the last step.</summary>
    static member Drive
        (first: RuntimeTailCallable<'T>, cancellationToken: CancellationToken)
        : Task<'T> =
        let driver = RuntimeTailCallDriver<'T>(cancellationToken)
        let task = driver.Task
        driver.Loop first
        task

    member private _.Task = promise.Task

/// <summary>A CancellableTask as a source of the runtime-async <c>tailCallCancellableTask</c>.</summary>
/// <remarks>The source keeps the CancellableTask object, so that a tail <c>return!</c> can find out if it is a
/// <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/>.</remarks>
[<Struct; NoComparison; NoEquality>]
type RuntimeCancellableTaskSource<'T> = {
    /// The CancellableTask.
    CancellableTask: CancellationToken -> Task<'T>
}

#endif
