namespace IcedTasks.Analyzers

open System.Collections.Generic
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open IcedTasks.Analyzers.TypedTree

module CancellationTokens =
    let private buildersWithoutToken =
        Set.ofList [
            "Microsoft.FSharp.Control.TaskBuilderBase"
            "Microsoft.FSharp.Control.TaskBuilder"
            "Microsoft.FSharp.Control.BackgroundTaskBuilder"
            "IcedTasks.TaskBase.TaskBuilderBase"
            "IcedTasks.ColdTasks.ColdTaskBuilderBase"
            "IcedTasks.Polyfill.RuntimeTask.RuntimeTaskBase.RuntimeTaskBuilderBase"
        ]

    let private isToken (symbol: Symbol) =
        let ty = symbol.FullType.StripAbbreviations()

        isCancellationToken ty
        || (ty.HasTypeDefinition
            && ty.TypeDefinition.TryFullName = Some "Microsoft.FSharp.Core.FSharpOption`1"
            && isCancellationToken ty.GenericArguments[0])

    let private tokenName (symbol: Symbol) =
        if symbol.IsCompilerGenerated then
            "CancellationToken"
        else
            symbol.DisplayName

    let private inspect body = [
        let pending = Stack<string option * FSharpExpr>()
        // The compiler replaces the pattern of a tuple parameter with a parameter of its own.
        let patterns = HashSet<Symbol>()

        let enter token (parameters: Symbol list) expr =
            for parameter in parameters do
                if parameter.IsCompilerGenerated then
                    patterns.Add parameter
                    |> ignore

            let token =
                parameters
                |> List.tryFind isToken
                |> Option.map tokenName
                |> Option.orElse token

            pending.Push(token, expr)

        enter None body.Parameters body.Expression

        while pending.Count > 0 do
            let token, expr = pending.Pop()

            let visit children =
                for child in children do
                    pending.Push(token, child)

            match expr with
            | BuilderCall(callee, arguments) ->
                match token with
                | Some name when
                    bindsOperand callee
                    && buildersWithoutToken.Contains(declaringType callee)
                    ->
                    for argument in arguments do
                        if isAsync argument.Type then
                            {
                                Type = "Cancellation token"
                                Code = "ICED003"
                                Severity = Severity.Info
                                Range = argument.Range
                                Message =
                                    $"The cancellation token '%s{name}' does not reach this Async. Use cancellableTask, or start the Async with Async.StartAsTask and the token."
                                Fixes = []
                            }
                | _ -> ()

                for argument in arguments do
                    match memberName callee, argument with
                    | ("Return" | "Yield" | "Source" | "ReturnFrom" | "ReturnFromFinal"), _ ->
                        visit [ argument ]
                    // The parameter of a continuation is the result of a bind, or a loop value.
                    | _, Function(_, continuation) -> visit [ continuation ]
                    | _ -> visit [ argument ]
            | Lambda(parameter, inner) -> enter token [ parameter ] inner
            | ObjectMembers(constructor, members) ->
                visit [ constructor ]

                for parameters, inner in members do
                    enter token parameters inner
            | Let((symbol, (TupleGet(_, _, Local source) | Local source), _), rest) when
                isToken symbol
                && patterns.Contains source
                ->
                pending.Push(Some(tokenName symbol), rest)
            | _ -> visit expr.ImmediateSubExpressions
    ]

    /// <summary>Reports <c>ICED003</c> from the <c>fsharp-analyzers</c> command.</summary>
    [<CliAnalyzer("IcedTasks.CancellationTokens",
                  "Finds an Async that a task expression binds without the cancellation token in scope.",
                  HelpUri)>]
    let cli: Analyzer<CliContext> = fun ctx -> inspectBodies inspect ctx.TypedTree

    /// <summary>Reports <c>ICED003</c> in an editor.</summary>
    [<EditorAnalyzer("IcedTasks.CancellationTokens",
                     "Finds an Async that a task expression binds without the cancellation token in scope.",
                     HelpUri)>]
    let editor: Analyzer<EditorContext> = fun ctx -> inspectBodies inspect ctx.TypedTree
