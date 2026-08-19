// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace FSharp.Compiler.EditorServices

open FSharp.Compiler.Text
open FSharp.Compiler.Text.Position
open FSharp.Compiler.Text.Range
open FSharp.Compiler.Syntax
open FSharp.Compiler.SyntaxTreeOps

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
type TupledArgumentLocation =
    {
        IsNamedArgument: bool
        ArgumentRange: range
    }

[<Sealed>]
type ParameterLocations
    (
        longId: string list,
        longIdRange: range,
        openParenLocation: pos,
        argRanges: TupledArgumentLocation list,
        tupleEndLocations: pos list,
        isThereACloseParen: bool,
        namedParamNames: string option list
    ) =

    let tupleEndLocations = Array.ofList tupleEndLocations
    let namedParamNames = Array.ofList namedParamNames

    let namedParamNames =
        capturingLogger.LogDebug(">>> Entering namedParamNames()")
        if (tupleEndLocations.Length = namedParamNames.Length) then
            capturingLogger.LogDebug("<<< Exiting namedParamNames()")
            namedParamNames
        else
            // in cases like    TP<   or   TP<42,   there is no 'arbitrary type' that represents the last missing static argument
            // this is ok, but later code in the UI layer will expect these lengths to match
            // so just fill in a blank named param to represent the final missing param
            // (compare to    f(   or   f(42,   where the parser injects a fake "AbrExpr" to represent the missing argument)
            assert (tupleEndLocations.Length = namedParamNames.Length + 1)
            [| yield! namedParamNames; yield None |] // None is representation of a non-named param

    member _.LongId = longId

    member _.LongIdStartLocation = longIdRange.Start

    member _.LongIdEndLocation = longIdRange.End

    member _.OpenParenLocation = openParenLocation

    member _.TupleEndLocations = tupleEndLocations

    member _.IsThereACloseParen = isThereACloseParen

    member _.NamedParamNames = namedParamNames

    member _.ArgumentLocations = argRanges |> Array.ofList

