namespace IcedTasks.Analyzers

open System
open System.Collections.Generic
open System.Collections.Immutable
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open IcedTasks.Analyzers.TypedTree

module ValueTasks =
    type private State = {
        Consumed: ImmutableHashSet<Symbol>
        /// Values from `Preserve()`, which permit more than one consumption.
        Preserved: ImmutableHashSet<Symbol>
        /// The union of `Consumed` at each point of the open `try` body. An exception can occur at each point.
        ReachedConsumed: ImmutableHashSet<Symbol>
        /// The intersection of `Preserved` at each point of the open `try` body.
        ReachedPreserved: ImmutableHashSet<Symbol>
        /// The code before this point always throws.
        IsUnreachable: bool
    }

    let private join left right =
        let reachedConsumed = left.ReachedConsumed.Union right.ReachedConsumed
        let reachedPreserved = left.ReachedPreserved.Intersect right.ReachedPreserved

        let exit =
            if left.IsUnreachable then
                right
            elif right.IsUnreachable then
                left
            else
                {
                    left with
                        Consumed = left.Consumed.Union right.Consumed
                        Preserved = left.Preserved.Intersect right.Preserved
                }

        {
            exit with
                ReachedConsumed = reachedConsumed
                ReachedPreserved = reachedPreserved
        }

    let private change consumed preserved state = {
        state with
            Consumed = consumed
            Preserved = preserved
            ReachedConsumed = state.ReachedConsumed.Union consumed
            ReachedPreserved = state.ReachedPreserved.Intersect preserved
    }

    /// The state at the start of a handler: the exception can come from each point of the `try` body.
    let private atException state = {
        state with
            Consumed = state.ReachedConsumed
            Preserved = state.ReachedPreserved
            IsUnreachable = false
    }

    type private Position = {
        Loops: int
        /// The parent consumes the value of the expression.
        IsConsumed: bool
    }

    type private Step =
        | Visit of Position * FSharpExpr
        | Bind of loops: int * Symbol * isPreserved: bool
        | Unpreserve of Symbol
        | Fork of Position * FSharpExpr list
        | RunTargets of Position * (Symbol list * FSharpExpr) list
        /// The code can run later, or never. Its consumptions do not affect the code after it.
        | Isolate of Step list
        | Restore of State
        | Throw
        | SaveState
        /// The code after a branch, a skipped loop, or a handler starts from the states of all paths.
        | MergeSaved
        | RestoreSaved
        | EnterTry
        | EnterHandler
        | RunFinalizer of Step list
        /// A computation puts an exception in its task, so the code after the computation runs.
        | LeaveComputation

    let rec private isPreserved expr =
        match expr with
        | IfThenElse(_, left, right) ->
            isPreserved left
            && isPreserved right
        | DecisionTree(_, targets) ->
            targets
            |> List.forall (fun (_, target) -> isPreserved target)
        | TryWith(body, _, _, _, handler, _, _) ->
            isPreserved body
            && isPreserved handler
        | DebugPoint(_, inner)
        | TryFinally(inner, _, _, _)
        | LetRec(_, inner)
        | Sequential(_, inner)
        | Let(_, inner) -> isPreserved inner
        | Call(Some instance, callee, _, _, _) ->
            isValueTask instance.Type
            && memberName callee = "Preserve"
        | _ -> false

    let private consumesInstance callee =
        match memberName callee with
        | "get_Result"
        | "AsTask"
        | "GetAwaiter"
        | "Preserve" -> true
        | _ -> false

    /// `Seq.delay` and `Map.change` call their function one time.
    let private repeatsFunction callee =
        (declaringType callee).StartsWith("Microsoft.FSharp.Collections.", StringComparison.Ordinal)
        && callee.DisplayName
           <> "delay"
        && callee.DisplayName
           <> "change"

    /// The compiler changes a partial application such as `List.map f` to `let mapping = f in fun list -> List.map mapping list`.
    let rec private repeatsArgument expr =
        match expr with
        | DebugPoint(_, inner)
        | Let(_, inner)
        | Lambda(_, inner) -> repeatsArgument inner
        | Call(None, callee, _, _, _) -> repeatsFunction callee
        | _ -> false

    let private neverReturns callee =
        (declaringType callee).StartsWith("Microsoft.FSharp.Core.", StringComparison.Ordinal)
        && match callee.DisplayName with
           | "raise"
           | "reraise"
           | "failwith"
           | "invalidArg"
           | "invalidOp"
           | "nullArg" -> true
           | _ -> false

    let rec private canReturn (symbol: Symbol) expr =
        match expr with
        | Value value -> value = symbol
        | IfThenElse(_, left, right) ->
            canReturn symbol left
            || canReturn symbol right
        | DecisionTree(_, targets) ->
            targets
            |> List.exists (fun (_, target) -> canReturn symbol target)
        | DebugPoint(_, inner)
        | Coerce(_, inner)
        | Sequential(_, inner)
        | Let(_, inner) -> canReturn symbol inner
        | _ -> false

    let private warning (symbol: Symbol) range = {
        Type = "ValueTask consumption"
        Code = "ICED002"
        Severity = Severity.Warning
        Range = range
        Message =
            $"The code can consume the ValueTask '%s{symbol.DisplayName}' more than one time. Convert it one time with AsTask(), and then await the Task."
        Fixes = []
    }

    let private inspect (body: Body) = [
        let mutable state = {
            Consumed = ImmutableHashSet.Empty
            Preserved = ImmutableHashSet.Empty
            ReachedConsumed = ImmutableHashSet.Empty
            ReachedPreserved = ImmutableHashSet.Empty
            IsUnreachable = false
        }

        let bindingLoops = Dictionary<Symbol, int>()
        let pending = Stack<Step>()
        // Each open `match` has the state at each of its targets.
        let targetStates = Stack<Dictionary<int, State>>()
        let savedStates = Stack<State>()

        let push steps =
            for step in List.rev steps do
                pending.Push step

        let at loops = { Loops = loops; IsConsumed = false }

        let visitAll loops expressions = [
            for expression in expressions do
                Visit(at loops, expression)
        ]

        let call loops parameter body = [
            Bind(loops, parameter, false)
            Visit(at loops, body)
        ]

        let runBranches position branches =
            // `join` gives the other state if one state is unreachable.
            savedStates.Push { state with IsUnreachable = true }

            push [
                for start, bindings, expression in branches do
                    Restore start

                    for symbol in bindings do
                        Bind(position.Loops, symbol, false)

                    Visit(position, expression)
                    MergeSaved

                RestoreSaved
            ]

        push [ Visit(at 0, body.Expression) ]

        while pending.Count > 0 do
            match pending.Pop() with
            | Isolate steps ->
                pending.Push(Restore state)
                push steps
            | Restore saved -> state <- saved
            | Throw -> state <- { state with IsUnreachable = true }
            | SaveState -> savedStates.Push state
            | MergeSaved -> savedStates.Push(join (savedStates.Pop()) state)
            | RestoreSaved -> state <- savedStates.Pop()
            | EnterTry ->
                savedStates.Push state

                state <- {
                    state with
                        ReachedConsumed = state.Consumed
                        ReachedPreserved = state.Preserved
                }
            | EnterHandler ->
                let start = savedStates.Pop()
                let handlerStart = atException state

                let addReached state = {
                    state with
                        ReachedConsumed = start.ReachedConsumed.Union state.ReachedConsumed
                        ReachedPreserved = start.ReachedPreserved.Intersect state.ReachedPreserved
                }

                savedStates.Push(addReached state)
                state <- addReached handlerStart
            | RunFinalizer steps ->
                let bodyExit = savedStates.Peek()

                let isSameState =
                    not bodyExit.IsUnreachable
                    && state.Consumed.SetEquals bodyExit.Consumed
                    && state.Preserved.SetEquals bodyExit.Preserved

                push [
                    if not isSameState then
                        yield! steps
                        // The code after the finalizer does not run on this path.
                        Throw
                        MergeSaved

                    RestoreSaved

                    if not bodyExit.IsUnreachable then
                        yield! steps
                ]
            | LeaveComputation ->
                let start = savedStates.Pop()

                state <- {
                    atException state with
                        ReachedConsumed = start.ReachedConsumed.Union state.ReachedConsumed
                        ReachedPreserved = start.ReachedPreserved.Intersect state.ReachedPreserved
                }
            | Unpreserve symbol ->
                state <- change state.Consumed (state.Preserved.Remove symbol) state
            | Bind(loops, symbol, preserved) ->
                if isValueTask symbol.FullType then
                    bindingLoops[symbol] <- loops

                    let preservedValues =
                        if preserved then
                            state.Preserved.Add symbol
                        else
                            state.Preserved.Remove symbol

                    state <- change (state.Consumed.Remove symbol) preservedValues state
            | Fork(position, expressions) ->
                runBranches position [
                    for expression in expressions do
                        state, [], expression
                ]
            | RunTargets(position, targets) ->
                let states = targetStates.Pop()

                runBranches position [
                    for index, (bindings, target) in List.indexed targets do
                        match states.TryGetValue index with
                        | true, start -> start, bindings, target
                        | _ -> ()
                ]
            | Visit(position, expr) ->
                let loops = position.Loops

                let consumed = { position with IsConsumed = true }

                match expr with
                | Value symbol when
                    position.IsConsumed
                    && isValueTask symbol.FullType
                    && not (state.Preserved.Contains symbol)
                    ->
                    let isRepeated =
                        not symbol.IsMutable
                        && loops > bindingLoops.GetValueOrDefault symbol

                    if
                        isRepeated
                        || state.Consumed.Contains symbol
                    then
                        warning symbol expr.Range

                    state <- change (state.Consumed.Add symbol) state.Preserved state
                | DebugPoint(_, inner)
                | AddressOf inner
                | Coerce(_, inner) -> push [ Visit(position, inner) ]
                | Let((symbol, Function(parameter, body), _), rest) when
                    symbol.IsCompilerGenerated
                    && repeatsArgument rest
                    ->
                    push [
                        Isolate(call (loops + 1) parameter body)
                        Visit(position, rest)
                    ]
                | Let((symbol, value, _), rest) ->
                    // The compiler copies a struct before it calls a member.
                    let isCopy =
                        symbol.IsCompilerGenerated
                        && isConfiguredValueTask symbol.FullType

                    push [
                        Visit((if isCopy then consumed else at loops), value)
                        Bind(loops, symbol, isPreserved value)
                        Visit(position, rest)
                    ]
                | ValueSet(symbol, value) ->
                    push [
                        Visit(at loops, value)

                        if canReturn symbol value then
                            Unpreserve symbol
                        else
                            Bind(loops, symbol, isPreserved value)
                    ]
                | Sequential(first, last) ->
                    push [
                        Visit(at loops, first)
                        Visit(position, last)
                    ]
                | IfThenElse(condition, left, right) ->
                    push [
                        Visit(at loops, condition)
                        Fork(
                            position,
                            [
                                left
                                right
                            ]
                        )
                    ]
                | DecisionTree(decision, targets) ->
                    targetStates.Push(Dictionary())

                    push [
                        Visit(at loops, decision)
                        RunTargets(position, targets)
                    ]
                | DecisionTreeSuccess(index, _) ->
                    let states = targetStates.Peek()

                    states[index] <-
                        match states.TryGetValue index with
                        | true, other -> join other state
                        | _ -> state
                | TryWith(body, _, _, _, handler, _, _) ->
                    push [
                        EnterTry
                        Visit(position, body)
                        EnterHandler
                        Visit(position, handler)
                        MergeSaved
                        RestoreSaved
                    ]
                | TryFinally(body, finalizer, _, _) ->
                    push [
                        EnterTry
                        Visit(position, body)
                        EnterHandler
                        RunFinalizer [ Visit(at loops, finalizer) ]
                    ]
                | LetRec(bindings, rest) ->
                    push [
                        for _, value, _ in bindings do
                            Visit(at loops, value)

                        Visit(position, rest)
                    ]
                | WhileLoop(condition, body, _) ->
                    push [
                        Visit(at (loops + 1), condition)
                        SaveState
                        Visit(at (loops + 1), body)
                        MergeSaved
                        RestoreSaved
                    ]
                | FastIntegerForLoop(first, last, body, _, _, _) ->
                    push [
                        yield!
                            visitAll loops [
                                first
                                last
                            ]

                        SaveState

                        match body with
                        | Function(parameter, body) -> yield! call (loops + 1) parameter body
                        | _ -> Visit(at (loops + 1), body)

                        MergeSaved
                        RestoreSaved
                    ]
                | BuilderCall(callee, [ body; Function(parameter, handler) ]) when
                    memberName callee = "TryWith"
                    ->
                    push [
                        EnterTry
                        Visit(at loops, body)
                        EnterHandler
                        yield! call loops parameter handler
                        MergeSaved
                        RestoreSaved
                    ]
                | BuilderCall(callee, [ body; Function(parameter, finalizer) ]) when
                    memberName callee = "TryFinally"
                    || memberName callee = "TryFinallyAsync"
                    ->
                    push [
                        EnterTry
                        Visit(at loops, body)
                        EnterHandler
                        RunFinalizer(call loops parameter finalizer)
                    ]
                | BuilderCall(callee, arguments) ->
                    push [
                        for argument in arguments do
                            match memberName callee, argument with
                            | "While", Function(parameter, condition) ->
                                yield! call (loops + 1) parameter condition
                            | "For", Function(parameter, body) ->
                                SaveState
                                yield! call (loops + 1) parameter body
                                MergeSaved
                                RestoreSaved
                            | "While", _ ->
                                SaveState
                                Visit(at (loops + 1), argument)
                                MergeSaved
                                RestoreSaved
                            | ("Return" | "Yield"), _ -> Visit(at loops, argument)
                            | _, Function(parameter, body) -> yield! call loops parameter body
                            | _ when bindsOperand callee -> Visit(consumed, argument)
                            | _ -> Visit(at loops, argument)
                    ]
                | Call(Some instance, callee, _, _, arguments) when
                    isValueTask instance.Type
                    && memberName callee = "ConfigureAwait"
                    ->
                    push [
                        Visit(position, instance)
                        yield! visitAll loops arguments
                    ]
                | Call(Some instance, callee, _, _, arguments) when
                    (isValueTask instance.Type
                     || isConfiguredValueTask instance.Type)
                    && consumesInstance callee
                    ->
                    push [
                        Visit(consumed, instance)
                        yield! visitAll loops arguments
                    ]
                | Call(_, callee, _, _, arguments) when callee.CompiledName = "EnumerateWhile" ->
                    push [ Isolate(visitAll (loops + 1) arguments) ]
                | Call(None, callee, _, _, arguments) when neverReturns callee ->
                    push [
                        yield! visitAll loops arguments
                        Throw
                    ]
                | Call(None, callee, _, _, arguments) when repeatsFunction callee ->
                    push [
                        for argument in arguments do
                            match argument with
                            | Function(parameter, body) -> Isolate(call (loops + 1) parameter body)
                            | _ -> Visit(at loops, argument)
                    ]
                | Application(Function(parameter, body), _, arguments) ->
                    let isComputation = parameter.CompiledName = "builder@"

                    let steps = [
                        yield! visitAll loops arguments

                        if isComputation then
                            EnterTry

                        yield! call loops parameter body

                        if isComputation then
                            LeaveComputation
                    ]

                    let startsHere =
                        not isComputation
                        || isTask expr.Type
                        || isValueTask expr.Type
                        || position.IsConsumed

                    push (if startsHere then steps else [ Isolate steps ])
                | Lambda(parameter, body) -> push [ Isolate(call loops parameter body) ]
                | ObjectMembers(constructor, members) ->
                    push [
                        Visit(at loops, constructor)

                        for parameters, body in members do
                            Isolate [
                                for parameter in parameters do
                                    Bind(loops, parameter, false)

                                Visit(at loops, body)
                            ]
                    ]
                | NewDelegate _
                | Quote _ -> push [ Isolate(visitAll loops expr.ImmediateSubExpressions) ]
                | _ -> push (visitAll loops expr.ImmediateSubExpressions)
    ]

    /// <summary>Reports <c>ICED002</c> from the <c>fsharp-analyzers</c> command.</summary>
    [<CliAnalyzer("IcedTasks.ValueTasks",
                  "Finds a ValueTask that the code can consume more than one time.",
                  HelpUri)>]
    let cli: Analyzer<CliContext> = fun ctx -> inspectBodies inspect ctx.TypedTree

    /// <summary>Reports <c>ICED002</c> in an editor.</summary>
    [<EditorAnalyzer("IcedTasks.ValueTasks",
                     "Finds a ValueTask that the code can consume more than one time.",
                     HelpUri)>]
    let editor: Analyzer<EditorContext> = fun ctx -> inspectBodies inspect ctx.TypedTree
