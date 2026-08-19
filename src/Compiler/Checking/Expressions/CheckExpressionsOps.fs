// Copyright (c) Microsoft Corporation. All Rights Reserved. See License.txt in the project root for license information.

module internal FSharp.Compiler.CheckExpressionsOps

open Internal.Utilities.Collections
open Internal.Utilities.Library
open Internal.Utilities.Library.Extras
open FSharp.Compiler.CheckBasics
open FSharp.Compiler.ConstraintSolver
open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.Features
open FSharp.Compiler.NameResolution
open FSharp.Compiler.PatternMatchCompilation
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Range
open FSharp.Compiler.Syntax
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeBasics
open FSharp.Compiler.TypedTreeOps
open FSharp.Compiler.SyntaxTreeOps

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
let TryAllowFlexibleNullnessInControlFlow isFirst (g: TcGlobals.TcGlobals) ty =
    match isFirst, g.checkNullness, GetTyparTyIfSupportsNull g ty with
    | true, true, ValueSome tp ->
      capturingLogger.LogDebug("<<< Exiting TryAllowFlexibleNullnessInControlFlow(isFirst={IsFirst},g={G})", isFirst, g)
      tp.SetSupportsNullFlex(true)
    | _ -> ()

let CopyAndFixupTypars g m rigid tpsorig =
    capturingLogger.LogDebug(">>> Entering CopyAndFixupTypars(g={G},m={M},rigid={Rigid},tpsorig={Tpsorig})", g, m, rigid, tpsorig)
    FreshenAndFixupTypars g m rigid [] [] tpsorig

let FreshenPossibleForallTy g m rigid ty =
    capturingLogger.LogDebug(">>> Entering FreshenPossibleForallTy(g={G},m={M},rigid={Rigid},ty={Ty})", g, m, rigid, ty)
    let origTypars, tau = tryDestForallTy g ty

    capturingLogger.LogDebug("<<< Exiting FreshenPossibleForallTy(g={G},m={M},rigid={Rigid},ty={Ty})", g, m, rigid, ty)
    if isNil origTypars then
        [], [], [], tau
    else
        // tps may be have been equated to other tps in equi-recursive type inference and units-of-measure type inference. Normalize them here
        let origTypars = NormalizeDeclaredTyparsForEquiRecursiveInference g origTypars
        let tps, renaming, tinst = CopyAndFixupTypars g m rigid origTypars
        origTypars, tps, tinst, instType renaming tau

/// simplified version of TcVal used in calls to BuildMethodCall (typrelns.fs)
/// this function is used on typechecking step for making calls to provided methods and on optimization step (for the same purpose).
let LightweightTcValForUsingInBuildMethodCall g (vref: ValRef) vrefFlags (vrefTypeInst: TTypes) m =
    capturingLogger.LogDebug(">>> Entering LightweightTcValForUsingInBuildMethodCall(g={G},vref={Vref},vrefFlags={VrefFlags},vrefTypeInst={VrefTypeInst})", g, vref, vrefFlags, vrefTypeInst)
    let v = vref.Deref
    let vTy = vref.Type
    // byref-typed values get dereferenced
    capturingLogger.LogDebug("<<< Exiting LightweightTcValForUsingInBuildMethodCall(g={G},vref={Vref},vrefFlags={VrefFlags},vrefTypeInst={VrefTypeInst})", g, vref, vrefFlags, vrefTypeInst)
    if isByrefTy g vTy then
        mkAddrGet m vref, destByrefTy g vTy
    else
        match v.LiteralValue with
        | Some literalConst ->
            let _, _, _, tau = FreshenPossibleForallTy g m TyparRigidity.Flexible vTy
            Expr.Const(literalConst, m, tau), tau

        | None ->
            // Instantiate the value
            let tau =
                capturingLogger.LogDebug(">>> Entering tau()")
                // If we have got an explicit instantiation then use that
                let _, tps, tpTys, tau = FreshenPossibleForallTy g m TyparRigidity.Flexible vTy

                if tpTys.Length <> vrefTypeInst.Length then
                    capturingLogger.LogDebug("<<< Exiting tau()")
                    error (Error(FSComp.SR.tcTypeParameterArityMismatch (tps.Length, vrefTypeInst.Length), m))

                instType (mkTyparInst tps vrefTypeInst) tau

            let exprForVal = Expr.Val(vref, vrefFlags, m)
            let exprForVal = mkTyAppExpr m (exprForVal, vTy) vrefTypeInst
            exprForVal, tau

