namespace IcedTasks.Tests

module ExpectoTemplate =

    open Expecto

    [<EntryPoint>]
    let main argv =
#if TEST_NET6_0_OR_GREATER
        match argv with
        | [| "--tail-call-probe"; name |] ->
            CancellableTaskTailCallTests.runProbe name
            0
        | _ -> Tests.runTestsInAssemblyWithCLIArgs [] argv
#else
        Tests.runTestsInAssemblyWithCLIArgs [] argv
#endif
