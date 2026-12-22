namespace IcedTasks.Analyzers

open System.Collections.Generic
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open FSharp.Compiler.Text

module TailCalls =
    type private Symbol = FSharpMemberOrFunctionOrValue

    type private Builder =
        | StateMachine
        | RuntimeAsync
        | Derived

    type private Position =
        | Result
        | ProtectedResult
        | Outside
        | Body of Builder
        | Argument of Builder
        | Pending

    type private CallKind =
        | Returned
        | ReturnedFromTry
        | Forwarded of Builder
        | Awaited

    type private Edge = {
        Callee: Symbol
        Location: range
        Kind: CallKind
        InComputation: bool
    }

    let private builderEntity (entity: FSharpEntity) =
        if
            entity.Assembly.SimpleName
            <> "IcedTasks"
        then
            None
        else
            match entity.TryFullName with
            | Some "IcedTasks.CancellableTasks.TailCallCancellableTaskBuilder" -> Some StateMachine
            | Some "IcedTasks.Polyfill.RuntimeTask.RuntimeCancellableTasks.RuntimeTailCallCancellableTaskBuilder" ->
                Some RuntimeAsync
            | _ -> None

    let private builder (memberInfo: Symbol) =
        memberInfo.ApparentEnclosingEntity
        |> Option.bind builderEntity

    let rec private inheritsBuilder (entity: FSharpEntity) =
        match entity.BaseType with
        | Some parent when parent.HasTypeDefinition ->
            (builderEntity parent.TypeDefinition).IsSome
            || inheritsBuilder parent.TypeDefinition
        | _ -> false

    /// The builder that runs the body, and the builder that makes the function result.
    let private resolve run (instance: FSharpExpr) =
        let receiver = instance.Type.StripAbbreviations()

        if
            receiver.HasTypeDefinition
            && inheritsBuilder receiver.TypeDefinition
        then
            Some(
                Derived,
                builder run
                |> Option.defaultValue Derived
            )
        else
            builder run
            |> Option.map (fun kind -> kind, kind)

    type private FunctionInfo = {
        Results: Set<Builder>
        Edges: ResizeArray<Edge>
    }

    let private inspectBinding (bindings: Queue<Symbol option * FSharpExpr>) body =
        let mutable results = Set.empty
        let edges = ResizeArray<Edge>()
        let pending = Stack<Position * FSharpExpr>()
        let visit position expression = pending.Push(position, expression)
        visit Result body

        while pending.Count > 0 do
            let position, expr = pending.Pop()

            let inner =
                match position with
                | Result
                | ProtectedResult
                | Outside -> Outside
                | Body _ -> position
                | Argument _
                | Pending -> Pending

            let edge callee =
                edges.Add {
                    Callee = callee
                    Location = expr.Range
                    Kind =
                        match position with
                        | Result -> Returned
                        | ProtectedResult -> ReturnedFromTry
                        | Argument kind -> Forwarded kind
                        | _ -> Awaited
                    InComputation =
                        match position with
                        | Result
                        | ProtectedResult
                        | Outside -> false
                        | _ -> true
                }

            let returnsResult =
                position = Result
                || position = ProtectedResult

            match expr with
            | LetRec(locals, rest) ->
                for symbol, value, _ in locals do
                    bindings.Enqueue(Some symbol, value)

                visit position rest
            | Let((_, value, _), rest) ->
                visit inner value
                visit position rest
            | Lambda(_, rest) when returnsResult -> visit position rest
            | IfThenElse(condition, left, right) when returnsResult ->
                visit Outside condition
                visit position left
                visit position right
            | DecisionTree(decision, targets) when returnsResult ->
                visit Outside decision

                for _, target in targets do
                    visit position target
            | TryWith(body, _, _, _, handler, _, _) when returnsResult ->
                visit ProtectedResult body
                visit ProtectedResult handler
            | TryFinally(body, cleanup, _, _) when returnsResult ->
                visit ProtectedResult body
                visit Outside cleanup
            | Sequential(first, last) when returnsResult ->
                visit Outside first
                visit position last
            | Application(Lambda(_, Call(_, run, _, _, [ content ])), _, [ instance ]) when
                run.CompiledName = "Run"
                ->
                visit inner instance

                match position, resolve run instance with
                | (Result | ProtectedResult), Some(body, result) ->
                    results <- Set.add result results
                    visit (Body body) content
                | Argument outer, Some(body, result) when outer = result ->
                    visit (Body body) content
                | _, Some _ -> visit Pending content
                | _, None -> visit inner content
            | Call(_, finalCall, _, _, [ Call(_, source, _, _, [ argument ]) ]) when
                finalCall.CompiledName = "ReturnFromFinal"
                && source.CompiledName = "Source"
                ->
                match position, builder finalCall with
                | Body kind, Some final when
                    (kind = final
                     || kind = Derived)
                    && builder source = Some final
                    ->
                    visit (Argument kind) argument
                | _ -> visit inner argument
            | Call(_, callee, _, _, _) ->
                edge callee

                for child in expr.ImmediateSubExpressions do
                    visit inner child
            | Application(Value callee, _, arguments) ->
                edge callee

                for argument in arguments do
                    visit inner argument
            | Value callee -> edge callee
            | DebugPoint(_, rest) -> visit position rest
            | _ ->
                for child in expr.ImmediateSubExpressions do
                    visit inner child

        { Results = results; Edges = edges }

    let private callGraph (tree: FSharpImplementationFileContents) =
        let functions = Dictionary<Symbol, FunctionInfo>()
        let bindings = Queue<Symbol option * FSharpExpr>()
        let declarations = Stack<_>(tree.Declarations)

        while declarations.Count > 0 do
            match declarations.Pop() with
            | FSharpImplementationFileDeclaration.Entity(_, members) ->
                for item in members do
                    declarations.Push item
            | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(name, _, body) when
                TypedTree.canConvert body
                ->
                bindings.Enqueue(Some name, body)
            | FSharpImplementationFileDeclaration.InitAction body when TypedTree.canConvert body ->
                bindings.Enqueue(None, body)
            | _ -> ()

        while bindings.Count > 0 do
            let name, body = bindings.Dequeue()
            let info = inspectBinding bindings body

            name
            |> Option.iter (fun symbol -> functions[symbol] <- info)

        functions

    /// Adds the results of each callee that a function returns without a computation.
    let private forwardResults (functions: Dictionary<Symbol, FunctionInfo>) =
        let forwarders = Dictionary<Symbol, ResizeArray<Symbol>>()

        for name in functions.Keys do
            forwarders[name] <- ResizeArray()

        for KeyValue(name, info) in functions do
            for edge in info.Edges do
                match edge.Kind, forwarders.TryGetValue edge.Callee with
                | (Returned | ReturnedFromTry), (true, callers) -> callers.Add name
                | _ -> ()

        let pending = Queue<Symbol>(functions.Keys)

        while pending.Count > 0 do
            let name = pending.Dequeue()
            let results = functions[name].Results

            for forwarder in forwarders[name] do
                let info = functions[forwarder]

                if not (Set.isSubset results info.Results) then
                    functions[forwarder] <- {
                        info with
                            Results = Set.union results info.Results
                    }

                    pending.Enqueue forwarder

    let private stronglyConnectedComponents
        includeEdge
        (functions: Dictionary<Symbol, FunctionInfo>)
        =

        let callers = Dictionary<Symbol, ResizeArray<Symbol>>()

        for name in functions.Keys do
            callers[name] <- ResizeArray()

        let seen = HashSet<Symbol>()
        let finished = Stack<Symbol>()
        let work = Stack<Symbol * bool>()

        for root in functions.Keys do
            work.Push(root, false)

            while work.Count > 0 do
                let name, exiting = work.Pop()

                if exiting then
                    finished.Push name
                elif seen.Add name then
                    work.Push(name, true)

                    for edge in functions[name].Edges do
                        match callers.TryGetValue edge.Callee with
                        | true, parents when includeEdge edge ->
                            parents.Add name
                            work.Push(edge.Callee, false)
                        | _ -> ()

        let groups = Dictionary<Symbol, Symbol>()
        let pending = Stack<Symbol>()

        for root in finished do
            pending.Push root

            while pending.Count > 0 do
                let name = pending.Pop()

                if groups.TryAdd(name, root) then
                    for parent in callers[name] do
                        pending.Push parent

        groups

    let private warning (info: FunctionInfo) (target: FunctionInfo) isDirectCycle edge =
        let sameBuilder =
            Some "Use the same tailCallCancellableTask builder throughout the recursive cycle."

        let guidance =
            match edge.Kind with
            | Forwarded Derived ->
                Some
                    "Use the built-in tailCallCancellableTask builder. A derived builder awaits the call."
            | Forwarded kind when target.Results = Set.singleton kind -> None
            | ReturnedFromTry when isDirectCycle ->
                Some
                    "Move the recursive call out of try or use. The pending handler or cleanup keeps the caller on the stack."
            | Returned
            | ReturnedFromTry when target.Results = info.Results -> None
            | Forwarded _
            | Returned
            | ReturnedFromTry -> sameBuilder
            | Awaited ->
                Some
                    "Pass the unstarted call directly to return! in the computation that the function returns, with no pending work or cleanup."

        guidance
        |> Option.map (fun suggestion -> {
            Type = "Tail call"
            Code = "ICED001"
            Severity = Severity.Warning
            Range = edge.Location
            Message = $"Cannot verify a tail call to '%s{edge.Callee.DisplayName}'. %s{suggestion}"
            Fixes = []
        })

    let private inspect tree =
        let functions = callGraph tree
        forwardResults functions
        let groups = stronglyConnectedComponents (fun _ -> true) functions

        // These calls run before the function returns its cold computation.
        let directGroups =
            stronglyConnectedComponents (fun edge -> not edge.InComputation) functions

        [
            for KeyValue(caller, info) in functions do
                for edge in info.Edges do
                    if
                        edge.InComputation
                        || not info.Results.IsEmpty
                    then
                        match groups.TryGetValue edge.Callee with
                        | true, group when group = groups[caller] ->
                            let isDirectCycle = directGroups[caller] = directGroups[edge.Callee]

                            match warning info functions[edge.Callee] isDirectCycle edge with
                            | Some diagnostic -> yield diagnostic
                            | None -> ()
                        | _ -> ()
        ]

    let private inspectOption tree =
        async {
            return
                tree
                |> Option.map inspect
                |> Option.defaultValue []
        }

    /// <summary>Reports <c>ICED001</c> from the <c>fsharp-analyzers</c> command.</summary>
    [<CliAnalyzer("IcedTasks.TailCalls",
                  "Finds recursive calls that tailCallCancellableTask cannot hand over.",
                  "https://www.jimmybyrd.me/IcedTasks/How-To-Guides/Check-tail-calls-with-an-analyzer.html")>]
    let cli: Analyzer<CliContext> = fun ctx -> inspectOption ctx.TypedTree

    /// <summary>Reports <c>ICED001</c> in an editor.</summary>
    [<EditorAnalyzer("IcedTasks.TailCalls",
                     "Finds recursive calls that tailCallCancellableTask cannot hand over.",
                     "https://www.jimmybyrd.me/IcedTasks/How-To-Guides/Check-tail-calls-with-an-analyzer.html")>]
    let editor: Analyzer<EditorContext> = fun ctx -> inspectOption ctx.TypedTree
