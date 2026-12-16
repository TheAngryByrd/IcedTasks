namespace IcedTasks

open System
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks

/// <summary>A CancellableTask that a tail <c>return!</c> in <c>tailCallCancellableTask</c> can continue in place.</summary>
/// <remarks>Only the last step supplies the result of the chain. A step that suspends
/// also completes its private task when it hands over or finishes.</remarks>
[<AbstractClass>]
type TailCallableCancellableTask<'T>() =
    inherit FSharpFunc<CancellationToken, Task<'T>>()

    /// <summary>Starts this computation so that it completes <paramref name="promise"/>.</summary>
    /// <param name="cancellationToken">The token of the chain.</param>
    /// <param name="promise">The method builder for the shared result of the chain.
    /// Its task must already exist.</param>
    abstract StartTailCall:
        cancellationToken: CancellationToken * promise: AsyncTaskMethodBuilder<'T> -> unit

    /// <summary>Starts this computation with its own task, as the tail call at <paramref name="depth"/> of a chain.</summary>
    abstract InvokeAtDepth: cancellationToken: CancellationToken * depth: int -> Task<'T>

/// <summary>Limits for tail calls in <c>tailCallCancellableTask</c>.</summary>
[<RequireQualifiedAccess>]
module CancellableTaskTailCallDepth =

    /// <summary>The name of the <see cref="T:System.AppContext"/> setting for <see cref="P:IcedTasks.CancellableTaskTailCallDepth.Bind"/>.</summary>
    [<Literal>]
    let SettingName = "IcedTasks.CancellableTask.TailCallBindDepth"

    /// <summary>The name of the environment variable for <see cref="P:IcedTasks.CancellableTaskTailCallDepth.Bind"/>.
    /// The library reads it only when the AppContext setting is not set.</summary>
    [<Literal>]
    let EnvironmentVariableName = "IcedTasks__CancellableTask__TailCallBindDepth"

    /// <summary>The value of <see cref="P:IcedTasks.CancellableTaskTailCallDepth.Bind"/> when the application does not set it.</summary>
    [<Literal>]
    let DefaultBind = 64

    let private parse (value: obj) =
        match value with
        | :? int as depth when depth >= 0 -> Some depth
        | :? string as text ->
            match Int32.TryParse text with
            | true, depth when depth >= 0 -> Some depth
            | _ -> None
        | _ -> None

    let private readSetting () =
        match AppContext.GetData SettingName with
        | null ->
            match Environment.GetEnvironmentVariable EnvironmentVariableName with
            | null -> DefaultBind
            | text ->
                parse text
                |> Option.defaultValue DefaultBind
        | value ->
            parse value
            |> Option.defaultValue DefaultBind

    /// <summary>The number of tail calls in a row that bind the callee and keep their frames.
    /// After this number, a chain hands its task to each callee, so stack and heap stay constant.</summary>
    /// <remarks>The value comes from the <c>IcedTasks.CancellableTask.TailCallBindDepth</c> AppContext setting,
    /// or else from the <c>IcedTasks__CancellableTask__TailCallBindDepth</c> environment variable.
    /// The library reads it once, at the first tail call.</remarks>
    let Bind = readSetting ()

    /// <summary>True when the current thread has enough stack to bind one more tail call.</summary>
    let inline HasStackRoom () =
        RuntimeHelpers.TryEnsureSufficientExecutionStack()

/// <summary>The flow state of a step at its tail call: its execution context, whether its flow is suppressed,
/// and its synchronization context.</summary>
/// <remarks>When a step queues its callee, the method builder restores the thread state before the loop starts the callee.
/// A resumed step with sufficient stack space can start its callee before it returns.</remarks>
[<Struct; NoComparison; NoEquality>]
type TailCallFlow = {
    /// The execution context of the step, captured with flow enabled.
    Context: ExecutionContext | null
    /// True when the step suppressed the flow of its execution context.
    FlowSuppressed: bool
    /// The synchronization context of the step.
    SynchronizationContext: SynchronizationContext | null
} with

    /// <summary>Captures the flow state of the current thread.</summary>
    static member Capture() : TailCallFlow =
        let suppressed = ExecutionContext.IsFlowSuppressed()
        // ExecutionContext.Capture returns null while flow is suppressed.
        if suppressed then
            ExecutionContext.RestoreFlow()

        let context = ExecutionContext.Capture()

        if suppressed then
            ExecutionContext.SuppressFlow()
            |> ignore

        {
            Context = context
            FlowSuppressed = suppressed
            SynchronizationContext = SynchronizationContext.Current
        }

    /// <summary>Makes the captured flow state the state of the current thread.</summary>
    member this.Apply() =
        match this.Context with
        | null -> ()
        | context ->
            if not (Object.ReferenceEquals(context, ExecutionContext.Capture())) then
                ExecutionContext.Restore context

        if
            this.FlowSuppressed
            && not (ExecutionContext.IsFlowSuppressed())
        then
            ExecutionContext.SuppressFlow()
            |> ignore

        if
            not (
                Object.ReferenceEquals(SynchronizationContext.Current, this.SynchronizationContext)
            )
        then
            SynchronizationContext.SetSynchronizationContext this.SynchronizationContext