//-------------------------------------------------------------------------
// Helpers dealing with pattern match compilation
//-------------------------------------------------------------------------

let CompilePatternForMatch
    (cenv: TcFileState)
    (env: TcEnv)
    mExpr
    mMatch
    warnOnUnused
    actionOnFailure
    (inputVal, generalizedTypars, inputExprOpt)
    clauses
    inputTy
    resultTy
    =
    let g = cenv.g

    let dtree, targets =
        capturingLogger.LogDebug(">>> Entering dtree(targets={Targets})", targets)
        CompilePattern
        capturingLogger.LogDebug("<<< Exiting dtree(targets={Targets})", targets)
            g
            env.DisplayEnv
            cenv.amap
            (LightweightTcValForUsingInBuildMethodCall g)
            cenv.infoReader
            mExpr
            mMatch
            warnOnUnused
            actionOnFailure
            (inputVal, generalizedTypars, inputExprOpt)
            clauses
            inputTy
            resultTy

    mkAndSimplifyMatch DebugPointAtBinding.NoneAtInvisible mExpr mMatch resultTy dtree targets

/// Invoke pattern match compilation
let CompilePatternForMatchClauses (cenv: TcFileState) env mExpr mMatch warnOnUnused actionOnFailure inputExprOpt inputTy resultTy tclauses =
    capturingLogger.LogDebug(">>> Entering CompilePatternForMatchClauses(cenv={Cenv})", cenv)
    // Avoid creating a dummy in the common cases where we are about to bind a name for the expression
    // CLEANUP: avoid code duplication with code further below, i.e.all callers should call CompilePatternForMatch
    capturingLogger.LogDebug("<<< Exiting CompilePatternForMatchClauses(cenv={Cenv})", cenv)
    match tclauses with
    | [ MatchClause(TPat_as(pat1, PatternValBinding(asVal, GeneralizedType(generalizedTypars, _)), _), None, TTarget(vs, targetExpr, _), m2) ] ->
        let vs2 = ListSet.remove valEq asVal vs

        let expr =
            capturingLogger.LogDebug(">>> Entering expr()")
            CompilePatternForMatch
            capturingLogger.LogDebug("<<< Exiting expr()")
                cenv
                env
                mExpr
                mMatch
                warnOnUnused
                actionOnFailure
                (asVal, generalizedTypars, None)
                [ MatchClause(pat1, None, TTarget(vs2, targetExpr, None), m2) ]
                inputTy
                resultTy

        asVal, expr
    | _ ->
        let matchValueTmp, _ = mkCompGenLocal mExpr "matchValue" inputTy

        let expr =
            CompilePatternForMatch
                cenv
                env
                mExpr
                mMatch
                warnOnUnused
                actionOnFailure
                (matchValueTmp, [], inputExprOpt)
                tclauses
                inputTy
                resultTy

        matchValueTmp, expr

/// Constrain two types to be equal within this type checking context
let inline UnifyTypes (cenv: TcFileState) (env: TcEnv) m expectedTy actualTy =
    capturingLogger.LogDebug(">>> Entering inline(UnifyTypes={UnifyTypes},cenv={Cenv},env={Env})", UnifyTypes, cenv, env)

    capturingLogger.LogDebug("<<< Exiting inline(UnifyTypes={UnifyTypes},cenv={Cenv},env={Env})", UnifyTypes, cenv, env)
    AddCxTypeEqualsType
        env.eContextInfo
        env.DisplayEnv
        cenv.css
        m
        (tryNormalizeMeasureInType cenv.g expectedTy)
        (tryNormalizeMeasureInType cenv.g actualTy)

