namespace IcedTasks

open System
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks

/// <summary>A CancellableTask that a tail <c>return!</c> in <c>cancellableTask</c> can continue in place.</summary>
/// <remarks>The continued computation completes the task of the first computation in the chain.
/// It does not make a task of its own.</remarks>
[<AbstractClass>]
type TailCallableCancellableTask<'T>() =
    inherit FSharpFunc<CancellationToken, Task<'T>>()

    /// <summary>Starts this computation so that it completes <paramref name="promise"/>.</summary>
    /// <param name="cancellationToken">The token of the chain.</param>
    /// <param name="promise">A copy of the method builder that owns the task of the chain.
    /// Its task must already exist.</param>
    abstract StartTailCall:
        cancellationToken: CancellationToken * promise: AsyncTaskMethodBuilder<'T> -> unit

    /// <summary>Starts this computation with its own task, as the tail call at <paramref name="depth"/> of a chain.</summary>
    abstract InvokeAtDepth: cancellationToken: CancellationToken * depth: int -> Task<'T>

/// <summary>Limits for tail calls in <c>cancellableTask</c>.</summary>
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
#if NULLABLE
    static val mutable private next: obj | null
#else
    static val mutable private next: obj
#endif

    [<ThreadStatic; DefaultValue>]
    static val mutable private nextToken: CancellationToken

    [<ThreadStatic; DefaultValue>]
#if NULLABLE
    static val mutable private nextContext: ExecutionContext | null
#else
    static val mutable private nextContext: ExecutionContext
#endif

    static member private StartIn
        (context: ExecutionContext, callee: TailCallableCancellableTask<'T>, ct, promise)
        =
        if Object.ReferenceEquals(context, ExecutionContext.Capture()) then
            callee.StartTailCall(ct, promise)
        else
            ExecutionContext.Restore context
            callee.StartTailCall(ct, promise)

    /// <summary>Continues the chain that owns <paramref name="promise"/> with <paramref name="callee"/>.</summary>
    /// <remarks>Call this as the last action of a step. If this thread already runs the loop for the chain,
    /// the loop starts the callee after the current step returns.</remarks>
    static member Call
        (
            callee: TailCallableCancellableTask<'T>,
            ct: CancellationToken,
            promise: AsyncTaskMethodBuilder<'T>
        ) : unit =
        let chain = promise.Task

        if Object.ReferenceEquals(CancellableTaskTailCall<'T>.driving, chain) then
            CancellableTaskTailCall<'T>.next <- box callee
            CancellableTaskTailCall<'T>.nextToken <- ct
            CancellableTaskTailCall<'T>.nextContext <- ExecutionContext.Capture()
        else
            let previous = CancellableTaskTailCall<'T>.driving
            let entry = ExecutionContext.Capture()
            CancellableTaskTailCall<'T>.driving <- chain

            try
                callee.StartTailCall(ct, promise)

                let mutable running = true

                while running do
                    match CancellableTaskTailCall<'T>.next with
                    | null -> running <- false
                    | callee ->
                        let callee = callee :?> TailCallableCancellableTask<'T>
                        let ct = CancellableTaskTailCall<'T>.nextToken
                        let context = CancellableTaskTailCall<'T>.nextContext
                        CancellableTaskTailCall<'T>.next <- null
                        CancellableTaskTailCall<'T>.nextContext <- null

                        match context with
                        | null -> callee.StartTailCall(ct, promise)
                        | context ->
                            CancellableTaskTailCall<'T>.StartIn(context, callee, ct, promise)
            finally
                CancellableTaskTailCall<'T>.driving <- previous

                match entry with
                | null -> ()
                | entry when Object.ReferenceEquals(entry, ExecutionContext.Capture()) -> ()
                | entry -> ExecutionContext.Restore entry

/// <summary>A CancellableTask as a source of <c>cancellableTask</c>.</summary>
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
