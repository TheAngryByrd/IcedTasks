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

    override this.Invoke(ct) = this.InvokeAtDepth(ct, 0)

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

    /// <summary>The maximum number of consecutive tail calls that await the callee before hand-over.
    /// The builder can hand over earlier if stack space is low.
    /// This limit does not restrict memory allocation in each step.</summary>
    /// <remarks>The value comes from the <c>IcedTasks.CancellableTask.TailCallBindDepth</c> AppContext setting,
    /// or else from the <c>IcedTasks__CancellableTask__TailCallBindDepth</c> environment variable.
    /// The library reads it once, at the first tail call.</remarks>
    let Bind = readSetting ()

    /// <summary>True when the current thread has enough stack to bind one more tail call.</summary>
    let inline HasStackRoom () =
        RuntimeHelpers.TryEnsureSufficientExecutionStack()

module private SuppressedFlow =
    // Public Capture returns null under suppression. RestoreFlow exposes values to work queued by AsyncLocal callbacks.
    [<Diagnostics.CodeAnalysis.DynamicDependency("CaptureForRestore()", typeof<ExecutionContext>)>]
    let private bind () =
        let methodInfo =
            typeof<ExecutionContext>
                .GetMethod(
                    "CaptureForRestore",
                    Reflection.BindingFlags.Static
                    ||| Reflection.BindingFlags.NonPublic,
                    Type.EmptyTypes
                )

        let unavailable () =
            raise (
                PlatformNotSupportedException
                    "This runtime cannot capture a suppressed execution context for a tail call."
            )

        match methodInfo with
        | null -> unavailable ()
        | info ->
            if Type.op_Equality (info.ReturnType, typeof<ExecutionContext>) then
                info.CreateDelegate<Func<ExecutionContext>>()
            else
                unavailable ()

    let capture = lazy (bind ())

/// <summary>The execution context and synchronization context of a step at its tail call.</summary>
/// <remarks>The execution context includes the flow suppression of the step.</remarks>
[<Struct; NoComparison; NoEquality>]
type internal TailCallFlow = {
    /// The execution context of the step.
    Context: ExecutionContext | null
    /// The synchronization context of the step.
    SynchronizationContext: SynchronizationContext | null
} with

    /// <summary>Captures the flow state of the current thread.</summary>
    static member Capture() : TailCallFlow =
        let context =
            match ExecutionContext.Capture() with
            | null -> SuppressedFlow.capture.Value.Invoke()
            | context -> context

        {
            Context = context
            SynchronizationContext = SynchronizationContext.Current
        }

    /// <summary>Makes the captured flow state the state of the current thread.</summary>
    member this.Apply() =
        // Restore can call AsyncLocal change handlers synchronously.
        if
            not (
                Object.ReferenceEquals(SynchronizationContext.Current, this.SynchronizationContext)
            )
        then
            SynchronizationContext.SetSynchronizationContext this.SynchronizationContext

        match this.Context with
        | null -> ()
        | context ->
            if not (Object.ReferenceEquals(context, ExecutionContext.Capture())) then
                ExecutionContext.Restore context

[<Sealed>]
type private TaskLoop<'T>(chain: Task<'T>, parent: TaskLoop<'T> | null) =
    member _.Chain = chain
    member _.Parent = parent
    member val Next: TailCallableCancellableTask<'T> | null = null with get, set
    member val Token = CancellationToken.None with get, set
    member val Flow = Unchecked.defaultof<TailCallFlow> with get, set

/// <summary>Runs the tail calls of one chain in a loop on the current thread.</summary>
/// <remarks>The loop can run synchronous steps without adding a stack frame for each call.</remarks>
[<AbstractClass; Sealed>]
type CancellableTaskTailCall<'T> private () =

    [<ThreadStatic; DefaultValue>]
    static val mutable private driving: TaskLoop<'T> | null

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

        let active = CancellableTaskTailCall<'T>.driving
        let mutable target = active

        if
            resumed
            && not (isNull active)
        then
            if CancellableTaskTailCallDepth.HasStackRoom() then
                target <- null
            else
                // A foreign chain can resume this step while the original loop is still on the stack.
                while not (isNull target)
                      && not (Object.ReferenceEquals((nonNull target).Chain, chain)) do
                    target <- (nonNull target).Parent

        match target with
        | loop when
            not (isNull loop)
            && Object.ReferenceEquals((nonNull loop).Chain, chain)
            ->
            let loop = nonNull loop
            loop.Flow <- TailCallFlow.Capture()
            loop.Token <- ct
            loop.Next <- callee
        | _ ->
            let entry = TailCallFlow.Capture()
            let loop = TaskLoop(chain, active)
            CancellableTaskTailCall<'T>.driving <- loop

            try
                callee.StartTailCall(ct, promise)
                let mutable running = true

                while running do
                    match loop.Next with
                    | null -> running <- false
                    | next ->
                        loop.Next <- null
                        loop.Flow.Apply()
                        next.StartTailCall(loop.Token, promise)
            finally
                CancellableTaskTailCall<'T>.driving <- active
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
