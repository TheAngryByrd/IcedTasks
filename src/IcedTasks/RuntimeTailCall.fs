namespace IcedTasks.Polyfill.RuntimeTask

#if NET11_0_OR_GREATER

open System
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks
open IcedTasks

/// <summary>Receives the next step of a tail-call chain from a step that <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallDriver`1"/> runs.</summary>
[<Sealed>]
type RuntimeTailCallHandoff<'T>() =
    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/> to run next, or null when the step returned its result.</summary>
    [<DefaultValue>]
    val mutable Next: obj | null

    /// <summary>The flow state of the step at its tail call.</summary>
    [<DefaultValue>]
    val mutable Flow: TailCallFlow

/// <summary>A runtime-async <c>cancellableTask</c> that a tail <c>return!</c> can run as a step of a chain.</summary>
[<Sealed>]
type RuntimeTailCallable<'T>() =
    inherit FSharpFunc<CancellationToken, Task<'T>>()

    /// <summary>The runtime-async method of the computation. <c>Run</c> sets it once, after it makes the object.</summary>
    /// <remarks>To run it as a step of a chain, set <see cref="P:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallState.Current"/>
    /// with this object as <c>Owner</c> just before the call.</remarks>
    [<DefaultValue(false)>]
    val mutable Body: CancellationToken -> Task<'T>

    override this.Invoke(cancellationToken) = this.Body cancellationToken

/// <summary>The tail-call state of one thread. It carries a tail call from <c>ReturnFromFinal</c> to <c>Run</c>,
/// and the depth and the handoff from a caller to the <c>Body</c> that it calls next.</summary>
/// <remarks>Each value is set and read in the same synchronous part of the code, on the same thread.</remarks>
[<Sealed>]
type RuntimeTailCallState private () =
    [<ThreadStatic; DefaultValue>]
    static val mutable private current: RuntimeTailCallState | null

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/> whose <c>Body</c> the caller calls next.
    /// Only that body reads <c>Depth</c> and <c>Handoff</c>.</summary>
    [<DefaultValue>]
    val mutable Owner: obj | null

    /// <summary>The number of tail calls in a row that the next <c>Body</c> continues.</summary>
    [<DefaultValue>]
    val mutable Depth: int

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallHandoff`1"/> of a driver for the next <c>Body</c>, or null.</summary>
    [<DefaultValue>]
    val mutable Handoff: obj | null

    /// <summary>The <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/> that <c>ReturnFromFinal</c> gives to <c>Run</c>, or null.</summary>
    [<DefaultValue>]
    val mutable Next: obj | null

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

/// <summary>Runs the steps of a tail-call chain in a loop, so that stack and heap stay constant.</summary>
[<AbstractClass; Sealed>]
type RuntimeTailCallDriver<'T> private () =

    /// <summary>Runs <paramref name="first"/> and each step that it hands over, and returns the result of the last step.</summary>
    static member Drive
        (first: RuntimeTailCallable<'T>, cancellationToken: CancellationToken)
        : Task<'T> =
        task {
            let handoff = RuntimeTailCallHandoff<'T>()
            let mutable current = first
            let mutable result = Unchecked.defaultof<'T>
            let mutable running = true

            while running do
                handoff.Next <- null
                handoff.Flow <- Unchecked.defaultof<TailCallFlow>
                let state = RuntimeTailCallState.Current
                state.Owner <- box current
                state.Depth <- 0
                state.Handoff <- box handoff
                let! stepResult = current.Body cancellationToken

                match handoff.Next with
                | null ->
                    result <- stepResult
                    running <- false
                | next ->
                    handoff.Flow.Apply()
                    current <- next :?> RuntimeTailCallable<'T>

            return result
        }

/// <summary>A CancellableTask as a source of the runtime-async <c>cancellableTask</c>.</summary>
/// <remarks>The source keeps the CancellableTask object, so that a tail <c>return!</c> can find out if it is a
/// <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeTailCallable`1"/>.</remarks>
[<Struct; NoComparison; NoEquality>]
type RuntimeCancellableTaskSource<'T> = {
    /// The CancellableTask.
    CancellableTask: CancellationToken -> Task<'T>
}

#endif