// Converts 'a..b' to a call to the '(..)' operator in FSharp.Core
// Converts 'a..b..c' to a call to the '(.. ..)' operator in FSharp.Core
//
// NOTE: we could eliminate these more efficiently in LowerComputedCollections.fs, since
//    [| 1..4 |]
// becomes [| for i in (..) 1 4 do yield i |]
// instead of generating the array directly from the ranges
let RewriteRangeExpr synExpr =
    capturingLogger.LogDebug(">>> Entering RewriteRangeExpr(synExpr={SynExpr})", synExpr)
    match synExpr with
    // a..b..c (parsed as (a..b)..c )
    | SynExpr.IndexRange(Some(SynExpr.IndexRange(Some synExpr1, _, Some synStepExpr, _, _, _)), _, Some synExpr2, _m1, _m2, mWhole) ->
        let mWhole = mWhole.MakeSynthetic()
        capturingLogger.LogDebug("RewriteRangeExpr(synExpr={SynExpr}): mWhole → {MWhole}", synExpr, mWhole)
        capturingLogger.LogDebug("<<< Exiting RewriteRangeExpr(synExpr={SynExpr})", synExpr)
        Some(mkSynTrifix mWhole ".. .." synExpr1 synStepExpr synExpr2)
    // a..b
    | SynExpr.IndexRange(Some synExpr1, mOperator, Some synExpr2, _m1, _m2, mWhole) ->
        let otherExpr =
            capturingLogger.LogDebug(">>> Entering otherExpr()")
            let mWhole = mWhole.MakeSynthetic()

            capturingLogger.LogDebug("<<< Exiting otherExpr()")
            capturingLogger.LogDebug("otherExpr(): mWhole → {MWhole}", mWhole)
            match mkSynInfix mOperator synExpr1 ".." synExpr2 with
            | SynExpr.App(a, b, c, d, _) -> SynExpr.App(a, b, c, d, mWhole)
            | _ -> failwith "impossible"

        Some otherExpr
    | _ -> None

/// Check if a computation or sequence expression is syntactically free of 'yield' (though not yield!)
let YieldFree (_cenv: TcFileState) expr =
    let rec YieldFree expr =
        capturingLogger.LogDebug(">>> Entering YieldFree(expr={Expr})", expr)
        match expr with
        | SynExpr.Sequential(expr1 = expr1; expr2 = expr2) ->
          capturingLogger.LogDebug("<<< Exiting YieldFree(expr={Expr})", expr)
          YieldFree expr1 && YieldFree expr2

        | SynExpr.IfThenElse(thenExpr = thenExpr; elseExpr = elseExprOpt) -> YieldFree thenExpr && Option.forall YieldFree elseExprOpt

        | SynExpr.TryWith(tryExpr = body; withCases = clauses) ->
            YieldFree body
            && clauses |> List.forall (fun (SynMatchClause(resultExpr = res)) -> YieldFree res)

        | SynExpr.Match(clauses = clauses)
        | SynExpr.MatchBang(clauses = clauses) -> clauses |> List.forall (fun (SynMatchClause(resultExpr = res)) -> YieldFree res)

        | SynExpr.For(doBody = body)
        | SynExpr.TryFinally(tryExpr = body)
        | SynExpr.LetOrUse({ Body = body })
        | SynExpr.While(doExpr = body)
        | SynExpr.WhileBang(doExpr = body)
        | SynExpr.ForEach(bodyExpr = body) -> YieldFree body
        | SynExpr.YieldOrReturn(flags = (true, _)) -> false

        | _ -> true

    YieldFree expr

let inline IsSimpleSemicolonSequenceElement expr cenv acceptDeprecated =
    capturingLogger.LogDebug(">>> Entering inline(IsSimpleSemicolonSequenceElement={IsSimpleSemicolonSequenceElement},expr={Expr},cenv={Cenv},acceptDeprecated={AcceptDeprecated})", IsSimpleSemicolonSequenceElement, expr, cenv, acceptDeprecated)
    match expr with
        capturingLogger.LogDebug("<<< Exiting inline(IsSimpleSemicolonSequenceElement={IsSimpleSemicolonSequenceElement},expr={Expr},cenv={Cenv},acceptDeprecated={AcceptDeprecated})", IsSimpleSemicolonSequenceElement, expr, cenv, acceptDeprecated)
    | SynExpr.IfThenElse _ when acceptDeprecated && YieldFree cenv expr -> true
    | SynExpr.IfThenElse _
    | SynExpr.TryWith _
    | SynExpr.Match _
    | SynExpr.For _
    | SynExpr.ForEach _
    | SynExpr.TryFinally _
    | SynExpr.YieldOrReturnFrom _
    | SynExpr.YieldOrReturn _
    | SynExpr.LetOrUse _
    | SynExpr.Do _
    | SynExpr.MatchBang _
    | SynExpr.While _
    | SynExpr.WhileBang _ ->
      capturingLogger.LogDebug(">>> Entering inline(mkSeqExprMatchClauses={MkSeqExprMatchClauses})", mkSeqExprMatchClauses)
      false
    | _ -> true

