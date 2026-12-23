namespace IcedTasks.Analyzers

open System.Collections.Generic
open FSharp.Analyzers.SDK
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns

module internal TypedTree =
    type Symbol = FSharpMemberOrFunctionOrValue

    [<Literal>]
    let HelpUri =
        "https://www.jimmybyrd.me/IcedTasks/How-To-Guides/Check-async-code-with-analyzers.html"

    type Body = {
        /// A top-level expression, such as `let _ =`, has no name, and the code does not keep its value.
        Name: Symbol option
        Parameters: Symbol list
        Expression: FSharpExpr
    }

    /// FSharp.Compiler.Service converts an expression when code reads it. The conversion throws for some valid code, such as `use pin = fixed data`.
    let canConvert (body: FSharpExpr) =
        let pending = Stack [ body ]

        try
            while pending.Count > 0 do
                for child in pending.Pop().ImmediateSubExpressions do
                    pending.Push child

            true
        with _ ->
            false

    /// Gets each function, value, and top-level expression that FSharp.Compiler.Service can convert.
    let bodies (tree: FSharpImplementationFileContents) =
        let declarations = Stack<_>(List.rev tree.Declarations)

        [
            while declarations.Count > 0 do
                match declarations.Pop() with
                | FSharpImplementationFileDeclaration.Entity(_, members) ->
                    for item in List.rev members do
                        declarations.Push item
                | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(name, parameters, body) -> {
                    Name = Some name
                    Parameters = List.concat parameters
                    Expression = body
                  }
                | FSharpImplementationFileDeclaration.InitAction body -> {
                    Name = None
                    Parameters = []
                    Expression = body
                  }
        ]
        |> List.filter (fun body -> canConvert body.Expression)

    /// Some syntax, such as `while!`, puts one source expression in the tree two times.
    let inspectBodies
        (inspect: Body -> Message list)
        (tree: FSharpImplementationFileContents option)
        =
        async {
            return
                tree
                |> Option.map bodies
                |> Option.defaultValue []
                |> List.collect inspect
                |> List.distinctBy _.Range
        }

    let hasName name (ty: FSharpType) =
        let ty = ty.StripAbbreviations()

        ty.HasTypeDefinition
        && ty.TypeDefinition.TryFullName = Some name

    let isAsync ty =
        hasName "Microsoft.FSharp.Control.FSharpAsync`1" ty

    let isCancellationToken ty =
        hasName "System.Threading.CancellationToken" ty

    let isTask ty =
        hasName "System.Threading.Tasks.Task" ty
        || hasName "System.Threading.Tasks.Task`1" ty

    let isValueTask ty =
        hasName "System.Threading.Tasks.ValueTask" ty
        || hasName "System.Threading.Tasks.ValueTask`1" ty

    /// The type that `ValueTask.ConfigureAwait` returns.
    let isConfiguredValueTask ty =
        hasName "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable" ty
        || hasName "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1" ty

    let private isUnit ty = hasName "Microsoft.FSharp.Core.Unit" ty

    /// Matches the function type, because type inference does not always keep the IcedTasks abbreviation.
    let (|ColdTask|_|) (ty: FSharpType) =
        let ty = ty.StripAbbreviations()

        if isAsync ty then
            Some "Async"
        elif not ty.IsFunctionType then
            None
        else
            let input = ty.GenericArguments[0]
            let output = ty.GenericArguments[1]

            if
                isUnit input
                && isTask output
            then
                Some "ColdTask"
            elif
                isCancellationToken input
                && isTask output
            then
                Some "CancellableTask"
            elif
                isCancellationToken input
                && isValueTask output
            then
                Some "CancellableValueTask"
            else
                None

    /// The compiler gives an extension member a name such as `TaskBuilderBase.Bind`.
    let memberName (symbol: Symbol) =
        let name = symbol.CompiledName

        name.Substring(
            name.LastIndexOf '.'
            + 1
        )

    let declaringType (symbol: Symbol) =
        symbol.ApparentEnclosingEntity
        |> Option.bind _.TryFullName
        |> Option.defaultValue ""

    let rec (|Function|_|) expr =
        match expr with
        | Lambda(parameter, body) -> Some(parameter, body)
        | DebugPoint(_, Function result) -> Some result
        | _ -> None

    let rec (|Local|_|) expr =
        match expr with
        | Value symbol -> Some symbol
        | AddressOf(Local symbol)
        | Coerce(_, Local symbol)
        | DebugPoint(_, Local symbol) -> Some symbol
        | _ -> None

    /// Matches `operand |> fun parameter -> body`. The compiler also gives `operand |> callee` this shape.
    let (|PipeRight|_|) expr =
        match expr with
        | Call(None, callee, _, _, [ operand; Function(parameter, body) ]) when
            memberName callee = "op_PipeRight"
            && declaringType callee = "Microsoft.FSharp.Core.Operators"
            ->
            Some(operand, parameter, body)
        | _ -> None

    /// The compiler gives this name to the builder of a computation expression.
    let isBuilder (symbol: Symbol) = symbol.CompiledName = "builder@"

    /// Matches a call that the compiler makes on the builder of a computation expression.
    let (|BuilderCall|_|) expr =
        match expr with
        | Call(Some(Value instance), callee, _, _, arguments) when isBuilder instance ->
            Some(callee, arguments)
        | _ -> None

    /// The builder members that receive the operand of `let!`, `do!`, `return!`, `and!`, `match!`, or `use!`.
    let bindsOperand symbol =
        match memberName symbol with
        | "Bind"
        | "BindReturn"
        | "ReturnFrom"
        | "ReturnFromFinal"
        | "MergeSources"
        | "Source" -> true
        | _ -> false

    /// Gets the constructor call of an object expression, and the parameters and the body of each member.
    let (|ObjectMembers|_|) expr =
        match expr with
        | ObjectExpr(_, constructor, overrides, interfaces) ->
            let members = [
                for item in
                    overrides
                    @ List.collect snd interfaces do
                    List.concat item.CurriedParameterGroups, item.Body
            ]

            Some(constructor, members)
        | _ -> None