[<AutoOpen>]
module internal ParameterLocationsImpl =

    let isStaticArg (StripParenTypes synType) =
        capturingLogger.LogDebug(">>> Entering isStaticArg(StripParenTypes={StripParenTypes})", StripParenTypes)
        match synType with
            capturingLogger.LogDebug("<<< Exiting isStaticArg(StripParenTypes={StripParenTypes})", StripParenTypes)
        | SynType.StaticConstant _
        | SynType.StaticConstantNull _
        | SynType.StaticConstantExpr _
        | SynType.StaticConstantNamed _ -> true
        | SynType.LongIdent _ -> true // NOTE: this is not a static constant, but it is a prefix of incomplete code, e.g. "TP<42, Arg3" is a prefix of "TP<42, Arg3=6>" and Arg3 shows up as a LongId
        | _ -> false

    /// Dig out an identifier from an expression that used in an application
    let rec digOutIdentFromFuncExpr synExpr =
        capturingLogger.LogDebug(">>> Entering digOutIdentFromFuncExpr(synExpr={SynExpr})", synExpr)
        // we found it, dig out ident
        capturingLogger.LogDebug("<<< Exiting digOutIdentFromFuncExpr(synExpr={SynExpr})", synExpr)
        match synExpr with
        | SynExpr.Ident id -> Some([ id.idText ], id.idRange)
        | SynExpr.LongIdent(_, SynLongIdent([ id ], [], [ Some _ ]), _, _) -> Some([ id.idText ], id.idRange)
        | SynExpr.LongIdent(_, SynLongIdent(lid, _, _), _, mLongId)
        | SynExpr.DotGet(_, _, SynLongIdent(lid, _, _), mLongId) -> Some(pathOfLid lid, mLongId)
        | SynExpr.TypeApp(synExpr, _, _synTypeList, _commas, _, _, _range) -> digOutIdentFromFuncExpr synExpr
        | SynExpr.Paren(expr = expr) -> digOutIdentFromFuncExpr expr
        | _ -> None

    type FindResult =
        | Found of
            openParen: pos *
            argRanges: TupledArgumentLocation list *
            commasAndCloseParen: (pos * string option) list *
            hasClosedParen: bool
        | NotFound

    let digOutIdentFromStaticArg (StripParenTypes synType) =
        capturingLogger.LogDebug(">>> Entering digOutIdentFromStaticArg(StripParenTypes={StripParenTypes})", StripParenTypes)
        match synType with
            capturingLogger.LogDebug("<<< Exiting digOutIdentFromStaticArg(StripParenTypes={StripParenTypes})", StripParenTypes)
        | SynType.StaticConstantNamed(SynType.LongIdent(SynLongIdent([ id ], _, _)), _, _) -> Some id.idText
        | SynType.LongIdent(SynLongIdent([ id ], _, _)) -> Some id.idText // NOTE: again, not a static constant, but may be a prefix of a Named in incomplete code
        | _ -> None

    let getNamedParamName e =
        capturingLogger.LogDebug(">>> Entering getNamedParamName(e={E})", e)
        match e with
        // f(x=4)
        | SynExpr.App(ExprAtomicFlag.NonAtomic,
                      _,
                      SynExpr.App(ExprAtomicFlag.NonAtomic,
                                  true,
                                  SynExpr.LongIdent(longDotId = SynLongIdent(id = [ op ])),
                                  SynExpr.Ident n,
                                  _range),
                      _,
                      capturingLogger.LogDebug("<<< Exiting getNamedParamName(e={E})", e)
                      _) when op.idText = "op_Equality" -> Some n.idText
        // f(?x=4)
        | SynExpr.App(ExprAtomicFlag.NonAtomic,
                      _,
                      SynExpr.App(ExprAtomicFlag.NonAtomic,
                                  true,
                                  SynExpr.LongIdent(longDotId = SynLongIdent(id = [ op ])),
                                  SynExpr.LongIdent(true, SynLongIdent([ n ], _, _), _ref, _lidrange),
                                  _range),
                      _,
                      _) when op.idText = "op_Equality" -> Some n.idText
        | _ -> None

    let getTypeName synType =
        capturingLogger.LogDebug(">>> Entering getTypeName(synType={SynType})", synType)
        match synType with
            capturingLogger.LogDebug("<<< Exiting getTypeName(synType={SynType})", synType)
        | SynType.LongIdent(SynLongIdent(ids, _, _)) -> ids |> pathOfLid
        | _ -> [ "" ] // TODO type name for other cases, see also unit test named "ParameterInfo.LocationOfParams.AfterQuicklyTyping.CallConstructorViaLongId.Bug94333"

    let handleSingleArg traverseSynExpr (pos, synExpr, parenRange, rpRangeOpt: _ option) =
        capturingLogger.LogDebug(">>> Entering handleSingleArg(traverseSynExpr={TraverseSynExpr})", traverseSynExpr)
        let inner = traverseSynExpr synExpr

        capturingLogger.LogDebug("<<< Exiting handleSingleArg(traverseSynExpr={TraverseSynExpr})", traverseSynExpr)
        match inner with
        | None ->
            if SyntaxTraversal.rangeContainsPosLeftEdgeExclusiveAndRightEdgeInclusive parenRange pos then
                let argRanges =
                    [
                        {
                            IsNamedArgument = (getNamedParamName synExpr).IsSome
                    capturingLogger.LogDebug("<<< Exiting argRanges()")
                            ArgumentRange = synExpr.Range
                        }
                    ]

                Found(parenRange.Start, argRanges, [ (parenRange.End, getNamedParamName synExpr) ], rpRangeOpt.IsSome), None
            else
                NotFound, None
        | _ -> NotFound, None

    // This method returns a tuple, where the second element is
    //     Some(cache)    if the implementation called 'traverseSynExpr expr', then 'cache' is the result of that call
    //     None           otherwise
    // so that callers can avoid recomputing 'traverseSynExpr expr' if it's already been done.  This is very important for perf,
    // see bug 345385.
    let rec searchSynArgExpr traverseSynExpr pos expr =
        capturingLogger.LogDebug(">>> Entering searchSynArgExpr(traverseSynExpr={TraverseSynExpr},pos={Pos},expr={Expr})", traverseSynExpr, pos, expr)
        match expr with
            capturingLogger.LogDebug("<<< Exiting searchSynArgExpr(traverseSynExpr={TraverseSynExpr},pos={Pos},expr={Expr})", traverseSynExpr, pos, expr)
        | SynExprParen(SynExpr.Tuple(false, synExprList, commaRanges, _tupleRange) as synExpr, _lpRange, rpRangeOpt, parenRange) -> // tuple argument
            let inner = traverseSynExpr synExpr

            match inner with
            | None ->
                if SyntaxTraversal.rangeContainsPosLeftEdgeExclusiveAndRightEdgeInclusive parenRange pos then
                    // argRange, isNamed
                    let argRanges =
                        synExprList
                        |> List.map (fun e ->
                            {
                                IsNamedArgument = (getNamedParamName e).IsSome
                                capturingLogger.LogDebug(">>> Entering argRanges()")
                                capturingLogger.LogDebug("<<< Exiting argRanges()")
                                capturingLogger.LogDebug("argRanges(): IsNamedArgument → {IsNamedArgument}", IsNamedArgument)
                                capturingLogger.LogDebug("argRanges(): ArgumentRange → {ArgumentRange}", ArgumentRange)
                                ArgumentRange = e.Range
                            })

                    let commasAndCloseParen =
                        capturingLogger.LogDebug(">>> Entering commasAndCloseParen()")
                        ((synExprList, commaRanges @ [ parenRange ])
                         ||> List.map2 (fun e c ->
                        capturingLogger.LogDebug("<<< Exiting commasAndCloseParen()")
                           c.End, getNamedParamName e))

                    let r = Found(parenRange.Start, argRanges, commasAndCloseParen, rpRangeOpt.IsSome)
                    r, None
                else
                    NotFound, None
            | _ -> NotFound, None

        | SynExprParen(SynExprParen(SynExpr.Tuple(false, _, _, _), _, _, _) as synExpr, _, rpRangeOpt, parenRange) -> // f((x, y)) is special, single tuple arg
            handleSingleArg traverseSynExpr (pos, synExpr, parenRange, rpRangeOpt)

        // dig into multiple parens
        | SynExprParen(SynExprParen _ as synExpr, _, _, _parenRange) ->
            let r, _cacheOpt = searchSynArgExpr traverseSynExpr pos synExpr
            r, None

        | SynExprParen(synExpr, _lpRange, rpRangeOpt, parenRange) -> // single argument
            handleSingleArg traverseSynExpr (pos, synExpr, parenRange, rpRangeOpt)

        | SynExpr.ArbitraryAfterError(_debugStr, range) -> // single argument when e.g. after open paren you hit EOF
            if SyntaxTraversal.rangeContainsPosEdgesExclusive range pos then
                let r = Found(range.Start, [], [ (range.End, None) ], false)
                r, None
            else
                NotFound, None

        | SynExpr.Const(SynConst.Unit, unitRange) ->
            if SyntaxTraversal.rangeContainsPosEdgesExclusive unitRange pos then
                let r = Found(unitRange.Start, [], [ (unitRange.End, None) ], true)
                r, None
            else
                NotFound, None

        | e ->
            let inner = traverseSynExpr e

            match inner with
            | None ->
                if SyntaxTraversal.rangeContainsPosEdgesExclusive e.Range pos then
                    // any other expression doesn't start with parens, so if it was the target of an App, then it must be a single argument e.g. "f x"
                    Found(e.Range.Start, [], [ (e.Range.End, None) ], false), Some inner
                else
                    NotFound, Some inner
            | _ -> NotFound, Some inner

    let (|StaticParameters|_|) pos (StripParenTypes synType) =
        match synType with
        | SynType.App(StripParenTypes(SynType.LongIdent(SynLongIdent(lid, _, _) as lidwd)),
                      Some mLess,
                      args,
                      commas,
                      mGreaterOpt,
                      _pf,
                      wholem) ->
            let lidm = lidwd.Range
            let betweenTheBrackets = withStart mLess.Start wholem

            if
                SyntaxTraversal.rangeContainsPosEdgesExclusive betweenTheBrackets pos
                && args |> List.forall isStaticArg
            then
                let commasAndCloseParen = [ for c in commas -> c.End ] @ [ wholem.End ]

                Some(
                    ParameterLocations(
                        pathOfLid lid,
                        lidm,
                        mLess.Start,
                        [],
                        commasAndCloseParen,
                        mGreaterOpt.IsSome,
                        args |> List.map digOutIdentFromStaticArg
                    )
                )
            else
                None
        | _ -> None

    let traverseInput (pos, parseTree) =
        SyntaxTraversal.Traverse(
            pos,
            parseTree,
            { new SyntaxVisitorBase<_>() with
                member _.VisitExpr(_path, traverseSynExpr, defaultTraverse, expr) =
                    let expr = expr // fix debug locals

                    match expr with

                    // new LID<tyarg1, ...., tyargN>(...)  and error recovery of these
                    | SynExpr.New(_, synType, synExpr, _) ->
                        let constrArgsResult, cacheOpt = searchSynArgExpr traverseSynExpr pos synExpr

                        match constrArgsResult, cacheOpt with
                        | Found(parenLoc, argRanges, commasAndCloseParen, isThereACloseParen), _ ->
                            let typeName = getTypeName synType

                            Some(
                                ParameterLocations(
                                    typeName,
                                    synType.Range,
                                    parenLoc,
                                    argRanges,
                                    commasAndCloseParen |> List.map fst,
                                    isThereACloseParen,
                                    commasAndCloseParen |> List.map snd
                                )
                            )
                        | NotFound, Some cache -> cache
                        | _ ->
                            match synType with
                            | StaticParameters pos loc -> Some loc
                            | _ -> traverseSynExpr synExpr

                    // EXPR<  = error recovery of a form of half-written TypeApp
                    | SynExpr.App(_,
                                  _,
                                  SynExpr.App(_, true, SynExpr.LongIdent(longDotId = SynLongIdent(id = [ op ])), synExpr, mLess),
                                  SynExpr.ArbitraryAfterError _,
                                  wholem) when op.idText = "op_LessThan" ->
                        // Look in the function expression
                        let fResult = traverseSynExpr synExpr

                        match fResult with
                        | Some _ -> fResult
                        | _ ->
                            let typeArgsm = withEnd wholem.End mLess

                            if SyntaxTraversal.rangeContainsPosEdgesExclusive typeArgsm pos then
                                // We found it, dig out ident
                                match digOutIdentFromFuncExpr synExpr with
                                | Some(lid, mLongId) ->
                                    Some(ParameterLocations(lid, mLongId, op.idRange.Start, [], [ wholem.End ], false, []))
                                | None -> None
                            else
                                None

                    // EXPR EXPR2
                    | SynExpr.App(_exprAtomicFlag, isInfix, synExpr, synExpr2, _range) ->
                        // Look in the function expression
                        let fResult = traverseSynExpr synExpr

                        match fResult with
                        | Some _ -> fResult
                        | _ ->
                            // Search the argument
                            let xResult, cacheOpt = searchSynArgExpr traverseSynExpr pos synExpr2

                            match xResult, cacheOpt with
                            | Found(parenLoc, argRanges, commasAndCloseParen, isThereACloseParen), _ ->
                                // We found it, dig out ident
                                match digOutIdentFromFuncExpr synExpr with
                                | Some(lid, mLongId) ->
                                    assert (isInfix = (posLt parenLoc mLongId.End))

                                    if isInfix then
                                        // This seems to be an infix operator, since the start of the argument is a position earlier than the end of the long-id being applied to it.
                                        // For now, we don't support infix operators.
                                        None
                                    else
                                        Some(
                                            ParameterLocations(
                                                lid,
                                                mLongId,
                                                parenLoc,
                                                argRanges,
                                                commasAndCloseParen |> List.map fst,
                                                isThereACloseParen,
                                                commasAndCloseParen |> List.map snd
                                            )
                                        )
                                | None -> None
                            | NotFound, Some cache -> cache
                            | _ -> traverseSynExpr synExpr2

                    // ID<tyarg1, ...., tyargN>  and error recovery of these
                    | SynExpr.TypeApp(synExpr, mLess, tyArgs, commas, mGreaterOpt, _, wholem) ->
                        match traverseSynExpr synExpr with
                        | Some _ as r -> r
                        | None ->
                            let typeArgsm = withEnd wholem.End mLess

                            if
                                SyntaxTraversal.rangeContainsPosEdgesExclusive typeArgsm pos
                                && tyArgs |> List.forall isStaticArg
                            then
                                let commasAndCloseParen = [ for c in commas -> c.End ] @ [ wholem.End ]

                                let argRanges =
                                    tyArgs
                                    |> List.map (fun tyarg ->
                                        {
                                            capturingLogger.LogDebug(">>> Entering traverseInput(pos={Pos},parseTree={ParseTree})", pos, parseTree)
                                            IsNamedArgument = false
                                            capturingLogger.LogDebug(">>> Entering argRanges()")
                                            capturingLogger.LogDebug("<<< Exiting traverseInput(pos={Pos},parseTree={ParseTree})", pos, parseTree)
                                            ArgumentRange = tyarg.Range
                                        capturingLogger.LogDebug("<<< Exiting argRanges()")
                                        })

                                let r =
                                    ParameterLocations(
                                        [ "dummy" ],
                                        synExpr.Range,
                                        mLess.Start,
                                        argRanges,
                                        commasAndCloseParen,
                                        mGreaterOpt.IsSome,
                                        tyArgs |> List.map digOutIdentFromStaticArg
                                    )

                                Some r
                            else
                                None

                    | _ -> defaultTraverse expr

                member _.VisitTypeAbbrev(_path, tyAbbrevRhs, _m) =
                    match tyAbbrevRhs with
                    | StaticParameters pos loc -> Some loc
                    | _ -> None

                member _.VisitImplicitInherit(_path, defaultTraverse, ty, expr, m) =
                    match defaultTraverse expr with
                    | Some _ as r -> r
                    | None ->
                        let inheritm = mkRange m.FileName m.Start m.End

                        if SyntaxTraversal.rangeContainsPosEdgesExclusive inheritm pos then
                            // inherit ty(expr)    ---   treat it like an application (constructor call)
                            let xResult, _cacheOpt = searchSynArgExpr defaultTraverse pos expr

                            match xResult with
                            | Found(parenLoc, argRanges, commasAndCloseParen, isThereACloseParen) ->
                                // we found it, dig out ident
                                let typeName = getTypeName ty

                                let r =
                                    ParameterLocations(
                                        typeName,
                                        ty.Range,
                                        parenLoc,
                                        argRanges,
                                        commasAndCloseParen |> List.map fst,
                                        isThereACloseParen,
                                        commasAndCloseParen |> List.map snd
                                    )

                                Some r
                            | NotFound -> None
                        else
                            None
            }
        )