[<TailCall>]
let rec TryGetSimpleSemicolonSequenceOfComprehension expr acc cenv acceptDeprecated =
    capturingLogger.LogDebug(">>> Entering TryGetSimpleSemicolonSequenceOfComprehension(expr={Expr},acc={Acc},cenv={Cenv},acceptDeprecated={AcceptDeprecated})", expr, acc, cenv, acceptDeprecated)
    match expr with
        capturingLogger.LogDebug("<<< Exiting TryGetSimpleSemicolonSequenceOfComprehension(expr={Expr},acc={Acc},cenv={Cenv},acceptDeprecated={AcceptDeprecated})", expr, acc, cenv, acceptDeprecated)
    | SynExpr.Sequential(isTrueSeq = true; expr1 = e1; expr2 = e2) ->
        if IsSimpleSemicolonSequenceElement e1 cenv acceptDeprecated then
            TryGetSimpleSemicolonSequenceOfComprehension e2 (e1 :: acc) cenv acceptDeprecated
        else
            ValueNone
    | _ ->
        if IsSimpleSemicolonSequenceElement expr cenv acceptDeprecated then
            ValueSome(List.rev (expr :: acc))
        else
            ValueNone

/// Determine if a syntactic expression inside 'seq { ... }' or '[...]' counts as a "simple sequence
/// of semicolon separated values". For example [1;2;3].
/// 'acceptDeprecated' is true for the '[ ... ]' case, where we allow the syntax '[ if g then t else e ]' but ask it to be parenthesized
[<return: Struct>]
let (|SimpleSemicolonSequence|_|) cenv acceptDeprecated cexpr =
    TryGetSimpleSemicolonSequenceOfComprehension cexpr [] cenv acceptDeprecated

let elimFastIntegerForLoop (spFor, spTo, id, start: SynExpr, dir, finish: SynExpr, innerExpr, m: range) =
    capturingLogger.LogDebug(">>> Entering elimFastIntegerForLoop(spFor={SpFor},spTo={SpTo},id={Id},start={Start},dir={Dir},finish={Finish},innerExpr={InnerExpr},m={M})", spFor, spTo, id, start, dir, finish, innerExpr, m)
    let mOp = (unionRanges start.Range finish.Range).MakeSynthetic()
    capturingLogger.LogDebug("<<< Exiting elimFastIntegerForLoop(spFor={SpFor},spTo={SpTo},id={Id},start={Start},dir={Dir},finish={Finish},innerExpr={InnerExpr},m={M})", spFor, spTo, id, start, dir, finish, innerExpr, m)
    capturingLogger.LogDebug("elimFastIntegerForLoop(spFor={SpFor},spTo={SpTo},id={Id},start={Start},dir={Dir},finish={Finish},innerExpr={InnerExpr},m={M}): mOp → {MOp}", spFor, spTo, id, start, dir, finish, innerExpr, m, mOp)

    let pseudoEnumExpr =
        capturingLogger.LogDebug(">>> Entering pseudoEnumExpr()")
        if dir then
            capturingLogger.LogDebug("<<< Exiting pseudoEnumExpr()")
            mkSynInfix mOp start ".." finish
        else
            mkSynTrifix mOp ".. .." start (SynExpr.Const(SynConst.Int32 -1, mOp)) finish

    SynExpr.ForEach(spFor, spTo, SeqExprOnly false, true, mkSynPatVar None id, pseudoEnumExpr, innerExpr, m)

let mkSeqEmpty (cenv: TcFileState) env m genTy =
    capturingLogger.LogDebug(">>> Entering mkSeqEmpty(cenv={Cenv})", cenv)
    // We must discover the 'zero' of the monadic algebra being generated in order to compile failing matches.
    let g = cenv.g
    let genResultTy = NewInferenceType g
    UnifyTypes cenv env m genTy (mkSeqTy g genResultTy)
    capturingLogger.LogDebug("<<< Exiting mkSeqEmpty(cenv={Cenv})", cenv)
    mkCallSeqEmpty g m genResultTy