/// <summary>A tail call that waits for the loop of its chain.</summary>
[<Struct; NoComparison; NoEquality>]
type internal PendingTailCall = {
    Callee: obj | null
    Token: CancellationToken
    Flow: TailCallFlow
}

/// <summary>Runs the tail calls of one chain in a loop on the current thread.</summary>
/// <remarks>A chain of tail calls that complete synchronously then uses constant stack.</remarks>
[<AbstractClass; Sealed>]
type CancellableTaskTailCall<'T> private () =

    [<ThreadStatic; DefaultValue>]
#if NULLABLE
    static val mutable private driving: Task<'T> | null
#else
    static val mutable private driving: Task<'T>
#endif

    [<ThreadStatic; DefaultValue>]
    static val mutable private pending: PendingTailCall

    /// <summary>Continues the chain that owns <paramref name="promise"/> with <paramref name="callee"/>.</summary>
    /// <remarks>Call this as the last action of a step. If this thread already runs the loop for the chain, and the step
    /// did not suspend or the stack is low, the loop starts the callee after the current step returns. Otherwise, this
    /// call starts the callee and runs the rest of the chain.</remarks>
    /// <param name="callee">The tail call of the step.</param>
    /// <param name="ct">The token of the chain.</param>
    /// <param name="promise">The method builder of the chain.</param>
    /// <param name="resumed">True when the step suspended at least once before its tail call.</param>
    static member Call
        (
            callee: TailCallableCancellableTask<'T>,
            ct: CancellationToken,
            promise: AsyncTaskMethodBuilder<'T>,
            resumed: bool
        ) : unit =
        let chain = promise.Task

        // A step that resumes inline inside the loop's call is on the thread of the loop. Its callee must start
        // before the code that resumed it returns.
        if
            Object.ReferenceEquals(CancellableTaskTailCall<'T>.driving, chain)
            && (not resumed
                || not (CancellableTaskTailCallDepth.HasStackRoom()))
        then
            CancellableTaskTailCall<'T>.pending <- {
                Callee = box callee
                Token = ct
                Flow = TailCallFlow.Capture()
            }
        else
            let previousDriving = CancellableTaskTailCall<'T>.driving
            // Code that runs between a step's return and the next turn of the loop, such as an AsyncLocal change
            // callback, can start another chain on this thread.
            let previousPending = CancellableTaskTailCall<'T>.pending
            let entry = TailCallFlow.Capture()
            CancellableTaskTailCall<'T>.driving <- chain
            CancellableTaskTailCall<'T>.pending <- Unchecked.defaultof<PendingTailCall>

            try
                callee.StartTailCall(ct, promise)
                let mutable running = true

                while running do
                    let step = CancellableTaskTailCall<'T>.pending

                    match step.Callee with
                    | null -> running <- false
                    | next ->
                        CancellableTaskTailCall<'T>.pending <- Unchecked.defaultof<PendingTailCall>
                        step.Flow.Apply()

                        (next :?> TailCallableCancellableTask<'T>)
                            .StartTailCall(step.Token, promise)
            finally
                CancellableTaskTailCall<'T>.driving <- previousDriving
                CancellableTaskTailCall<'T>.pending <- previousPending
                entry.Apply()

/// <summary>A CancellableTask as a source of <c>tailCallCancellableTask</c>.</summary>
/// <remarks>The source keeps the CancellableTask object, so that a tail <c>return!</c> can find out if it is
/// a <see cref="T:IcedTasks.TailCallableCancellableTask`1"/>.</remarks>
[<Struct; NoComparison; NoEquality>]
type CancellableTaskSource<'T> = {
    /// The CancellableTask.
    CancellableTask: CancellationToken -> Task<'T>
}

/// <summary>Helpers for <see cref="T:IcedTasks.CancellableTaskSource`1"/>.</summary>
[<AbstractClass; Sealed>]
type CancellableTaskSource =
    /// <summary>Gives a function that starts the CancellableTask and returns its awaiter.</summary>
    static member inline ToAwaiter
        (cancellableTask: CancellationToken -> Task<'T>)
        : CancellationToken -> TaskAwaiter<'T> =
        fun ct -> (cancellableTask ct).GetAwaiter()
