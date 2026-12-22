module PointerExamples

#nowarn "9"

open System.Threading.Tasks
open Microsoft.FSharp.NativeInterop

// FSharp.Compiler.Service cannot convert this function. The rules must still check the other functions of the file.
let pinned (data: int[]) =
    use pointer = fixed data
    NativePtr.read pointer

let twice (pending: ValueTask<int>) =
    pending.Result
    + pending.Result // ICED002: pending