let mkSeqUsing (cenv: TcFileState) (env: TcEnv) m resourceTy genTy resourceExpr lam =
    capturingLogger.LogDebug(">>> Entering mkSeqUsing(cenv={Cenv})", cenv)
    let g = cenv.g
    AddCxTypeMustSubsumeType ContextInfo.NoContext env.DisplayEnv cenv.css m NoTrace g.system_IDisposableNull_ty resourceTy
    let genResultTy = NewInferenceType g
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)
    capturingLogger.LogDebug("<<< Exiting mkSeqUsing(cenv={Cenv})", cenv)
    mkCallSeqUsing cenv.g m resourceTy genResultTy resourceExpr lam

let mkSeqAppend (cenv: TcFileState) env m genTy e1 e2 =
    capturingLogger.LogDebug(">>> Entering mkSeqAppend(cenv={Cenv})", cenv)
    let g = cenv.g
    let genResultTy = NewInferenceType g
    capturingLogger.LogDebug("<<< Exiting mkSeqAppend(cenv={Cenv})", cenv)
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)

    let e1 =
        capturingLogger.LogDebug(">>> Entering e1()")
        mkCoerceIfNeeded cenv.g (mkSeqTy cenv.g genResultTy) (tyOfExpr cenv.g e1) e1

    let e2 =
        capturingLogger.LogDebug(">>> Entering e2()")
        mkCoerceIfNeeded cenv.g (mkSeqTy cenv.g genResultTy) (tyOfExpr cenv.g e2) e2

    mkCallSeqAppend cenv.g m genResultTy e1 e2

let mkSeqDelay (cenv: TcFileState) env m genTy lam =
    capturingLogger.LogDebug(">>> Entering mkSeqDelay(cenv={Cenv})", cenv)
    let g = cenv.g
    let genResultTy = NewInferenceType g
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)
    capturingLogger.LogDebug("<<< Exiting mkSeqDelay(cenv={Cenv})", cenv)
    mkCallSeqDelay cenv.g m genResultTy (mkUnitDelayLambda cenv.g m lam)

let mkSeqCollect (cenv: TcFileState) env m enumElemTy genTy lam enumExpr =
    capturingLogger.LogDebug(">>> Entering mkSeqCollect(cenv={Cenv})", cenv)
    let g = cenv.g
    let genResultTy = NewInferenceType g
    capturingLogger.LogDebug("<<< Exiting mkSeqCollect(cenv={Cenv})", cenv)
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)

    let enumExpr =
        capturingLogger.LogDebug(">>> Entering enumExpr()")
        mkCoerceIfNeeded cenv.g (mkSeqTy cenv.g enumElemTy) (tyOfExpr cenv.g enumExpr) enumExpr

    mkCallSeqCollect cenv.g m enumElemTy genResultTy lam enumExpr

let mkSeqFromFunctions (cenv: TcFileState) env m genTy e1 e2 =
    capturingLogger.LogDebug(">>> Entering mkSeqFromFunctions(cenv={Cenv})", cenv)
    let g = cenv.g
    let genResultTy = NewInferenceType g
    capturingLogger.LogDebug("<<< Exiting mkSeqFromFunctions(cenv={Cenv})", cenv)
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)

    let e2 =
        mkCoerceIfNeeded cenv.g (mkSeqTy cenv.g genResultTy) (tyOfExpr cenv.g e2) e2

    mkCallSeqGenerated cenv.g m genResultTy e1 e2

let mkSeqFinally (cenv: TcFileState) env m genTy e1 e2 =
    capturingLogger.LogDebug(">>> Entering mkSeqFinally(cenv={Cenv})", cenv)
    let g = cenv.g
    let genResultTy = NewInferenceType g
    capturingLogger.LogDebug("<<< Exiting mkSeqFinally(cenv={Cenv})", cenv)
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)

    let e1 =
        mkCoerceIfNeeded cenv.g (mkSeqTy cenv.g genResultTy) (tyOfExpr cenv.g e1) e1

    mkCallSeqFinally cenv.g m genResultTy e1 e2

