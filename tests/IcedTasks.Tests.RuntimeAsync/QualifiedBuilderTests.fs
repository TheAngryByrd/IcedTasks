module IcedTasksConsumer.RuntimeQualifiedBuilderTests

open System.Threading
open System.Threading.Tasks
open Expecto
open IcedTasks.Polyfill.RuntimeTask.RuntimeCancellableTaskBase

let private builder =
    IcedTasks.Polyfill.RuntimeTask.RuntimeCancellableTasks.tailCallCancellableTask

let private leaf: CancellationToken -> Task<int> = builder { return 11 }

let private returns: CancellationToken -> Task<int> = builder { return! leaf }

let private binds: CancellationToken -> Task<int> =
    builder {
        let! x = leaf
        return x + 1
    }

let private merges: CancellationToken -> Task<int> =
    builder {
        let! a = leaf
        and! b = leaf
        return a + b
    }

[<Tests>]
let tests =
    testList "Runtime-async qualified tailCallCancellableTask" [
        testCase
            "with only RuntimeCancellableTaskBase open, it binds and returns a cancellable task"
        <| fun () ->
            let token = CancellationToken.None
            let deadline = System.TimeSpan.FromSeconds 10.

            let result (task: Task<int>) =
                task.WaitAsync(deadline).GetAwaiter().GetResult()

            Expect.equal (result (returns token)) 11 "return!"
            Expect.equal (result (binds token)) 12 "let!"
            Expect.equal (result (merges token)) 22 "let! and!"
    ]
