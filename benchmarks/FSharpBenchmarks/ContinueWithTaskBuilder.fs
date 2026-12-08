namespace IcedTasks.Benchmarks

open System
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks
open Microsoft.FSharp.Core.CompilerServices

[<AutoOpen>]
module internal ContinueWithTasks =
    let inline private invoke ([<InlineIfLambda>] body: 'T -> Task<'U>) value =
        try
            body value
        with ex ->
            let mutable result = AsyncTaskMethodBuilder<'U>.Create()
            result.SetException(ex)
            result.Task

    let inline private continueWith (source: Task) ([<InlineIfLambda>] next: unit -> Task<'T>) =
        source
            .ContinueWith(
                (fun (_: Task) -> invoke next ()),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            )
            .Unwrap()

    let inline private bindAwaiter
        (awaiter: ^Awaiter :> INotifyCompletion)
        ([<InlineIfLambda>] next: 'T -> Task<'U>)
        =
        let struct (ready, pending) =
            if (^Awaiter: (member IsCompleted: bool) awaiter) then
                struct (Task.CompletedTask, ValueNone)
            else
                let signal = TaskCompletionSource()
                struct (signal.Task, ValueSome signal)

        let result =
            continueWith ready (fun () -> next ((^Awaiter: (member GetResult: unit -> 'T) awaiter)))

        match pending with
        | ValueSome signal -> awaiter.OnCompleted(fun () -> signal.SetResult())
        | ValueNone -> ()

        result

    type ContinueWithTaskBuilder() =
        member inline _.Return(value) = Task.FromResult(value)
        member inline _.Zero() = Task.FromResult(())
        member inline _.Delay([<InlineIfLambda>] body: unit -> Task<'T>) = fun () -> body ()
        member inline _.Run([<InlineIfLambda>] body: unit -> Task<'T>) = invoke body ()

        member inline _.Bind(source: Task<'T>, [<InlineIfLambda>] next: 'T -> Task<'U>) =
            continueWith source (fun () -> next (source.GetAwaiter().GetResult()))

        member inline _.Bind(source: Task, [<InlineIfLambda>] next: unit -> Task<'T>) =
            continueWith
                source
                (fun () ->
                    source.GetAwaiter().GetResult()
                    next ()
                )

        member inline this.Bind(source: ValueTask<'T>, [<InlineIfLambda>] next: 'T -> Task<'U>) =
            this.Bind(source.AsTask(), next)

        member inline _.Using(resource: 'Resource, [<InlineIfLambda>] body: 'Resource -> Task<'T>) =
            let result = invoke body resource

            continueWith
                result
                (fun () ->
                    if not (isNull (box resource)) then
                        (resource :> IDisposable).Dispose()

                    result
                )

        member inline this.For(items: seq<'T>, [<InlineIfLambda>] body: 'T -> Task<unit>) =
            this.Using(
                items.GetEnumerator(),
                fun iterator ->
                    let rec loop () =
                        if iterator.MoveNext() then
                            this.Bind(body iterator.Current, loop)
                        else
                            this.Zero()

                    loop ()
            )

    let continueWithTask = ContinueWithTaskBuilder()

    [<AutoOpen>]
    module LowPriority =
        type ContinueWithTaskBuilder with
            [<NoEagerConstraintApplication>]
            member inline _.Bind
                (awaiter: #INotifyCompletion, [<InlineIfLambda>] next: 'T -> Task<'U>)
                =
                bindAwaiter awaiter next

            [<NoEagerConstraintApplication>]
            member inline _.Bind(awaitable: ^Awaitable, [<InlineIfLambda>] next: 'T -> Task<'U>) =
                let awaiter = (^Awaitable: (member GetAwaiter: unit -> ^Awaiter) awaitable)
                bindAwaiter awaiter next