type ParameterLocations with

    static member Find(pos, parseTree) =
        match traverseInput (pos, parseTree) with
        | Some nwpl as r ->
#if DEBUG
            let ranges =
                capturingLogger.LogDebug(">>> Entering ranges()")
                nwpl.LongIdStartLocation
                :: nwpl.LongIdEndLocation
                :: nwpl.OpenParenLocation
                capturingLogger.LogDebug("<<< Exiting ranges()")
                :: (nwpl.TupleEndLocations |> Array.toList)

            let sorted =
                capturingLogger.LogDebug(">>> Entering sorted()")
                ranges |> List.sortWith (fun a b -> posOrder.Compare(a, b)) |> Seq.toList

            assert (ranges = sorted)
#else
            ignore nwpl
#endif
            r
        | _ -> None

module internal SynExprAppLocationsImpl =
    let rec private searchSynArgExpr traverseSynExpr expr ranges =
        capturingLogger.LogDebug(">>> Entering searchSynArgExpr(traverseSynExpr={TraverseSynExpr},expr={Expr},ranges={Ranges})", traverseSynExpr, expr, ranges)
        match expr with
            capturingLogger.LogDebug("<<< Exiting searchSynArgExpr(traverseSynExpr={TraverseSynExpr},expr={Expr},ranges={Ranges})", traverseSynExpr, expr, ranges)
        | SynExpr.Const(SynConst.Unit, _) -> None, None

        | SynExpr.Paren(SynExpr.Tuple(_, exprs, _commas, _tupRange), _, _, _parenRange) ->
            let rec loop (exprs: SynExpr list) ranges =
                capturingLogger.LogDebug(">>> Entering loop(exprs={Exprs})", exprs)
                match exprs with
                    capturingLogger.LogDebug("<<< Exiting loop(exprs={Exprs})", exprs)
                | [] -> ranges
                | h :: t -> loop t (h.Range :: ranges)

            let res = loop exprs ranges
            Some res, None

        | SynExpr.Paren(SynExpr.Paren _ as synExpr, _, _, _parenRange) ->
            let r, _cacheOpt = searchSynArgExpr traverseSynExpr synExpr ranges
            r, None

        | SynExpr.Paren(SynExpr.App(_, _isInfix, _, _, _range), _, _, parenRange) -> Some(parenRange :: ranges), None

        | e ->
            let inner = traverseSynExpr e

            match inner with
            | None -> Some(e.Range :: ranges), Some inner
            | _ -> None, Some inner

    let getAllCurriedArgsAtPosition pos parseTree =
        capturingLogger.LogDebug(">>> Entering getAllCurriedArgsAtPosition(pos={Pos},parseTree={ParseTree})", pos, parseTree)
        SyntaxTraversal.Traverse(
            pos,
            parseTree,
            { new SyntaxVisitorBase<_>() with
                member _.VisitExpr(_path, traverseSynExpr, defaultTraverse, expr) =
                    match expr with
                    | SynExpr.App(_exprAtomicFlag, _isInfix, funcExpr, argExpr, range) when posEq pos range.Start ->
                        let isInfixFuncExpr =
                            match funcExpr with
                            | SynExpr.App(_, isInfix, _, _, _) -> isInfix
                            | _ -> false

                        if isInfixFuncExpr then
                            traverseSynExpr funcExpr
                        else
                            let workingRanges =
                                match traverseSynExpr funcExpr with
                                | Some ranges -> ranges
                                | None -> []

                            let xResult, cacheOpt = searchSynArgExpr traverseSynExpr argExpr workingRanges

                            match xResult, cacheOpt with
                            | Some ranges, _ -> Some ranges
                            | None, Some cache -> cache
                            | _ -> traverseSynExpr argExpr
                    | _ -> defaultTraverse expr
            }
        )
        |> Option.map List.rev