let mkSeqTryWith (cenv: TcFileState) env m genTy origSeq exnFilter exnHandler =
    capturingLogger.LogDebug(">>> Entering mkSeqTryWith(cenv={Cenv})", cenv)
    let g = cenv.g
    let genResultTy = NewInferenceType g
    capturingLogger.LogDebug("<<< Exiting mkSeqTryWith(cenv={Cenv})", cenv)
    UnifyTypes cenv env m genTy (mkSeqTy cenv.g genResultTy)

    let origSeq =
        capturingLogger.LogDebug(">>> Entering origSeq()")
        mkCoerceIfNeeded cenv.g (mkSeqTy cenv.g genResultTy) (tyOfExpr cenv.g origSeq) origSeq

    mkCallSeqTryWith cenv.g m genResultTy origSeq exnFilter exnHandler

let inline mkSeqExprMatchClauses (pat, vspecs) innerExpr =
    capturingLogger.LogDebug(">>> Entering inline(mkOptionalParamTyBasedOnAttribute={MkOptionalParamTyBasedOnAttribute},g={G})", mkOptionalParamTyBasedOnAttribute, g)
    capturingLogger.LogDebug("<<< Exiting inline(mkOptionalParamTyBasedOnAttribute={MkOptionalParamTyBasedOnAttribute},g={G})", mkOptionalParamTyBasedOnAttribute, g)
    [ MatchClause(pat, None, TTarget(vspecs, innerExpr, None), pat.Range) ]

let compileSeqExprMatchClauses (cenv: TcFileState) env inputExprMark (pat: Pattern, vspecs) innerExpr inputExprOpt bindPatTy genInnerTy =
    capturingLogger.LogDebug(">>> Entering compileSeqExprMatchClauses(cenv={Cenv},vspecs={Vspecs})", cenv, vspecs)
    let patMark = pat.Range
    let tclauses = mkSeqExprMatchClauses (pat, vspecs) innerExpr
    capturingLogger.LogDebug("compileSeqExprMatchClauses(cenv={Cenv},vspecs={Vspecs}): tclauses → {Tclauses}", cenv, vspecs, tclauses)

    capturingLogger.LogDebug("<<< Exiting compileSeqExprMatchClauses(cenv={Cenv},vspecs={Vspecs})", cenv, vspecs)
    CompilePatternForMatchClauses
        cenv
        env
        inputExprMark
        patMark
        false
        ThrowIncompleteMatchException
        inputExprOpt
        bindPatTy
        genInnerTy
        tclauses

let inline mkOptionalParamTyBasedOnAttribute (g: TcGlobals.TcGlobals) tyarg attribs =
    if
        g.langVersion.SupportsFeature(LanguageFeature.SupportValueOptionsAsOptionalParameters)
        && findSynAttribute "StructAttribute" attribs
    then
        mkValueOptionTy g tyarg
    else
        mkOptionTy g tyarg

//-------------------------------------------------------------------------
// Struct byref capture fix for object expressions
//-------------------------------------------------------------------------

/// When a struct instance method creates an object expression that captures constructor
/// parameters, those captures go through 'this' which is a byref. This would create
/// illegal byref fields in the closure class. This function detects such captures and
/// extracts them to local bindings before the object expression.
///
/// Returns: (shouldTransform, structCaptures, methodParamStamps)
let AnalyzeObjExprStructCaptures
    (enclosingStructTyconRefOpt: TyconRef option)
    (ctorCall: Expr)
    (overrides: ObjExprMethod list)
    (extraImpls: (TType * ObjExprMethod list) list)
    : bool * Val list * Set<Stamp> =

    // Collect free variables from an expression
    let collectFreeVars expr =
        capturingLogger.LogDebug(">>> Entering collectFreeVars(expr={Expr})", expr)
        (freeInExpr CollectLocals expr).FreeLocals |> Zset.elements

    // Collect all method parameters (bound variables) from object expression methods
    // These should NOT be treated as struct instance captures
    let methodParams =
        capturingLogger.LogDebug(">>> Entering methodParams()")
        [
            for TObjExprMethod(_, _, _, paramGroups, _, _) in overrides do
                for paramGroup in paramGroups do
                    for v in paramGroup do
                        yield v
            for (_, methods) in extraImpls do
                for TObjExprMethod(_, _, _, paramGroups, _, _) in methods do
                    for paramGroup in paramGroups do
                        for v in paramGroup do
                            yield v
        ]
        |> List.map (fun v ->
          capturingLogger.LogDebug("<<< Exiting methodParams()")
          v.Stamp)
        |> Set.ofList

    let allFreeVars =
        capturingLogger.LogDebug(">>> Entering allFreeVars()")
        [
            yield! collectFreeVars ctorCall
            for TObjExprMethod(_, _, _, _, body, _) in overrides do
                yield! collectFreeVars body
            for (_, methods) in extraImpls do
                for TObjExprMethod(_, _, _, _, body, _) in methods do
                    yield! collectFreeVars body
        ]
        capturingLogger.LogDebug("<<< Exiting allFreeVars()")
        |> List.distinctBy (fun v -> v.Stamp)

    // Filter to struct instance captures:
    // - We're in a struct context (enclosingStructTyconRefOpt is Some)
    // - The value is NOT a method parameter of the object expression
    // - The value is NOT a module binding
    // - The value is NOT a member or module binding (excludes property getters, etc.)
    // - The value is NOT a constructor
    let structCaptures =
        capturingLogger.LogDebug(">>> Entering structCaptures()")
        match enclosingStructTyconRefOpt with
            capturingLogger.LogDebug("<<< Exiting structCaptures()")
        | None -> []
        | Some _ ->
            allFreeVars
            |> List.filter (fun v ->
                not v.IsModuleBinding
                && not v.IsMemberOrModuleBinding
                && not (Set.contains v.Stamp methodParams)
                && v.LogicalName <> ".ctor")

    let shouldTransform = not (List.isEmpty structCaptures)
    (shouldTransform, structCaptures, methodParams)

