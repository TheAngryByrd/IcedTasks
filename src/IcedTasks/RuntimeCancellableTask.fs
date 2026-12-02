namespace IcedTasks.Polyfill.RuntimeTask

#if NET11_0_OR_GREATER

/// <summary>Contains the members that the runtime-async cancellable task builders share.</summary>
/// <remarks>
/// The body of a cancellable computation expression is a function of the ambient <c>CancellationToken</c>.
/// Each member is inline and has <c>NoDynamicInvocation</c>, so that the compiler can make one runtime-async method.
/// </remarks>
[<AutoOpen>]
module RuntimeCancellableTaskBase =
    open System
    open System.Collections.Generic
    open System.Runtime.CompilerServices
    open System.Runtime.ExceptionServices
    open System.Threading
    open System.Threading.Tasks
    open Microsoft.FSharp.Core.CompilerServices
    open Microsoft.FSharp.Core.CompilerServices.StateMachineHelpers
    open IcedTasks

    /// <summary>A bound value that needs the ambient <c>CancellationToken</c>.</summary>
    /// <remarks>
    /// Invoke starts the operation with the token and returns its awaiter. The builder awaits the awaiter later.
    /// </remarks>
    type WithToken<'Awaiter> = delegate of CancellationToken -> 'Awaiter

    /// <exclude/>
    module RuntimeCancellableAwait =

        /// <summary>Wraps a token-dependent awaitable, so that the builder starts it with the ambient token.</summary>
        [<NoDynamicInvocation>]
        let inline withToken<'Awaitable, 'Awaiter, 'TResult
            when Awaitable<'Awaitable, 'Awaiter, 'TResult>>
            ([<InlineIfLambda>] start: CancellationToken -> 'Awaitable)
            : WithToken<'Awaiter> =
            WithToken(fun ct -> Awaitable.GetAwaiter(start ct))

        /// <summary>Suspends the runtime-async method until the awaiter completes, and then returns its result.</summary>
        /// <remarks>Before it suspends, it calls <c>RuntimeTailCallState.Suspending</c>.</remarks>
        [<NoDynamicInvocation>]
        let inline awaitAwaiter<'Awaiter, 'TResult when Awaiter<'Awaiter, 'TResult>>
            (awaiter: 'Awaiter)
            : 'TResult =
            if not (Awaiter.IsCompleted awaiter) then
                RuntimeTailCallState.Suspending()
                AsyncHelpers.UnsafeAwaitAwaiter awaiter

            Awaiter.GetResult awaiter

        /// <summary>Wraps the awaiter for the builder to await.</summary>
        [<NoDynamicInvocation>]
        let inline started<'Awaiter, 'TResult when Awaiter<'Awaiter, 'TResult>>
            (awaiter: 'Awaiter)
            : Started<'TResult> =
            Started(fun () -> awaitAwaiter awaiter)

        /// <summary>Awaits the task with <c>AsyncHelpers.Await</c>. Before it suspends, it calls <c>RuntimeTailCallState.Suspending</c>.</summary>
        [<NoDynamicInvocation>]
        let inline awaitTask (task: Task<'T>) : 'T =
            if not task.IsCompleted then
                RuntimeTailCallState.Suspending()

            AsyncHelpers.Await task

        /// <summary>Awaits the task with <c>AsyncHelpers.Await</c>. Before it suspends, it calls <c>RuntimeTailCallState.Suspending</c>.</summary>
        [<NoDynamicInvocation>]
        let inline awaitUnitTask (task: Task) : unit =
            if not task.IsCompleted then
                RuntimeTailCallState.Suspending()

            AsyncHelpers.Await task

        /// <summary>Awaits the value task with <c>AsyncHelpers.Await</c>. Before it suspends, it calls <c>RuntimeTailCallState.Suspending</c>.</summary>
        [<NoDynamicInvocation>]
        let inline awaitValueTask (task: ValueTask<'T>) : 'T =
            if not task.IsCompleted then
                RuntimeTailCallState.Suspending()

            AsyncHelpers.Await task

        /// <summary>Awaits the value task with <c>AsyncHelpers.Await</c>. Before it suspends, it calls <c>RuntimeTailCallState.Suspending</c>.</summary>
        [<NoDynamicInvocation>]
        let inline awaitUnitValueTask (task: ValueTask) : unit =
            if not task.IsCompleted then
                RuntimeTailCallState.Suspending()

            AsyncHelpers.Await task

        /// <summary>Runs the body, and then awaits <c>DisposeAsync</c> on the resource, as <c>RuntimeCancellableAwait.usingAsync</c> does.</summary>
        /// <remarks>Before it suspends, it calls <c>RuntimeTailCallState.Suspending</c>.</remarks>
        [<NoDynamicInvocation>]
        let inline usingAsync<'Resource, 'T when 'Resource :> IAsyncDisposableNull>
            (resource: 'Resource)
            ([<InlineIfLambda>] body: unit -> 'T)
            : 'T =
            let mutable failure: ExceptionDispatchInfo | null = null

            let result =
                try
                    body ()
                with ex ->
                    failure <- ExceptionDispatchInfo.Capture ex
                    Unchecked.defaultof<'T>

            // A rethrow after a suspending finally loses the stack trace: https://github.com/dotnet/fsharp/issues/20869
            if not (isNull (box resource)) then
                awaitUnitValueTask (resource.DisposeAsync())

            match failure with
            | null -> result
            | failure ->
                failure.Throw()
                result

    /// <summary>The base class of the runtime-async cancellable task builders.</summary>
    /// <remarks>
    /// The builder checks the ambient token before each <c>let!</c>, <c>do!</c>, <c>return!</c>, and <c>and!</c>.
    /// It gives the token to each bound <c>CancellationToken -> 'Awaitable</c>, <c>CancellationToken -> 'Awaiter</c>, <c>Async</c>, and <c>IAsyncEnumerable</c>.
    /// </remarks>
    type RuntimeCancellableTaskBuilderBase() =

        /// <summary>Delays the computation until the builder runs it.</summary>
        [<NoDynamicInvocation>]
        member inline _.Delay
            ([<InlineIfLambda>] generator: unit -> (CancellationToken -> 'T))
            : CancellationToken -> 'T =
            fun ct -> generator () ct

        /// <summary>Creates a computation that does nothing.</summary>
        [<NoDynamicInvocation>]
        member inline _.Zero() : CancellationToken -> unit = fun _ -> ()

        /// <summary>Returns the value as the result of the computation.</summary>
        [<NoDynamicInvocation>]
        member inline _.Return(value: 'T) : CancellationToken -> 'T = fun _ -> value

        /// <summary>Runs the second computation after the first computation.</summary>
        [<NoDynamicInvocation>]
        member inline _.Combine
            (
                [<InlineIfLambda>] first: CancellationToken -> unit,
                [<InlineIfLambda>] second: CancellationToken -> 'T
            ) : CancellationToken -> 'T =
            fun ct ->
                first ct
                second ct

        /// <summary>Runs the body while the guard returns true.</summary>
        [<NoDynamicInvocation>]
        member inline _.While
            (
                [<InlineIfLambda>] guard: unit -> bool,
                [<InlineIfLambda>] body: CancellationToken -> unit
            ) : CancellationToken -> unit =
            fun ct ->
                while guard () do
                    body ct

        /// <summary>Runs the body, and runs the handler if the body throws an exception.</summary>
        [<NoDynamicInvocation>]
        member inline _.TryWith
            (
                [<InlineIfLambda>] body: CancellationToken -> 'T,
                [<InlineIfLambda>] handler: exn -> CancellationToken -> 'T
            ) : CancellationToken -> 'T =
            fun ct ->
                try
                    body ct
                with ex ->
                    handler ex ct

        /// <summary>Runs the body, and then runs the compensation, also if the body throws an exception.</summary>
        [<NoDynamicInvocation>]
        member inline _.TryFinally
            (
                [<InlineIfLambda>] body: CancellationToken -> 'T,
                [<InlineIfLambda>] compensation: unit -> unit
            ) : CancellationToken -> 'T =
            fun ct ->
                try
                    body ct
                finally
                    compensation ()

        /// <summary>Runs the body with the resource, and then awaits <c>DisposeAsync</c> on the resource.</summary>
        /// <remarks>
        /// The builder does not dispose a null resource, and it does not check the token before <c>DisposeAsync</c>.
        /// If the body throws, the builder awaits <c>DisposeAsync</c> and then throws the body exception with its original stack trace.
        /// If <c>DisposeAsync</c> throws, its exception replaces the body exception.
        /// </remarks>
        [<NoDynamicInvocation>]
        member inline _.Using
            (
                resource: #IAsyncDisposableNull,
                [<InlineIfLambda>] body: #IAsyncDisposableNull -> CancellationToken -> 'T
            ) : CancellationToken -> 'T =
            fun ct -> RuntimeCancellableAwait.usingAsync resource (fun () -> body resource ct)

        /// <summary>Runs the body for each element of the sequence.</summary>
        [<NoDynamicInvocation>]
        member inline _.For
            (sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> CancellationToken -> unit)
            : CancellationToken -> unit =
            fun ct ->
                for item in sequence do
                    body item ct

        /// <summary>Runs the body for each element of the asynchronous sequence.</summary>
        /// <remarks>
        /// The builder gives the ambient token to <c>GetAsyncEnumerator</c>. It checks the token before each <c>MoveNextAsync</c>, and again before the body.
        /// It always awaits a started move before it disposes the enumerator, as C# <c>await foreach</c> does.
        /// </remarks>
        [<NoDynamicInvocation>]
        member inline this.For
            (
                sequence: IAsyncEnumerable<'T>,
                [<InlineIfLambda>] body: 'T -> CancellationToken -> unit
            ) : CancellationToken -> unit =
            fun ct ->
                this.Using
                    (sequence.GetAsyncEnumerator ct,
                     fun enumerator ct ->
                         while (ct.ThrowIfCancellationRequested()
                                RuntimeCancellableAwait.awaitValueTask (enumerator.MoveNextAsync())) do
                             ct.ThrowIfCancellationRequested()
                             body enumerator.Current ct)
                    ct

        /// <summary>Checks the token, awaits the operation, and then gives its result to the continuation.</summary>
        [<NoDynamicInvocation>]
        member inline _.Bind
            (
                [<InlineIfLambda>] started: Started<'T>,
                [<InlineIfLambda>] continuation: 'T -> CancellationToken -> 'U
            ) : CancellationToken -> 'U =
            fun ct ->
                ct.ThrowIfCancellationRequested()
                continuation (started.Invoke()) ct

        /// <summary>Checks the token, starts the operation with the token, awaits it, and then gives its result to the continuation.</summary>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline _.Bind<'Awaiter, 'T, 'U when Awaiter<'Awaiter, 'T>>
            (
                [<InlineIfLambda>] withToken: WithToken<'Awaiter>,
                [<InlineIfLambda>] continuation: 'T -> CancellationToken -> 'U
            ) : CancellationToken -> 'U =
            fun ct ->
                ct.ThrowIfCancellationRequested()
                let awaiter = withToken.Invoke ct
                continuation (RuntimeCancellableAwait.awaitAwaiter awaiter) ct

        /// <summary>Checks the token, awaits the operation, and then gives its result to the mapper.</summary>
        [<NoDynamicInvocation>]
        member inline _.BindReturn
            ([<InlineIfLambda>] started: Started<'T>, [<InlineIfLambda>] mapper: 'T -> 'U)
            : CancellationToken -> 'U =
            fun ct ->
                ct.ThrowIfCancellationRequested()
                mapper (started.Invoke())

        /// <summary>Checks the token, starts the operation with the token, awaits it, and then gives its result to the mapper.</summary>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline _.BindReturn<'Awaiter, 'T, 'U when Awaiter<'Awaiter, 'T>>
            ([<InlineIfLambda>] withToken: WithToken<'Awaiter>, [<InlineIfLambda>] mapper: 'T -> 'U)
            : CancellationToken -> 'U =
            fun ct ->
                ct.ThrowIfCancellationRequested()
                let awaiter = withToken.Invoke ct
                mapper (RuntimeCancellableAwait.awaitAwaiter awaiter)

        /// <summary>Checks the token, awaits the operation, and returns its result as the result of the computation.</summary>
        [<NoDynamicInvocation>]
        member inline _.ReturnFrom
            ([<InlineIfLambda>] started: Started<'T>)
            : CancellationToken -> 'T =
            fun ct ->
                ct.ThrowIfCancellationRequested()
                started.Invoke()

        /// <summary>Checks the token, starts the operation with the token, awaits it, and returns its result as the result of the computation.</summary>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline _.ReturnFrom<'Awaiter, 'T when Awaiter<'Awaiter, 'T>>
            ([<InlineIfLambda>] withToken: WithToken<'Awaiter>)
            : CancellationToken -> 'T =
            fun ct ->
                ct.ThrowIfCancellationRequested()
                let awaiter = withToken.Invoke ct
                RuntimeCancellableAwait.awaitAwaiter awaiter

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        /// <remarks>
        /// The combined operation runs as a separate runtime-async value task.
        /// It checks the token before it awaits the left operation, and again before it awaits the right operation.
        /// </remarks>
        [<NoDynamicInvocation>]
        member inline _.MergeSources
            ([<InlineIfLambda>] left: Started<'T1>, [<InlineIfLambda>] right: Started<'T2>)
            : WithToken<ValueTaskAwaiter<struct ('T1 * 'T2)>> =
            WithToken(fun ct ->
                let merged =
                    __runtimeAsyncReturnValueTask (
                        ct.ThrowIfCancellationRequested()
                        let leftResult = left.Invoke()
                        ct.ThrowIfCancellationRequested()
                        let rightResult = right.Invoke()
                        struct (leftResult, rightResult)
                    )

                merged.GetAwaiter()
            )

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        /// <remarks>
        /// The combined operation runs as a separate runtime-async value task.
        /// It checks the token, starts the left operation and then the right operation, and then checks the token before it awaits each one, from left to right.
        /// </remarks>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline _.MergeSources<'Awaiter1, 'T1, 'Awaiter2, 'T2
            when Awaiter<'Awaiter1, 'T1> and Awaiter<'Awaiter2, 'T2>>
            (
                [<InlineIfLambda>] left: WithToken<'Awaiter1>,
                [<InlineIfLambda>] right: WithToken<'Awaiter2>
            ) : WithToken<ValueTaskAwaiter<struct ('T1 * 'T2)>> =
            WithToken(fun ct ->
                let merged =
                    __runtimeAsyncReturnValueTask (
                        ct.ThrowIfCancellationRequested()
                        let leftAwaiter = left.Invoke ct
                        let rightAwaiter = right.Invoke ct
                        ct.ThrowIfCancellationRequested()
                        let leftResult = RuntimeCancellableAwait.awaitAwaiter leftAwaiter
                        ct.ThrowIfCancellationRequested()
                        let rightResult = RuntimeCancellableAwait.awaitAwaiter rightAwaiter
                        struct (leftResult, rightResult)
                    )

                merged.GetAwaiter()
            )

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        /// <remarks>
        /// The combined operation runs as a separate runtime-async value task.
        /// It checks the token, starts the right operation, and then checks the token before it awaits each operation, from left to right.
        /// </remarks>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline _.MergeSources<'T1, 'Awaiter2, 'T2 when Awaiter<'Awaiter2, 'T2>>
            ([<InlineIfLambda>] left: Started<'T1>, [<InlineIfLambda>] right: WithToken<'Awaiter2>)
            : WithToken<ValueTaskAwaiter<struct ('T1 * 'T2)>> =
            WithToken(fun ct ->
                let merged =
                    __runtimeAsyncReturnValueTask (
                        ct.ThrowIfCancellationRequested()
                        let rightAwaiter = right.Invoke ct
                        ct.ThrowIfCancellationRequested()
                        let leftResult = left.Invoke()
                        ct.ThrowIfCancellationRequested()
                        let rightResult = RuntimeCancellableAwait.awaitAwaiter rightAwaiter
                        struct (leftResult, rightResult)
                    )

                merged.GetAwaiter()
            )

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        /// <remarks>
        /// The combined operation runs as a separate runtime-async value task.
        /// It checks the token, starts the left operation, and then checks the token before it awaits each operation, from left to right.
        /// </remarks>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline _.MergeSources<'Awaiter1, 'T1, 'T2 when Awaiter<'Awaiter1, 'T1>>
            ([<InlineIfLambda>] left: WithToken<'Awaiter1>, [<InlineIfLambda>] right: Started<'T2>)
            : WithToken<ValueTaskAwaiter<struct ('T1 * 'T2)>> =
            WithToken(fun ct ->
                let merged =
                    __runtimeAsyncReturnValueTask (
                        ct.ThrowIfCancellationRequested()
                        let leftAwaiter = left.Invoke ct
                        ct.ThrowIfCancellationRequested()
                        let leftResult = RuntimeCancellableAwait.awaitAwaiter leftAwaiter
                        ct.ThrowIfCancellationRequested()
                        let rightResult = right.Invoke()
                        struct (leftResult, rightResult)
                    )

                merged.GetAwaiter()
            )

    /// <exclude/>
    [<AutoOpen>]
    module LowestPriority =

        type RuntimeCancellableTaskBuilderBase with

            /// <summary>Gives the ambient token to the function when the builder binds it, and awaits the awaiter that the function returns.</summary>
            [<NoDynamicInvocation; NoEagerConstraintApplication>]
            member inline _.Source<'Awaiter, 'TResult when Awaiter<'Awaiter, 'TResult>>
                ([<InlineIfLambda>] cancellableAwaiter: CancellationToken -> 'Awaiter)
                : WithToken<'Awaiter> =
                WithToken(fun ct -> cancellableAwaiter ct)

            /// <summary>Calls the function when the builder binds it, and awaits the awaiter that the function returns.</summary>
            [<NoDynamicInvocation; NoEagerConstraintApplication>]
            member inline _.Source<'Awaiter, 'TResult when Awaiter<'Awaiter, 'TResult>>
                ([<InlineIfLambda>] getAwaiter: unit -> 'Awaiter)
                : WithToken<'Awaiter> =
                WithToken(fun _ -> getAwaiter ())

    /// <exclude/>
    [<AutoOpen>]
    module LowPriority =

        type RuntimeCancellableTaskBuilderBase with

            /// <summary>Wraps the awaiter for the builder to await.</summary>
            [<NoDynamicInvocation; NoEagerConstraintApplication>]
            member inline _.Source<'Awaiter, 'TResult when Awaiter<'Awaiter, 'TResult>>
                (awaiter: 'Awaiter)
                : Started<'TResult> =
                RuntimeCancellableAwait.started awaiter

            /// <summary>Gets the awaiter of the awaitable, and wraps it for the builder to await.</summary>
            [<NoDynamicInvocation; NoEagerConstraintApplication>]
            member inline _.Source<'Awaitable, 'Awaiter, 'TResult
                when Awaitable<'Awaitable, 'Awaiter, 'TResult>>
                (awaitable: 'Awaitable)
                : Started<'TResult> =
                RuntimeCancellableAwait.started (Awaitable.GetAwaiter awaitable)

            /// <summary>Gives the ambient token to the function when the builder binds it.</summary>
            [<NoDynamicInvocation; NoEagerConstraintApplication>]
            member inline _.Source<'Awaitable, 'Awaiter, 'TResult
                when Awaitable<'Awaitable, 'Awaiter, 'TResult>>
                ([<InlineIfLambda>] cancellableAwaitable: CancellationToken -> 'Awaitable)
                : WithToken<'Awaiter> =
                RuntimeCancellableAwait.withToken cancellableAwaitable

            /// <summary>Calls the function when the builder binds it.</summary>
            [<NoDynamicInvocation; NoEagerConstraintApplication>]
            member inline _.Source<'Awaitable, 'Awaiter, 'TResult
                when Awaitable<'Awaitable, 'Awaiter, 'TResult>>
                ([<InlineIfLambda>] coldAwaitable: unit -> 'Awaitable)
                : WithToken<'Awaiter> =
                RuntimeCancellableAwait.withToken (fun _ -> coldAwaitable ())

            /// <summary>Runs the body with the resource, and then calls <c>Dispose</c> on the resource.</summary>
            /// <remarks>The builder does not dispose a null resource.</remarks>
            [<NoDynamicInvocation>]
            member inline _.Using
                (
                    resource: #IDisposableNull,
                    [<InlineIfLambda>] body: #IDisposableNull -> CancellationToken -> 'T
                ) : CancellationToken -> 'T =
                fun ct ->
                    try
                        body resource ct
                    finally
                        if not (isNull (box resource)) then
                            resource.Dispose()

            /// <summary>Gives the sequence to <c>For</c>.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(sequence: #seq<_>) : #seq<_> = sequence

    /// <exclude/>
    [<AutoOpen>]
    module HighPriority =

        type RuntimeCancellableTaskBuilderBase with

            /// <summary>Gives the asynchronous sequence to <c>For</c>.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(sequence: #IAsyncEnumerable<_>) = sequence

            /// <summary>Gives the task to the builder, which awaits it with <c>AsyncHelpers.Await</c>.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(task: Task<'T>) =
                Started(fun () -> RuntimeCancellableAwait.awaitTask task)

            /// <summary>Gives the task to the builder, which awaits it with <c>AsyncHelpers.Await</c>.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(task: Task) =
                Started(fun () -> RuntimeCancellableAwait.awaitUnitTask task)

            /// <summary>Gives the value task to the builder, which awaits it with <c>AsyncHelpers.Await</c>.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(task: ValueTask<'T>) =
                Started(fun () -> RuntimeCancellableAwait.awaitValueTask task)

            /// <summary>Gives the value task to the builder, which awaits it with <c>AsyncHelpers.Await</c>.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(task: ValueTask) =
                Started(fun () -> RuntimeCancellableAwait.awaitUnitValueTask task)

            /// <summary>Starts the computation with the ambient token when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source(computation: Async<'T>) =
                WithToken(fun ct ->
                    Async.StartImmediateAsTask(computation, cancellationToken = ct).GetAwaiter()
                )

            /// <summary>Calls the cancellable task with the ambient token when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source
                ([<InlineIfLambda>] cancellableTask: CancellationToken -> Task<'T>)
                =
                WithToken(fun ct -> (cancellableTask ct).GetAwaiter())

            /// <summary>Calls the cancellable task with the ambient token when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source([<InlineIfLambda>] cancellableTask: CancellationToken -> Task) =
                WithToken(fun ct -> (cancellableTask ct).GetAwaiter())

            /// <summary>Calls the cancellable value task with the ambient token when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source
                ([<InlineIfLambda>] cancellableValueTask: CancellationToken -> ValueTask<'T>)
                =
                WithToken(fun ct -> (cancellableValueTask ct).GetAwaiter())

            /// <summary>Calls the cancellable value task with the ambient token when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source
                ([<InlineIfLambda>] cancellableValueTask: CancellationToken -> ValueTask)
                =
                WithToken(fun ct -> (cancellableValueTask ct).GetAwaiter())

            /// <summary>Calls the cold task when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source([<InlineIfLambda>] coldTask: unit -> Task<'T>) =
                WithToken(fun _ -> (coldTask ()).GetAwaiter())

            /// <summary>Calls the cold task when the builder binds it.</summary>
            [<NoDynamicInvocation>]
            member inline _.Source([<InlineIfLambda>] coldTask: unit -> Task) =
                WithToken(fun _ -> (coldTask ()).GetAwaiter())

/// <summary>Contains the runtime-async <c>cancellableTask</c>, <c>backgroundCancellableTask</c>, and <c>cancellableValueTask</c> builders.</summary>
/// <remarks>
/// Open <c>IcedTasks.Polyfill.RuntimeTask</c> to use these builders in place of the IcedTasks state-machine builders.
/// The project that opens the namespace must target <c>net11.0</c> or later and set <c>LangVersion</c> to <c>preview</c>.
/// </remarks>
[<AutoOpen>]
module RuntimeCancellableTasks =
    open System
    open System.Runtime.CompilerServices
    open System.Threading
    open System.Threading.Tasks
    open Microsoft.FSharp.Core.CompilerServices.StateMachineHelpers
    open Microsoft.FSharp.Core.CompilerServices
    open IcedTasks

    /// <summary>Builds a cancellable task, <c>CancellationToken -> Task&lt;'T&gt;</c>, as a .NET runtime-async method.</summary>
    /// <remarks>
    /// Each call runs the computation again with the token that the caller gives.
    /// If the token is cancelled at the call, the task is cancelled and the computation does not run.
    /// </remarks>
    type RuntimeCancellableTaskBuilder() =
        inherit RuntimeCancellableTaskBuilderBase()

        /// <summary>Returns a function that runs the computation as a runtime-async method with the token that it gets.</summary>
        /// <remarks>A tail <c>return!</c> of a runtime-async <c>cancellableTask</c> is awaited here until the chain reaches
        /// <c>CancellableTaskTailCallDepth.Bind</c> tail calls or the stack is low. After that, a driver runs the rest of the chain.</remarks>
        [<NoDynamicInvocation>]
        member inline _.Run
            ([<InlineIfLambda>] code: CancellationToken -> 'T)
            : CancellationToken -> Task<'T> =
            let callable = RuntimeTailCallable<'T>()

            callable.Body <-
                fun (ct: CancellationToken) ->
                    // The whole body is one runtime-async block: a block in a branch makes F# allocate a closure for each call.
                    __runtimeAsyncReturn (
                        let entry = RuntimeTailCallState.Current
                        let owned = Object.ReferenceEquals(entry.Owner, callable)
                        let depth = if owned then entry.Depth else 0
                        let driver = if owned then entry.Driver else null
                        let step = if owned then entry.Step else 0L
                        entry.Owner <- null
                        entry.Depth <- 0
                        entry.Driver <- null
                        entry.Step <- 0L
                        entry.Next <- null

                        if ct.IsCancellationRequested then
                            AsyncHelpers.Await(Task.FromCanceled<'T>(ct))
                        else
                            let result = code ct
                            // The body can resume on another thread, so read the state of the current thread again.
                            let state = RuntimeTailCallState.Current

                            match state.Next with
                            | null -> result
                            | callee ->
                                state.Next <- null
                                let callee = callee :?> RuntimeTailCallable<'T>

                                match driver with
                                | null ->
                                    if
                                        depth < CancellableTaskTailCallDepth.Bind
                                        && CancellableTaskTailCallDepth.HasStackRoom()
                                    then
                                        state.Owner <- box callee
                                        state.Depth <- depth + 1

                                        let next =
                                            try
                                                callee.Body ct
                                            finally
                                                state.Owner <- null
                                                state.Depth <- 0

                                        RuntimeCancellableAwait.awaitTask next
                                    else
                                        RuntimeCancellableAwait.awaitTask (
                                            RuntimeTailCallDriver<'T>.Drive(callee, ct)
                                        )
                                | driver ->
                                    (driver :?> RuntimeTailCallDriver<'T>).HandOver(callee, step)
                                    result
                    )

            callable
            |> box
            |> unbox<CancellationToken -> Task<'T>>

        /// <summary>Keeps the cancellable task as a source, so that a tail <c>return!</c> can find out if it comes from this builder.</summary>
        /// <remarks>This member is on the builder type so that type inference prefers <c>CancellationToken -> Task&lt;'T&gt;</c>.</remarks>
        [<NoDynamicInvocation; CompiledName("SourceCancellableTask")>]
        member inline _.Source
            (cancellableTask: CancellationToken -> Task<'T>)
            : RuntimeCancellableTaskSource<'T> =
            { CancellableTask = cancellableTask }

        /// <summary>Calls the cancellable task with the ambient token when the builder binds it.</summary>
        /// <remarks>Keeps the compiled method <c>Source</c> of 0.12.0-beta002 for compiled callers.
        /// Computation expressions use <c>Source</c>, which returns <see cref="T:IcedTasks.Polyfill.RuntimeTask.RuntimeCancellableTaskSource`1"/>.</remarks>
        [<NoDynamicInvocation;
          CompiledName("Source");
          System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
        member inline _.SourceWithToken
            ([<InlineIfLambda>] cancellableTask: CancellationToken -> Task<'T>)
            =
            WithToken(fun ct -> (cancellableTask ct).GetAwaiter())

    // Same module as the type, so the compiler adds these members to the type: callers need no extra open.
    type RuntimeCancellableTaskBuilder with

        /// <summary>Puts a tail call to a runtime-async <c>cancellableTask</c> in the slot that <c>Run</c> reads.
        /// Other callees are awaited, as <c>ReturnFrom</c> does.</summary>
        /// <remarks>Only the computation expression calls this member, for a <c>return!</c> in tail position.
        /// A direct call outside a <c>Run</c> body leaves the callee for the next body that ends on the thread.</remarks>
        [<NoDynamicInvocation;
          System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
        member inline _.ReturnFromFinal
            (source: RuntimeCancellableTaskSource<'T>)
            : CancellationToken -> 'T =
            fun ct ->
                ct.ThrowIfCancellationRequested()

                match box source.CancellableTask with
                | :? RuntimeTailCallable<'T> as callee ->
                    RuntimeTailCallState.Current.Next <- box callee
                    Unchecked.defaultof<'T>
                | _ ->
                    RuntimeCancellableAwait.awaitAwaiter ((source.CancellableTask ct).GetAwaiter())

        /// <summary>Delegates to <c>ReturnFrom</c>.</summary>
        [<NoDynamicInvocation>]
        member inline this.ReturnFromFinal([<InlineIfLambda>] started: Started<'T>) =
            this.ReturnFrom(started)

        /// <summary>Delegates to <c>ReturnFrom</c>.</summary>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline this.ReturnFromFinal<'Awaiter, 'T when Awaiter<'Awaiter, 'T>>
            ([<InlineIfLambda>] withToken: WithToken<'Awaiter>)
            =
            this.ReturnFrom(withToken)

        /// <summary>Checks the token, calls the cancellable task, and returns its result as the result of the computation.</summary>
        [<NoDynamicInvocation>]
        member inline this.ReturnFrom(source: RuntimeCancellableTaskSource<'T>) =
            this.ReturnFrom(WithToken(fun ct -> (source.CancellableTask ct).GetAwaiter()))

        /// <summary>Checks the token, calls the cancellable task, and gives its result to the continuation.</summary>
        [<NoDynamicInvocation>]
        member inline this.Bind
            (
                source: RuntimeCancellableTaskSource<'T>,
                [<InlineIfLambda>] continuation: 'T -> CancellationToken -> 'U
            ) : CancellationToken -> 'U =
            this.Bind(WithToken(fun ct -> (source.CancellableTask ct).GetAwaiter()), continuation)

        /// <summary>Checks the token, calls the cancellable task, and gives its result to the mapper.</summary>
        [<NoDynamicInvocation>]
        member inline this.BindReturn
            (source: RuntimeCancellableTaskSource<'T>, [<InlineIfLambda>] mapper: 'T -> 'U)
            : CancellationToken -> 'U =
            this.BindReturn(WithToken(fun ct -> (source.CancellableTask ct).GetAwaiter()), mapper)

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        [<NoDynamicInvocation>]
        member inline this.MergeSources
            (left: RuntimeCancellableTaskSource<'T1>, right: RuntimeCancellableTaskSource<'T2>)
            =
            this.MergeSources(
                WithToken(fun ct -> (left.CancellableTask ct).GetAwaiter()),
                WithToken(fun ct -> (right.CancellableTask ct).GetAwaiter())
            )

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        [<NoDynamicInvocation>]
        member inline this.MergeSources
            (left: RuntimeCancellableTaskSource<'T1>, [<InlineIfLambda>] right: Started<'T2>)
            =
            this.MergeSources(WithToken(fun ct -> (left.CancellableTask ct).GetAwaiter()), right)

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        [<NoDynamicInvocation>]
        member inline this.MergeSources
            ([<InlineIfLambda>] left: Started<'T1>, right: RuntimeCancellableTaskSource<'T2>)
            =
            this.MergeSources(left, WithToken(fun ct -> (right.CancellableTask ct).GetAwaiter()))

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline this.MergeSources<'T1, 'Awaiter2, 'T2 when Awaiter<'Awaiter2, 'T2>>
            (left: RuntimeCancellableTaskSource<'T1>, [<InlineIfLambda>] right: WithToken<'Awaiter2>) =
            this.MergeSources(WithToken(fun ct -> (left.CancellableTask ct).GetAwaiter()), right)

        /// <summary>Combines two operations for <c>and!</c>.</summary>
        [<NoDynamicInvocation; NoEagerConstraintApplication>]
        member inline this.MergeSources<'Awaiter1, 'T1, 'T2 when Awaiter<'Awaiter1, 'T1>>
            ([<InlineIfLambda>] left: WithToken<'Awaiter1>, right: RuntimeCancellableTaskSource<'T2>) =
            this.MergeSources(left, WithToken(fun ct -> (right.CancellableTask ct).GetAwaiter()))

    /// <summary>Builds a cancellable task, <c>CancellationToken -> Task&lt;'T&gt;</c>, as a .NET runtime-async method that does not run on the caller context.</summary>
    /// <remarks>
    /// Each call runs the computation again with the token that the caller gives.
    /// If the caller has a <c>SynchronizationContext</c> or a task scheduler that is not the default,
    /// the call starts the computation on the thread pool with <c>Task.Run</c>.
    /// </remarks>
    type RuntimeBackgroundCancellableTaskBuilder() =
        inherit RuntimeCancellableTaskBuilderBase()

        /// <summary>Returns a function that runs the computation as a runtime-async method with the token that it gets.</summary>
        /// <remarks>
        /// If the caller has a <c>SynchronizationContext</c> or a task scheduler that is not the default, the computation starts on the thread pool.
        /// Otherwise, the computation starts on the caller thread.
        /// </remarks>
        [<NoDynamicInvocation>]
        member inline _.Run
            ([<InlineIfLambda>] code: CancellationToken -> 'T)
            : CancellationToken -> Task<'T> =
            fun ct ->
                if ct.IsCancellationRequested then
                    Task.FromCanceled<'T>(ct)
                elif
                    isNull SynchronizationContext.Current
                    && obj.ReferenceEquals(TaskScheduler.Current, TaskScheduler.Default)
                then
                    __runtimeAsyncReturn (code ct)
                else
                    Task.Run<'T>((fun () -> __runtimeAsyncReturn (code ct)), ct)

        /// <summary>Calls the cancellable task with the ambient token when the builder binds it.</summary>
        /// <remarks>This member is on the builder type so that type inference prefers <c>CancellationToken -> Task&lt;'T&gt;</c>.</remarks>
        [<NoDynamicInvocation>]
        member inline _.Source([<InlineIfLambda>] cancellableTask: CancellationToken -> Task<'T>) =
            WithToken(fun ct -> (cancellableTask ct).GetAwaiter())

    /// <summary>Builds a cancellable value task, <c>CancellationToken -> ValueTask&lt;'T&gt;</c>, as a .NET runtime-async method.</summary>
    /// <remarks>
    /// Each call runs the computation again with the token that the caller gives.
    /// If the token is cancelled at the call, the value task is cancelled and the computation does not run.
    /// </remarks>
    type RuntimeCancellableValueTaskBuilder() =
        inherit RuntimeCancellableTaskBuilderBase()

        /// <summary>Returns a function that runs the computation as a runtime-async method with the token that it gets.</summary>
        [<NoDynamicInvocation>]
        member inline _.Run
            ([<InlineIfLambda>] code: CancellationToken -> 'T)
            : CancellationToken -> ValueTask<'T> =
            fun ct ->
                if ct.IsCancellationRequested then
                    ValueTask.FromCanceled<'T>(ct)
                else
                    __runtimeAsyncReturnValueTask (code ct)

        /// <summary>Calls the cancellable value task with the ambient token when the builder binds it.</summary>
        /// <remarks>This member is on the builder type so that type inference prefers <c>CancellationToken -> ValueTask&lt;'T&gt;</c>.</remarks>
        [<NoDynamicInvocation>]
        member inline _.Source
            ([<InlineIfLambda>] cancellableValueTask: CancellationToken -> ValueTask<'T>)
            =
            WithToken(fun ct -> (cancellableValueTask ct).GetAwaiter())

    /// <summary>Builds a cancellable task, <c>CancellationToken -> Task&lt;'T&gt;</c>, as a .NET runtime-async method.</summary>
    let cancellableTask = RuntimeCancellableTaskBuilder()

    /// <summary>Builds a cancellable task, <c>CancellationToken -> Task&lt;'T&gt;</c>, as a .NET runtime-async method that does not run on the caller context.</summary>
    let backgroundCancellableTask = RuntimeBackgroundCancellableTaskBuilder()

    /// <summary>Builds a cancellable value task, <c>CancellationToken -> ValueTask&lt;'T&gt;</c>, as a .NET runtime-async method.</summary>
    let cancellableValueTask = RuntimeCancellableValueTaskBuilder()

#endif
