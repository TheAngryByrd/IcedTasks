namespace IcedTasks.Analyzers

open System
open System.Collections.Generic
open System.Collections.Immutable
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open IcedTasks.Analyzers.TypedTree

module ValueTasks =
    /// The facts about a value that the code can assign.
    type private Source = {
        IsConsumed: bool
        IsPreserved: bool
        /// The assignment can keep the value that this symbol already has.
        Kept: Symbol option
    }

    type private State = {
        Consumed: ImmutableHashSet<Symbol>
        /// Values from `Preserve()`, which permit more than one consumption.
        Preserved: ImmutableHashSet<Symbol>
        /// The union of `Consumed` at each point of the open `try` body. An exception can occur at each point.
        ReachedConsumed: ImmutableHashSet<Symbol>
        /// The intersection of `Preserved` at each point of the open `try` body.
        ReachedPreserved: ImmutableHashSet<Symbol>
        /// The result of the most recent expression that an assignment or a `let` receives.
        Source: Source
        /// The code before this point always throws.
        IsUnreachable: bool
    }

    let private newValue = {
        IsConsumed = false
        IsPreserved = false
        Kept = None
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
                        Source = {
                            IsConsumed =
                                left.Source.IsConsumed
                                || right.Source.IsConsumed
                            IsPreserved =
                                left.Source.IsPreserved
                                && right.Source.IsPreserved
                            Kept = Option.orElse right.Source.Kept left.Source.Kept
                        }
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

    /// Adds the states that the code reached before the `try` body.
    let private addReached start state = {
        state with
            ReachedConsumed = start.ReachedConsumed.Union state.ReachedConsumed
            ReachedPreserved = start.ReachedPreserved.Intersect state.ReachedPreserved
    }

    /// What the parent does with the value of the expression.
    type private Use =
        | Other
        | Consume
        /// The parent assigns the value to this symbol.
        | Assign of Symbol

    let private isAssigned usage =
        match usage with
        | Assign _ -> true
        | Other
        | Consume -> false

    type private Position = { Loops: int; Use: Use }

    type private Step =
        | Visit of Position * FSharpExpr
        | SetSource of Source
        /// Continues with the source from before a finalizer, which can consume the kept value.
        | RestoreSource of State
        /// Gives the symbol the facts in `State.Source`.
        | Bind of loops: int * Symbol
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

    /// The walk gives the position of these expressions to the expressions that give their value.
    let private passesPosition expr =
        match expr with
        | DebugPoint _
        | AddressOf _
        | Coerce _
        | Let _
        | LetRec _
        | Sequential _
        | IfThenElse _
        | DecisionTree _
        | TryWith _
        | TryFinally _ -> true
        | _ -> false

    let private isPreserve expr =
        match expr with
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

    /// Finds out if the code consumes the copy that the compiler makes of a receiver.
    let rec private consumesCopy isResultConsumed copy expr =
        match expr with
        | DebugPoint(_, inner) -> consumesCopy isResultConsumed copy inner
        | Call(Some(Local instance), callee, _, _, _) ->
            instance = copy
            && isValueTask copy.FullType
            && (consumesInstance callee
                || (isResultConsumed
                    && memberName callee = "ConfigureAwait"))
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

    /// Matches `raise error`, `error |> raise`, and `raise <| error`.
    let rec private (|NeverReturns|_|) expr =
        match expr with
        | DebugPoint(_, NeverReturns arguments) -> Some arguments
        | Call(None, callee, _, _, arguments) when neverReturns callee -> Some arguments
        | PipeRight(operand, _, NeverReturns _) -> Some [ operand ]
        | Call(None, callee, _, _, [ Function(_, NeverReturns _); operand ]) when
            memberName callee = "op_PipeLeft"
            && declaringType callee = "Microsoft.FSharp.Core.Operators"
            ->
            Some [ operand ]
        | _ -> None

    /// The code can skip these steps.
    let private skippable steps = [
        SaveState
        yield! steps
        MergeSaved
        RestoreSaved
    ]

    let private tryWith (body: Step) handler = [
        EnterTry
        body
        EnterHandler
        yield! handler
        MergeSaved
        RestoreSaved
    ]

    let private tryFinally (body: Step) finalizer = [
        EnterTry
        body
        EnterHandler
        RunFinalizer finalizer
    ]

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
            Source = newValue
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

        let at loops = { Loops = loops; Use = Other }

        let bindNew loops symbol = [
            SetSource newValue
            Bind(loops, symbol)
        ]

        let assign loops (symbol: Symbol) value = [
            if isValueTask symbol.FullType then
                Visit({ Loops = loops; Use = Assign symbol }, value)
                Bind(loops, symbol)
            else
                Visit(at loops, value)
        ]

        let visitAll loops expressions = [
            for expression in expressions do
                Visit(at loops, expression)
        ]

        let call loops parameter body = [
            yield! bindNew loops parameter
            Visit(at loops, body)
        ]

        let runBranches position branches =
            // `join` gives the other state if one state is unreachable.
            savedStates.Push { state with IsUnreachable = true }

            push [
                for start, bindings, expression in branches do
                    Restore start

                    for symbol in bindings do
                        yield! bindNew position.Loops symbol

                    Visit(position, expression)
                    MergeSaved

                RestoreSaved
            ]

        push [ Visit(at 0, body.Expression) ]

        while pending.Count > 0 do
            match pending.Pop() with
            | Visit _
            | SetSource _
            | RestoreSource _
            | Bind _ when state.IsUnreachable -> ()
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
                savedStates.Push(addReached start state)
                state <- addReached start (atException state)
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
                        RestoreSource bodyExit
                ]
            | LeaveComputation -> state <- addReached (savedStates.Pop()) (atException state)
            | SetSource source -> state <- { state with Source = source }
            | RestoreSource bodyExit ->
                let isConsumedByFinalizer symbol =
                    state.Consumed.Contains symbol
                    && not (bodyExit.Consumed.Contains symbol)

                state <- {
                    state with
                        Source = {
                            bodyExit.Source with
                                IsConsumed =
                                    bodyExit.Source.IsConsumed
                                    || Option.exists isConsumedByFinalizer bodyExit.Source.Kept
                        }
                }
            | Bind(loops, symbol) ->
                if isValueTask symbol.FullType then
                    bindingLoops[symbol] <- loops

                    let consumed =
                        if state.Source.IsConsumed then
                            state.Consumed.Add symbol
                        else
                            state.Consumed.Remove symbol

                    let preserved =
                        if state.Source.IsPreserved then
                            state.Preserved.Add symbol
                        else
                            state.Preserved.Remove symbol

                    state <- change consumed preserved state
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

                let consumed = { position with Use = Consume }

                match expr with
                | Local symbol when position.Use = Assign symbol ->
                    push [
                        SetSource {
                            IsConsumed = state.Consumed.Contains symbol
                            IsPreserved = state.Preserved.Contains symbol
                            Kept = Some symbol
                        }
                    ]
                | _ when
                    isAssigned position.Use
                    && not (passesPosition expr)
                    ->
                    push [
                        Visit(at loops, expr)
                        SetSource {
                            newValue with
                                IsPreserved = isPreserve expr
                        }
                    ]
                | Value symbol when
                    position.Use = Consume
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
                    let isConsumedCopy =
                        symbol.IsCompilerGenerated
                        && (isConfiguredValueTask symbol.FullType
                            || consumesCopy (position.Use = Consume) symbol rest)

                    push [
                        if isConsumedCopy then
                            Visit(consumed, value)
                            yield! bindNew loops symbol
                        else
                            yield! assign loops symbol value

                        Visit(position, rest)
                    ]
                | ValueSet(symbol, value) -> push (assign loops symbol value)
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
                    push (tryWith (Visit(position, body)) [ Visit(position, handler) ])
                | TryFinally(body, finalizer, _, _) ->
                    push (tryFinally (Visit(position, body)) [ Visit(at loops, finalizer) ])
                | LetRec(bindings, rest) ->
                    push [
                        for _, value, _ in bindings do
                            Visit(at loops, value)

                        Visit(position, rest)
                    ]
                | WhileLoop(condition, body, _) ->
                    push [
                        Visit(at (loops + 1), condition)
                        yield! skippable [ Visit(at (loops + 1), body) ]
                    ]
                | FastIntegerForLoop(first, last, body, _, _, _) ->
                    push [
                        yield!
                            visitAll loops [
                                first
                                last
                            ]

                        yield!
                            skippable [
                                match body with
                                | Function(parameter, body) ->
                                    yield! call (loops + 1) parameter body
                                | _ -> Visit(at (loops + 1), body)
                            ]
                    ]
                | BuilderCall(callee, [ body; Function(parameter, handler) ]) when
                    memberName callee = "TryWith"
                    ->
                    push (tryWith (Visit(at loops, body)) (call loops parameter handler))
                | BuilderCall(callee, [ body; Function(parameter, finalizer) ]) when
                    memberName callee = "TryFinally"
                    || memberName callee = "TryFinallyAsync"
                    ->
                    push (tryFinally (Visit(at loops, body)) (call loops parameter finalizer))
                | BuilderCall(callee, arguments) ->
                    push [
                        for argument in arguments do
                            match memberName callee, argument with
                            | "While", Function(parameter, condition) ->
                                yield! call (loops + 1) parameter condition
                            | "For", Function(parameter, body) ->
                                yield! skippable (call (loops + 1) parameter body)
                            | "While", _ -> yield! skippable [ Visit(at (loops + 1), argument) ]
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
                | NeverReturns arguments ->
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
                    let isComputation = isBuilder parameter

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
                        || position.Use = Consume

                    push (if startsHere then steps else [ Isolate steps ])
                | Lambda(parameter, body) -> push [ Isolate(call loops parameter body) ]
                | ObjectMembers(constructor, members) ->
                    push [
                        Visit(at loops, constructor)

                        for parameters, body in members do
                            Isolate [
                                for parameter in parameters do
                                    yield! bindNew loops parameter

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