/// Transform an object expression to avoid byref captures from struct instance state.
/// Creates local bindings for captured values and remaps references in the object expression.
let TransformObjExprForStructByrefCaptures
    (g: TcGlobals.TcGlobals)
    (mWholeExpr: Text.range)
    (structCaptures: Val list)
    (objtyR: TType)
    (baseValOpt: Val option)
    (ctorCall: Expr)
    (overrides: ObjExprMethod list)
    (extraImpls: (TType * ObjExprMethod list) list)
    (realObjTy: TType)
    : Expr =

    // Create local bindings for each captured value to avoid byref captures
    let localBindings =
        capturingLogger.LogDebug(">>> Entering localBindings()")
        structCaptures
        |> List.map (fun v ->
            let local, _localExpr =
                mkCompGenLocal mWholeExpr (v.LogicalName + "$captured") v.Type

            let readExpr = exprForVal mWholeExpr v
            (v, local, readExpr))

    // Build remap: original val -> local val
    let remap =
        localBindings
        |> List.fold
            (fun (r: Remap) (orig, local, _) ->
                { r with
                    capturingLogger.LogDebug(">>> Entering remap()")
                    capturingLogger.LogDebug("remap(): valRemap → {ValRemap}", valRemap)
                    capturingLogger.LogDebug("<<< Exiting remap()")
                    valRemap = r.valRemap.Add orig (mkLocalValRef local)
                })
            Remap.Empty

    // Helper to remap an object expression method
    let remapMethod (TObjExprMethod(slotSig, attrs, mtps, paramGroups, body, range)) =
        capturingLogger.LogDebug(">>> Entering remapMethod(attrs={Attrs},mtps={Mtps},paramGroups={ParamGroups},body={Body})", attrs, mtps, paramGroups, body)
        TObjExprMethod(slotSig, attrs, mtps, paramGroups, remapExpr g CloneAll remap body, range)

    // Remap all parts of the object expression
    let ctorCall' = remapExpr g CloneAll remap ctorCall
    let overrides' = overrides |> List.map remapMethod

    let extraImpls' =
        capturingLogger.LogDebug(">>> Entering extraImpls()")
        extraImpls |> List.map (fun (ty, ms) -> (ty, ms |> List.map remapMethod))

    // Build the object expression with remapped references
    let objExpr =
        capturingLogger.LogDebug(">>> Entering objExpr()")
        mkObjExpr (objtyR, baseValOpt, ctorCall', overrides', extraImpls', mWholeExpr)

    let objExpr = mkCoerceIfNeeded g realObjTy objtyR objExpr

    // Wrap with let bindings: let x$captured = x in ...
    localBindings
    |> List.foldBack (fun (_, local, valueExpr) body -> mkLet DebugPointAtBinding.NoneAtInvisible mWholeExpr local valueExpr body)
    <| objExpr
