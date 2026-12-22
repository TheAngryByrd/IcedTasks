namespace IcedTasks.Analyzers

open System.Collections.Generic
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open IcedTasks.Analyzers.TypedTree

module ColdTasks =
    let private warning range (ty: FSharpType) =
        match ty with
        | ColdTask kind -> [
            {
                Type = "Ignored cold task"
                Code = "ICED004"
                Severity = Severity.Warning
                Range = range
                Message =
                    $"This expression ignores a '%s{kind}' and does not start it. Bind it with do! or let!, or start it."
                Fixes = []
            }
          ]
        | _ -> []

    let private (|Ignore|_|) expr =
        match expr with
        | Call(_, callee, _, _, [ value ]) when
            callee.FullName = "Microsoft.FSharp.Core.Operators.ignore"
            ->
            Some value
        | _ -> None

    /// Matches `ignore` as a function value, for example in `value |> ignore`.
    let private (|IgnoreFunction|_|) expr =
        match expr with
        | Function(parameter, (Ignore(Value value) as body)) when
            parameter.IsCompilerGenerated
            && value = parameter
            ->
            Some(parameter.FullType, body.Range)
        | _ -> None

    let private inspect body = [
        if body.IsDiscarded then
            yield! warning body.Expression.Range body.Expression.Type

        let pending = Stack [ body.Expression ]

        while pending.Count > 0 do
            let expr = pending.Pop()

            match expr with
            | Ignore(Value value) when value.IsCompilerGenerated -> ()
            | Ignore value -> yield! warning value.Range value.Type
            // The compiler names the first argument of a partial application such as `List.iter ignore`.
            | Let((symbol, IgnoreFunction(ty, range), _), _) when symbol.IsCompilerGenerated ->
                yield! warning range ty
            | Sequential(first, _) -> yield! warning first.Range first.Type
            | Call(_, _, _, _, arguments)
            | Application(_, _, arguments) ->
                for argument in arguments do
                    match argument with
                    | IgnoreFunction(ty, range) -> yield! warning range ty
                    | _ -> ()
            | _ -> ()

            for child in expr.ImmediateSubExpressions do
                pending.Push child
    ]

    /// <summary>Reports <c>ICED004</c> from the <c>fsharp-analyzers</c> command.</summary>
    [<CliAnalyzer("IcedTasks.ColdTasks",
                  "Finds cold tasks that the code ignores and does not start.",
                  HelpUri)>]
    let cli: Analyzer<CliContext> = fun ctx -> inspectBodies inspect ctx.TypedTree

    /// <summary>Reports <c>ICED004</c> in an editor.</summary>
    [<EditorAnalyzer("IcedTasks.ColdTasks",
                     "Finds cold tasks that the code ignores and does not start.",
                     HelpUri)>]
    let editor: Analyzer<EditorContext> = fun ctx -> inspectBodies inspect ctx.TypedTree
