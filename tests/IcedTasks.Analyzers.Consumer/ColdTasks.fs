module ColdTaskExamples

open System
open System.Threading
open System.Threading.Tasks
open IcedTasks

#if RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

let private save () : CancellableTask<unit> = cancellableTask { return () }
let private count () : ColdTask<int> = coldTask { return 1 }
let private read () : CancellableValueTask<int> = cancellableValueTask { return 1 }
let private saveUnit: CancellableTask = fun ct -> Task.FromCanceled ct
let private countUnit: ColdTask = fun () -> Task.CompletedTask
let private readUnit: CancellableValueTask = fun _ -> ValueTask()
let private work () = async { return 1 }

let piped () =
    save ()
    |> ignore // ICED004: CancellableTask

    count ()
    |> ignore // ICED004: ColdTask

    read ()
    |> ignore // ICED004: CancellableValueTask

    saveUnit
    |> ignore // ICED004: CancellableTask

    countUnit
    |> ignore // ICED004: ColdTask

    readUnit
    |> ignore // ICED004: CancellableValueTask

    work ()
    |> ignore // ICED004: Async

let direct () =
    ignore (save ()) // ICED004: CancellableTask
    ignore (count ()) // ICED004: ColdTask
    ignore (read ()) // ICED004: CancellableValueTask
    ignore (work ()) // ICED004: Async

let discarded () =
    let _ = save () // ICED004: CancellableTask
    let _ = count () // ICED004: ColdTask
    let _ = read () // ICED004: CancellableValueTask
    let _ = saveUnit // ICED004: CancellableTask
    let _ = countUnit // ICED004: ColdTask
    let _ = readUnit // ICED004: CancellableValueTask
    let _ = work () // ICED004: Async
    ()

let inTask () =
    task {
        save ()
        |> ignore // ICED004: CancellableTask

        let _ = work () // ICED004: Async
        return ()
    }

let expression () =
    cancellableTask { return 1 }
    |> ignore // ICED004: CancellableTask

let inferred () =
    (fun (ct: CancellationToken) -> Task.FromCanceled ct)
    |> ignore // ICED004: CancellableTask

let composed =
    save
    >> ignore // ICED004: CancellableTask

let eachItem (items: Async<int> list) =
    items
    |> List.iter ignore // ICED004: Async

let started (ct: CancellationToken) =
    save () ct
    |> ignore

    count () ()
    |> ignore

    read () ct
    |> ignore

    let _ = save () ct
    let _ = Async.StartAsTask(work ())

    task { return 1 }
    |> ignore

    valueTask { return 1 }
    |> ignore

let otherFunctions (format: int -> string) (next: unit -> int) (check: CancellationToken -> bool) =
    format
    |> ignore

    next
    |> ignore

    check
    |> ignore

    let _ = format
    ()

let bound () =
    cancellableTask {
        do! save ()
        let! _ = read ()
        let! _ = work ()
        return ()
    }

let returned () =
    printfn "start"
    save ()

let _ = save () // ICED004: CancellableTask

save ()
|> ignore // ICED004: CancellableTask

let ignoreWork: Async<int> -> unit = ignore

let ignoreValue (value: Async<int>) = ignore value // ICED004: Async
