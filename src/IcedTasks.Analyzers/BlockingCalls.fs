namespace IcedTasks.Analyzers

open System
open System.Collections.Generic
open System.Collections.Immutable
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open IcedTasks.Analyzers.TypedTree

module BlockingCalls =
    let private blockingName callee =
        let name = memberName callee

        match declaringType callee, name with
        | ("System.Threading.Tasks.Task`1" | "System.Threading.Tasks.ValueTask`1"), "get_Result" ->
            Some "Result"
        | ("System.Threading.Tasks.Task" | "System.Threading.Tasks.Task`1"),
          ("Wait" | "WaitAll" | "WaitAny") -> Some name
        | "Microsoft.FSharp.Control.FSharpAsync", "RunSynchronously" -> Some name
        | awaiter, "GetResult" when
            awaiter.StartsWith("System.Runtime.CompilerServices.", StringComparison.Ordinal)
            && awaiter.Contains "Task"
            ->
            Some name
        | _ -> None

    let private isAsyncResult ty =
        match ty with
        | ColdTask _ -> true
        | _ ->
            isTask ty
            || isValueTask ty

    let private isAwaitTask callee =
        memberName callee = "AwaitTask"
        && match declaringType callee with
           | "Microsoft.FSharp.Control.FSharpAsync"
           | "IcedTasks.AsyncEx" -> true
           | _ -> false

    /// Matches `operand |> callee`.
    let private (|PipedCall|_|) expr =
        match expr with
        | PipeRight(operand, parameter, Call(None, callee, _, _, [ Local argument ])) when
            argument = parameter
            ->
            Some(operand, callee)
        | _ -> None

    /// Removes the wrappers that wait for the same work, such as `ConfigureAwait`, `GetAwaiter`, and `Async.AwaitTask`.
    let rec private unwrap expr =
        match expr with
        | DebugPoint(_, inner)
        | Coerce(_, inner)
        | AddressOf inner -> unwrap inner
        // The compiler copies a struct such as an awaiter before it calls a member.
        | Let((copy, value, _), rest) ->
            match unwrap rest with
            | Local symbol when symbol = copy -> unwrap value
            | inner -> inner
        | Call(Some instance, callee, _, _, _) when
            (declaringType callee).StartsWith("System.", StringComparison.Ordinal)
            && (memberName callee = "ConfigureAwait"
                || memberName callee = "GetAwaiter")
            ->
            unwrap instance
        | Call(None, callee, _, _, [ inner ]) when isAwaitTask callee -> unwrap inner
        | PipedCall(inner, callee) when isAwaitTask callee -> unwrap inner
        | _ -> expr

    /// Gets the local value that the expression waits for.
    let private (|Awaited|_|) expr =
        match unwrap expr with
        // An assignment can replace a mutable value with work that is not complete.
        | Local symbol when not symbol.IsMutable -> Some symbol
        | _ -> None

    let private isTaskFunction name callee =
        memberName callee = name
        && declaringType callee = "System.Threading.Tasks.Task"

    /// Gets the result of `left = right` if the call has the given result.
    let private comparison callee result =
        match declaringType callee, memberName callee with
        | "Microsoft.FSharp.Core.Operators", "op_Equality"
        | "Microsoft.FSharp.Core.LanguagePrimitives", "PhysicalEquality"
        | "System.Object", "ReferenceEquals" -> Some result
        | "Microsoft.FSharp.Core.Operators", "op_Inequality" -> Some(not result)
        | _ -> None

    let private (|Boolean|_|) expr =
        match expr with
        | Const((:? bool as value), _) -> Some value
        | _ -> None

    /// Gets the values that are complete when the condition has the given result.
    let rec private completeWhen (complete: ImmutableHashSet<Symbol>) result condition =
        let completeWhen = completeWhen complete

        match condition with
        | DebugPoint(_, inner) -> completeWhen result inner
        // `winner = work` proves that `work` is complete if `winner` is complete.
        | Call(None, callee, _, _, [ Awaited left; Awaited right ]) when
            comparison callee result = Some true
            && (complete.Contains left
                || complete.Contains right)
              ->
              [
                  left
                  right
              ]
        | Call(None, callee, _, _, ([ inner; Boolean value ] | [ Boolean value; inner ])) ->
            match comparison callee result with
            | Some isEqual -> completeWhen (value = isEqual) inner
            | None -> []
        | Call(Some(Awaited symbol), callee, _, _, _) when result ->
            match memberName callee with
            | "get_IsCompleted"
            | "get_IsCompletedSuccessfully"
            | "get_IsFaulted"
            | "get_IsCanceled" -> [ symbol ]
            | _ -> []
        | Call(None, callee, _, _, [ inner ]) when
            memberName callee = "Not"
            && declaringType callee = "Microsoft.FSharp.Core.Operators"
            ->
            completeWhen (not result) inner
        // The compiler changes `left && right` to `if left then right else false`.
        | IfThenElse(left, right, Boolean false) when result ->
            completeWhen true left
            @ completeWhen true right
        // The compiler changes `left || right` to `if left then true else right`.
        | IfThenElse(left, Boolean true, right) when not result ->
            completeWhen false left
            @ completeWhen false right
        | _ -> []

    /// Gets the values that are complete after code awaits this operand.
    let rec private completeAfter operand =
        match unwrap operand with
        | Awaited symbol -> [ symbol ]
        | BuilderCall(callee, arguments) when bindsOperand callee ->
            List.collect completeAfter arguments
        | NewArray(_, items)
        | NewUnionCase(_, _, items) -> List.collect completeAfter items
        | Call(None, callee, _, _, arguments) when isTaskFunction "WhenAll" callee ->
            List.collect completeAfter arguments
        | PipedCall(items, callee) when isTaskFunction "WhenAll" callee -> completeAfter items
        | _ -> []

    /// The result of `Task.WhenAny` is a complete task.
    let rec private givesCompleteTask operand =
        match unwrap operand with
        | BuilderCall(callee, arguments) when bindsOperand callee ->
            List.exists givesCompleteTask arguments
        | PipedCall(_, callee)
        | Call(None, callee, _, _, _) -> isTaskFunction "WhenAny" callee
        | _ -> false

    /// `Wait(0)` reads the state and does not wait.
    let private isPoll arguments =
        arguments
        |> List.exists (
            function
            | Const(value, _) -> value.Equals 0
            | _ -> false
        )

    let private inspect body = [
        let pending = Stack<bool * ImmutableHashSet<Symbol> * FSharpExpr>()
        pending.Push(false, ImmutableHashSet.Empty, body.Expression)

        while pending.Count > 0 do
            let isInside, complete, expr = pending.Pop()

            let visit symbols child =
                pending.Push(isInside, complete.Union symbols, child)

            let isComplete value =
                match value with
                | Awaited symbol -> complete.Contains symbol
                | _ -> false

            match expr with
            | Call(instance, callee, _, _, arguments) when isInside ->
                match blockingName callee with
                | Some name when
                    not (Option.exists isComplete instance)
                    && not (isPoll arguments)
                      ->
                      {
                          Type = "Blocking call"
                          Code = "ICED005"
                          Severity = Severity.Warning
                          Range = expr.Range
                          Message =
                              $"The call '%s{name}' blocks a thread in a computation expression. Use let! or do! to await the work."
                          Fixes = []
                      }
                | _ -> ()
            | _ -> ()

            match expr with
            | Application(Function(parameter, inner), _, arguments) when
                isBuilder parameter
                && isAsyncResult expr.Type
                ->
                pending.Push(true, complete, inner)

                for argument in arguments do
                    visit [] argument
            | BuilderCall(callee, arguments) when bindsOperand callee ->
                let awaited = List.collect completeAfter arguments
                let bindsCompleteTask = List.exists givesCompleteTask arguments

                for argument in arguments do
                    match argument with
                    | Function(parameter, continuation) when bindsCompleteTask ->
                        visit
                            (parameter
                             :: awaited)
                            continuation
                    | Function(_, continuation) -> visit awaited continuation
                    | _ -> visit [] argument
            | Call(Some instance, callee, _, _, arguments) when
                memberName callee = "ContinueWith"
                && isTask instance.Type
                ->
                visit [] instance

                for argument in arguments do
                    match argument with
                    | NewDelegate(_, Function(parameter, continuation)) ->
                        visit [ parameter ] continuation
                    | _ -> visit [] argument
            | IfThenElse(condition, left, right) ->
                visit [] condition
                visit (completeWhen complete true condition) left
                visit (completeWhen complete false condition) right
            | Let((symbol, value, _), rest) ->
                visit [] value

                visit
                    [
                        if
                            isComplete value
                            && not symbol.IsMutable
                        then
                            symbol
                    ]
                    rest
            | _ ->
                for child in expr.ImmediateSubExpressions do
                    visit [] child
    ]

    /// <summary>Reports <c>ICED005</c> from the <c>fsharp-analyzers</c> command.</summary>
    [<CliAnalyzer("IcedTasks.BlockingCalls",
                  "Finds calls that block a thread in a computation expression.",
                  HelpUri)>]
    let cli: Analyzer<CliContext> = fun ctx -> inspectBodies inspect ctx.TypedTree

    /// <summary>Reports <c>ICED005</c> in an editor.</summary>
    [<EditorAnalyzer("IcedTasks.BlockingCalls",
                     "Finds calls that block a thread in a computation expression.",
                     HelpUri)>]
    let editor: Analyzer<EditorContext> = fun ctx -> inspectBodies inspect ctx.TypedTree
