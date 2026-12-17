namespace IcedTasks.Benchmarks

open System
open System.Threading
open System.Threading.Tasks
open BenchmarkDotNet.Attributes
open IcedTasks

#if BENCHMARK_RUNTIME_ASYNC
open IcedTasks.Polyfill.RuntimeTask
#endif

module private TailCallWorkload =
    let whileLoop yieldEachStep count =
        cancellableTask {
            let mutable n = count
            let mutable sum = 0

            while n > 0 do
                if yieldEachStep then
                    do! Task.Yield()

                sum <- sum + n
                n <- n - 1

            return sum
        }

    let rec tailCall yieldEachStep n sum : CancellableTask<int> =
        tailCallCancellableTask {
            if n = 0 then
                return sum
            else
                if yieldEachStep then
                    do! Task.Yield()

                return! tailCall yieldEachStep (n - 1) (sum + n)
        }

[<MemoryDiagnoser>]
type WhileVsTailCallBenchmarks() =
    [<Params(16, 128)>]
    member val Count = 0 with get, set

    [<Params(false, true)>]
    member val YieldEachStep = false with get, set

    [<Benchmark(Baseline = true)>]
    member this.While() =
        TailCallWorkload.whileLoop this.YieldEachStep this.Count CancellationToken.None

    [<Benchmark>]
    member this.TailCall() =
        TailCallWorkload.tailCall this.YieldEachStep this.Count 0 CancellationToken.None

    [<GlobalSetup>]
    member this.CheckResults() =
        let expected =
            this.Count
            * (this.Count
               + 1)
            / 2

        let check name (work: Task<int>) =
            let actual = work.WaitAsync(TimeSpan.FromSeconds(30.)).GetAwaiter().GetResult()

            if
                actual
                <> expected
            then
                failwithf "%s returned %d instead of %d" name actual expected

        check "While" (this.While())
        check "TailCall" (this.TailCall())

[<MemoryDiagnoser>]
type CancellableTaskCallBenchmarks() =
    let leaf = cancellableTask { return 42 }
    let other = cancellableTask { return 43 }

    [<Benchmark>]
    member _.ReturnFrom() =
        (cancellableTask { return! leaf }) CancellationToken.None

    [<Benchmark>]
    member _.Bind() =
        (cancellableTask {
            let! value = leaf
            return value
        })
            CancellationToken.None

    [<Benchmark>]
    member _.MergeSources() =
        (cancellableTask {
            let! left = leaf
            and! right = other

            return
                left
                + right
        })
            CancellationToken.None

    [<GlobalSetup>]
    member this.CheckResults() =
        let results =
            [
                this.ReturnFrom()
                this.Bind()
                this.MergeSources()
            ]
            |> List.map (fun work ->
                work.WaitAsync(TimeSpan.FromSeconds(30.)).GetAwaiter().GetResult()
            )

        if
            results
            <> [
                42
                42
                85
            ]
        then
            failwithf "Unexpected call results: %A" results
