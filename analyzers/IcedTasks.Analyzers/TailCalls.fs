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
        | Body of Builder
        | Argument of Builder
        | Other

    type private Edge = {
        Callee: Symbol
        Location: range
        ForwardedBy: Builder option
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

    let private resolve run (instance: FSharpExpr) =
        let receiver = instance.Type.StripAbbreviations()

        if
            receiver.HasTypeDefinition
            && inheritsBuilder receiver.TypeDefinition
        then
            Some Derived
        else
            builder run

    type private FunctionInfo = {
        Builders: Set<Builder>
        Edges: ResizeArray<Edge>
    }

    let private inspectBinding (bindings: Queue<Symbol option * FSharpExpr>) body =
        let mutable builders = Set.empty
        let edges = ResizeArray<Edge>()
        let pending = Stack<Position * FSharpExpr>()
        let visit position expression = pending.Push(position, expression)
        visit Result body

        while pending.Count > 0 do
            let position, expr = pending.Pop()

            let inner =
                match position with
                | Body _ -> position
                | _ -> Other

            let edge callee =
                let forwarded =
                    match position with
                    | Argument kind -> Some kind
                    | _ -> None

                edges.Add {
                    Callee = callee
                    Location = expr.Range
                    ForwardedBy = forwarded
                }

            match expr with
            | LetRec(locals, rest) ->
                for symbol, value, _ in locals do
                    bindings.Enqueue(Some symbol, value)

                visit position rest
            | Let((_, value, _), rest) ->
                visit inner value
                visit position rest
            | Lambda(_, rest) when position = Result -> visit Result rest
            | IfThenElse(condition, left, right) when position = Result ->
                visit Other condition
                visit Result left
                visit Result right
            | DecisionTree(decision, targets) when position = Result ->
                visit Other decision

                for _, target in targets do
                    visit Result target
            | TryWith(body, _, _, _, handler, _, _) when position = Result ->
                visit Result body
                visit Result handler
            | TryFinally(body, cleanup, _, _) when position = Result ->
                visit Result body
                visit Other cleanup
            | Sequential(first, last) when position = Result ->
                visit Other first
                visit Result last
            | Application(Lambda(_, Call(_, run, _, _, [ content ])), _, [ instance ]) when
                run.CompiledName = "Run"
                ->
                visit Other instance

                match position, resolve run instance with
                | Result, Some kind ->
                    builders <- Set.add kind builders
                    visit (Body kind) content
                | Argument outer, Some kind when outer = kind -> visit (Body kind) content
                | _ -> visit Other content
            | Call(_, finalCall, _, _, [ Call(_, source, _, _, [ argument ]) ]) when
                finalCall.CompiledName = "ReturnFromFinal"
                && source.CompiledName = "Source"
                ->
                match position with
                | Body kind when
                    builder finalCall = Some kind
                    && builder source = Some kind
                    ->
                    visit (Argument kind) argument
                | _ -> visit Other argument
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

        { Builders = builders; Edges = edges }

    let private callGraph (tree: FSharpImplementationFileContents) =
        let functions = Dictionary<Symbol, FunctionInfo>()
        let bindings = Queue<Symbol option * FSharpExpr>()
        let declarations = Stack<_>(tree.Declarations)

        while declarations.Count > 0 do
            match declarations.Pop() with
            | FSharpImplementationFileDeclaration.Entity(_, members) ->
                for item in members do
                    declarations.Push item
            | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(name, _, body) ->
                bindings.Enqueue(Some name, body)
            | FSharpImplementationFileDeclaration.InitAction body -> bindings.Enqueue(None, body)

        while bindings.Count > 0 do
            let name, body = bindings.Dequeue()
            let info = inspectBinding bindings body

            name
            |> Option.iter (fun symbol -> functions[symbol] <- info)

        functions

    let private stronglyConnectedComponents (functions: Dictionary<Symbol, FunctionInfo>) =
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
                        | true, parents ->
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

    let private warning (info: FunctionInfo) (target: FunctionInfo) edge =
        let guidance =
            match edge.ForwardedBy with
            | _ when info.Builders.Contains Derived ->
                Some
                    "Use the built-in tailCallCancellableTask builder. A derived builder awaits the call."
            | Some kind when
                target.Builders = Set.singleton kind
                && target.Builders = info.Builders
                ->
                None
            | Some _ ->
                Some "Use the same tailCallCancellableTask builder throughout the recursive cycle."
            | None ->
                Some "Pass the unstarted call directly to return! with no pending work or cleanup."

        guidance
        |> Option.map (fun suggestion -> {
            Type = "Tail call"
            Code = "ICED001"
            Severity = Severity.Warning
            Range = edge.Location
            Message = $"Cannot verify a tail call to '{edge.Callee.DisplayName}'. {suggestion}"
            Fixes = []
        })

    let private inspect tree =
        let functions = callGraph tree
        let groups = stronglyConnectedComponents functions

        [
            for KeyValue(caller, info) in functions do
                if not info.Builders.IsEmpty then
                    for edge in info.Edges do
                        match groups.TryGetValue edge.Callee with
                        | true, group when group = groups[caller] ->
                            match warning info functions[edge.Callee] edge with
                            | Some diagnostic -> yield diagnostic
                            | None -> ()
                        | _ -> ()
        ]

    [<CliAnalyzer "IcedTasks.TailCalls">]
    let cli: Analyzer<CliContext> =
        fun ctx ->
            async {
                return
                    ctx.TypedTree
                    |> Option.map inspect
                    |> Option.defaultValue []
            }

    [<EditorAnalyzer "IcedTasks.TailCalls">]
    let editor: Analyzer<EditorContext> =
        fun ctx ->
            async {
                return
                    ctx.TypedTree
                    |> Option.map inspect
                    |> Option.defaultValue []
            }
