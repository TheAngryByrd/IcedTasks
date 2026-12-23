module CancellationTokenExamples

open System
open System.Threading
open System.Threading.Tasks
open IcedTasks

#if RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

let inTask (work: Async<int>) (ct: CancellationToken) =
    task {
        let! value = work // ICED003: ct
        return value
    }

let inFSharpCoreTask (work: Async<int>) (ct: CancellationToken) =
    Microsoft.FSharp.Control.TaskBuilder.task {
        let! value = work // ICED003: ct
        return value
    }

let inFSharpCoreBackgroundTask (work: Async<int>) (ct: CancellationToken) =
    Microsoft.FSharp.Control.TaskBuilder.backgroundTask {
        return! work // ICED003: ct
    }

let inBackgroundTask (work: Async<int>) (ct: CancellationToken) =
    backgroundTask {
        return! work // ICED003: ct
    }

let inValueTask (work: Async<unit>) (ct: CancellationToken) =
    valueTask {
        do! work // ICED003: ct
    }

let inColdTask (work: Async<int>) (ct: CancellationToken) =
    coldTask {
        let! value = work // ICED003: ct
        return value + 1
    }

let inPoolingValueTask (work: Async<int>) (ct: CancellationToken) =
    poolingValueTask {
        return! work // ICED003: ct
    }

let twoSources (work: Async<int>) (ct: CancellationToken) =
    task {
        let! a = work // ICED003: ct
        and! b = Task.FromResult 1
        return a + b
    }

let nested (work: Async<int>) (ct: CancellationToken) =
    cancellableTask {
        let! value =
            task {
                return! work // ICED003: ct
            }

        return value
    }

let lambda (work: Async<int>) =
    fun (token: CancellationToken) ->
        task {
            return! work // ICED003: token
        }

let localTuple (work: Async<int>) =
    let run (count: int, token: CancellationToken) =
        task {
            let! value = work // ICED003: token

            return
                value
                + count
        }

    run

type Service(work: Async<int>) =
    member _.Load(id: int, stoppingToken: CancellationToken) =
        task {
            let! value = work // ICED003: stoppingToken
            return value + id
        }

let inCancellableTask (work: Async<int>) (ct: CancellationToken) =
    cancellableTask {
        let! value = work
        return value
    }

let inCancellableValueTask (work: Async<int>) (ct: CancellationToken) =
    cancellableValueTask { return! work }

let inAsync (work: Async<int>) (ct: CancellationToken) =
    async {
        let! value = work
        return value
    }

let withToken (work: Async<int>) (ct: CancellationToken) =
    task {
        let! value = Async.StartAsTask(work, cancellationToken = ct)
        return value
    }

let noToken (work: Async<int>) =
    task {
        let! value = work
        return value
    }

let returnsAsync (work: Async<int>) (ct: CancellationToken) = task { return work }

let otherFunction (work: Async<int>) =
    let wait (ct: CancellationToken) = Task.FromCanceled ct

    task {
        do! wait CancellationToken.None
        return! work
    }

let whileBang (work: Async<bool>) (ct: CancellationToken) =
    task {
        while! work do // ICED003: ct
            ()
    }

let conditional flag (work: Async<int>) (ct: CancellationToken) =
    task {
        if flag then
            return! work // ICED003: ct
        else
            return 0
    }

type Runner =
    abstract Run: Async<int> * CancellationToken -> Task<int>

let objectExpression () =
    { new Runner with
        member _.Run(work, token) =
            task {
                return! work // ICED003: token
            }
    }

type OptionalToken() =
    member _.Load(work: Async<int>, ?stoppingToken: CancellationToken) =
        task {
            return! work // ICED003: stoppingToken
        }

let pairParameter (work: Async<int>) (pair: int * CancellationToken) =
    task {
        return! work // ICED003: CancellationToken
    }

let localToken (work: Async<int>) (source: CancellationTokenSource) =
    let first = source.Token
    let second = first
    task { return! work }

let localTuple' (work: Async<int>) (load: unit -> int * CancellationToken) =
    let count, token = load ()

    task {
        let! value = work

        return
            value
            + count
    }

let boundToken (work: Async<int>) =
    cancellableTask {
        let! token = CancellableTask.getCancellationToken ()
        let! value = task { return! work }
        return value, token
    }

let eachToken (work: Async<int>) (tokens: CancellationToken list) =
    task {
        for token in tokens do
            let! _ = work
            ()
    }

let returnedFunction (work: Async<int>) =
    task {
        return
            fun (token: CancellationToken) ->
                task {
                    return! work // ICED003: token
                }
    }

let boundFunction (work: Async<int>) =
    cancellableTask {
        return!
            (fun (token: CancellationToken) ->
                task {
                    return! work // ICED003: token
                }
            )
    }
