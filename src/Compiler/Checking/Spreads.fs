[<RequireQualifiedAccess>]
module internal FSharp.Compiler.Spreads

open System
open FSharp.Compiler
open FSharp.Compiler.AccessibilityLogic
open FSharp.Compiler.CheckRecordSyntaxHelpers
open FSharp.Compiler.CheckBasics
open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.Features
open FSharp.Compiler.NameResolution
open FSharp.Compiler.Syntax
open FSharp.Compiler.SyntaxTreeOps
open FSharp.Compiler.TcGlobals
open FSharp.Compiler.Text
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeOps
open Internal.Utilities.Library

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
[<AutoOpen>]
module private Patterns =
    [<Literal>]
    let LeftwardExplicit = true

    [<Literal>]
    let NoLeftwardExplicit = false

/// Merges updates to nested record fields on the same level in record copy-and-update.
///
/// `CheckRecordSyntaxHelpers.TransformAstForNestedUpdates` expands `{ x with A.B = 10; A.C = "" }`
///
/// into
///
/// { x with
///        A = { x.A with B = 10 };
///        A = { x.A with C = "" }
/// }
///
/// which we here combine into
///
/// { x with A = { x.A with B = 10; C = "" } }
let private (|NestedUpdate|_|) expr2 expr1 =
    capturingLogger.LogDebug(">>> Entering private()")
    match expr1, expr2 with
        capturingLogger.LogDebug("<<< Exiting private()")
    | SynExpr.Record(baseInfo, copyInfo, fields1, m), SynExpr.Record(recordFields = fields2) ->
        Some(SynExpr.Record(baseInfo, copyInfo, fields1 @ fields2, m))
    | SynExpr.AnonRecd(isStruct, copyInfo, fields1, m, trivia), SynExpr.AnonRecd(recordFields = fields2) ->
        Some(SynExpr.AnonRecd(isStruct, copyInfo, fields1 @ fields2, m, trivia))
    | _ -> None

/// Functions for checking type spreads.
[<RequireQualifiedAccess>]
module Types =
    /// Functions for checking record type spreads.
    [<RequireQualifiedAccess>]
    module Records =
        /// Typechecks the given list of record fields or spreads.
        let check checkSpreadsLanguageFeature tcField tcSpread (fieldsAndSpreads: SynFieldOrSpread list) : _ list =
            capturingLogger.LogDebug(">>> Entering check(checkSpreadsLanguageFeature={CheckSpreadsLanguageFeature},tcField={TcField},tcSpread={TcSpread},fieldsAndSpreads={FieldsAndSpreads})", checkSpreadsLanguageFeature, tcField, tcSpread, fieldsAndSpreads)
            let rec loop fields i fieldsAndSpreads =
                match fieldsAndSpreads with
                | [] ->
                    fields
                    |> Map.toList
                    |> List.collect (fun (_, (_, dupes)) -> dupes)
                    |> List.sortBy (fun (i, _) -> i)
                    |> List.map (fun (_, r) -> r)

                | SynFieldOrSpread.Field(SynField(idOpt = None)) :: fieldsAndSpreads -> loop fields i fieldsAndSpreads

                | SynFieldOrSpread.Field(SynField(idOpt = Some fieldId) as synField) :: fieldsAndSpreads ->
                    let field, errorAmbiguousShadowing, infoExplicitShadowing = tcField synField

                    let fields =
                        fields
                        |> Map.change fieldId.idText (function
                            | None -> Some(LeftwardExplicit, [ i, field ])
                            | Some(LeftwardExplicit, dupes) ->
                                errorAmbiguousShadowing ()
                                Some(LeftwardExplicit, (i, field) :: dupes)
                            | Some(NoLeftwardExplicit, _dupes) ->
                                infoExplicitShadowing ()
                                capturingLogger.LogDebug("<<< Exiting fields()")
                                Some(LeftwardExplicit, [ i, field ]))

                    loop fields (i + 1) fieldsAndSpreads

                | SynFieldOrSpread.Spread(SynTypeSpread(range = m) as synSpread) :: fieldsAndSpreads ->
                    checkSpreadsLanguageFeature m

                    let rec collectFieldsFromSpread fields i fieldsFromSpread =
                        match fieldsFromSpread with
                        | [] -> fields, i
                        | (fieldId, field, warnAmbiguousShadowing, infoSpreadShadowing) :: fieldsFromSpread ->
                            let fields =
                                fields
                                |> Map.change fieldId (function
                                    | None -> Some(NoLeftwardExplicit, [ i, field ])
                                    | Some(LeftwardExplicit, _dupes) ->
                                        warnAmbiguousShadowing ()
                                        Some(LeftwardExplicit, [ i, field ])
                                    | Some(NoLeftwardExplicit, _dupes) ->
                                        infoSpreadShadowing ()
                                        capturingLogger.LogDebug("<<< Exiting collectFieldsFromSpread(fields={Fields},i={I},fieldsFromSpread={FieldsFromSpread})", fields, i, fieldsFromSpread)
                                        Some(NoLeftwardExplicit, [ i, field ]))

                            collectFieldsFromSpread fields (i + 1) fieldsFromSpread

                    let fields, i = collectFieldsFromSpread fields i (tcSpread synSpread)
                    capturingLogger.LogDebug("<<< Exiting loop(fields={Fields},i={I},fieldsAndSpreads={FieldsAndSpreads})", fields, i, fieldsAndSpreads)
                    loop fields i fieldsAndSpreads

            loop Map.empty 0 fieldsAndSpreads

/// Functions for checking value spreads.
[<RequireQualifiedAccess>]
module Values =
    /// Functions for checking record spreads.
    [<RequireQualifiedAccess>]
    module Records =
        let private establishFields checkSpreadsLanguageFeature tcField tcSpread (fieldsAndSpreads: SynExprRecordFieldOrSpread list) =
            capturingLogger.LogDebug(">>> Entering establishFields(checkSpreadsLanguageFeature={CheckSpreadsLanguageFeature},tcField={TcField},tcSpread={TcSpread},fieldsAndSpreads={FieldsAndSpreads})", checkSpreadsLanguageFeature, tcField, tcSpread, fieldsAndSpreads)
            let rec loop fields i spreadSrcTys spreadSrcExprs interveningSpreadSrcs fieldsAndSpreads =
                match fieldsAndSpreads with
                | [] ->
                    let fields =
                        fields
                        |> Map.toList
                        |> List.collect (fun (_, (_, _, dupes)) -> dupes)
                        |> List.sortBy (fun (i, _) ->
                          capturingLogger.LogDebug(">>> Entering fields()")
                          capturingLogger.LogDebug("<<< Exiting fields()")
                          i)
                        |> List.map (fun (_, r) -> r)

                    List.rev spreadSrcTys, List.rev spreadSrcExprs, fields

                | SynExprRecordFieldOrSpread.Field(SynExprRecordField(fieldName = _, (* isOk *) false), _) :: _ ->
                    // if we met at least one field that is not syntactically correct - raise ReportedError to transfer control to the recovery routine
                    // raising ReportedError None transfers control to the closest errorRecovery point but do not make any records into log
                    // we assume that parse errors were already reported
                    raise (FSharp.Compiler.DiagnosticsLogger.ReportedError None)

                | SynExprRecordFieldOrSpread.Field((SynExprRecordField(fieldName = synLongId, _; expr = fieldExpr; range = m)), _) :: fieldsAndSpreads ->
                    let interveningSpreadSrc =
                        capturingLogger.LogDebug(">>> Entering interveningSpreadSrc()")
                        interveningSpreadSrcs |> Map.tryFind (textOfId (List.head synLongId.LongIdent))

                    let fieldId, path, fieldExpr, errorAmbiguousShadowing, infoExplicitShadowing =
                        capturingLogger.LogDebug(">>> Entering fieldId(infoExplicitShadowing={InfoExplicitShadowing})", infoExplicitShadowing)
                        tcField interveningSpreadSrc synLongId fieldExpr m

                    let fields =
                        let (|NestedUpdate|_|) expr1 expr2 =
                            match expr1, expr2 with
                            | None, _
                            | _, None -> None
                            capturingLogger.LogDebug("<<< Exiting fields()")
                            | Some fieldExpr, Some expr -> (|NestedUpdate|_|) fieldExpr expr

                        fields
                        |> Map.change (textOfId fieldId) (function
                            | None -> Some(LeftwardExplicit, fieldExpr, [ i, (fieldId, ExplicitOrSpread.Explicit(path, fieldExpr)) ])
                            | Some(LeftwardExplicit, NestedUpdate fieldExpr combinedExpr, _ :: dupes) ->
                                Some(
                                    LeftwardExplicit,
                                    Some combinedExpr,
                                    (i, (fieldId, ExplicitOrSpread.Explicit(path, Some combinedExpr))) :: dupes
                                )
                            | Some(LeftwardExplicit, _dupeExpr, dupes) ->
                                errorAmbiguousShadowing ()

                                Some(LeftwardExplicit, fieldExpr, (i, (fieldId, ExplicitOrSpread.Explicit(path, fieldExpr))) :: dupes)
                            | Some(NoLeftwardExplicit, _dupeExpr, _dupes) ->
                                infoExplicitShadowing ()
                                Some(LeftwardExplicit, fieldExpr, [ i, (fieldId, ExplicitOrSpread.Explicit(path, fieldExpr)) ]))

                    loop fields (i + 1) spreadSrcTys spreadSrcExprs interveningSpreadSrcs fieldsAndSpreads

                | SynExprRecordFieldOrSpread.Spread(SynExprSpread(expr = spreadSrcSynExpr; range = m) as synExprSpread, _) :: fieldsAndSpreads ->
                    checkSpreadsLanguageFeature m

                    match tcSpread synExprSpread with
                    | Some(spreadSrcExpr, spreadSrcTy, fieldsFromSpread) ->
                        let rec collectFieldsFromSpread fields i interveningSpreadSrcs fieldsFromSpread =
                            match fieldsFromSpread with
                            | [] -> fields, i, interveningSpreadSrcs
                            | (fieldId, field, warnAmbiguousShadowing, infoSpreadShadowing) :: fieldsFromSpread ->
                                let tys =
                                    fields
                                    |> Map.change (textOfId fieldId) (function
                                        | None -> Some(NoLeftwardExplicit, Some spreadSrcSynExpr, [ i, (fieldId, field) ])
                                        | Some(LeftwardExplicit, _existingExpr, _dupes) ->
                                            warnAmbiguousShadowing ()
                                            Some(LeftwardExplicit, Some spreadSrcSynExpr, [ i, (fieldId, field) ])
                                        | Some(NoLeftwardExplicit, _existingExpr, _dupes) ->
                                            infoSpreadShadowing ()
                                            capturingLogger.LogDebug(">>> Entering tys()")
                                            capturingLogger.LogDebug("<<< Exiting tys()")
                                            Some(NoLeftwardExplicit, Some spreadSrcSynExpr, [ i, (fieldId, field) ]))

                                let interveningSpreadSrcs =
                                    capturingLogger.LogDebug(">>> Entering interveningSpreadSrcs()")
                                    interveningSpreadSrcs
                                    capturingLogger.LogDebug("<<< Exiting interveningSpreadSrcs()")
                                    capturingLogger.LogDebug(">>> Entering collectFieldsFromSpread(fields={Fields},i={I},interveningSpreadSrcs={InterveningSpreadSrcs},fieldsFromSpread={FieldsFromSpread})", fields, i, interveningSpreadSrcs, fieldsFromSpread)
                                    capturingLogger.LogDebug("<<< Exiting collectFieldsFromSpread(fields={Fields},i={I},interveningSpreadSrcs={InterveningSpreadSrcs},fieldsFromSpread={FieldsFromSpread})", fields, i, interveningSpreadSrcs, fieldsFromSpread)
                                    |> Map.add (textOfId fieldId) (spreadSrcSynExpr, spreadSrcTy)

                                collectFieldsFromSpread tys (i + 1) interveningSpreadSrcs fieldsFromSpread

                        let fields, i, interveningSpreadSrcs =
                            capturingLogger.LogDebug(">>> Entering fields(interveningSpreadSrcs={InterveningSpreadSrcs})", interveningSpreadSrcs)
                            collectFieldsFromSpread fields i interveningSpreadSrcs fieldsFromSpread

                        capturingLogger.LogDebug(">>> Entering loop(fields={Fields},i={I},spreadSrcExprs={SpreadSrcExprs},interveningSpreadSrcs={InterveningSpreadSrcs},fieldsAndSpreads={FieldsAndSpreads})", fields, i, spreadSrcExprs, interveningSpreadSrcs, fieldsAndSpreads)
                        capturingLogger.LogDebug("<<< Exiting loop(fields={Fields},i={I},spreadSrcExprs={SpreadSrcExprs},interveningSpreadSrcs={InterveningSpreadSrcs},fieldsAndSpreads={FieldsAndSpreads})", fields, i, spreadSrcExprs, interveningSpreadSrcs, fieldsAndSpreads)
                        loop fields i (spreadSrcTy :: spreadSrcTys) (spreadSrcExpr :: spreadSrcExprs) interveningSpreadSrcs fieldsAndSpreads

                    | None -> loop fields i spreadSrcTys spreadSrcExprs interveningSpreadSrcs fieldsAndSpreads

            loop Map.empty 0 [] [] Map.empty fieldsAndSpreads

        /// Typechecks the given list of record fields or spreads.
        let check
            TcExprFlex
            (g: TcGlobals)
            (env: TcEnv)
            (cenv: TcFileState)
            (tpenv: UnscopedTyparEnv)
            (ad: AccessorDomain)
            (mWholeExpr: range)
            withExprOpt
            overallTy
            (fieldsAndSpreads: SynExprRecordFieldOrSpread list)
            =
            let tcField (spreadSrcOpt: (SynExpr * TType) option) (SynLongIdent(lid, _, _)) exprBeingAssigned m =
                capturingLogger.LogDebug(">>> Entering tcField(spreadSrcOpt={SpreadSrcOpt})", spreadSrcOpt)
                let isFromNestedUpdate, path, fieldId, field =
                    capturingLogger.LogDebug(">>> Entering isFromNestedUpdate(field={Field})", field)
                    let srcExprOpt =
                        capturingLogger.LogDebug(">>> Entering srcExprOpt()")
                        spreadSrcOpt
                        |> Option.map (fun (spreadSrc, _) ->
                          capturingLogger.LogDebug("<<< Exiting srcExprOpt()")
                          spreadSrc, (spreadSrc.Range, None))
                        |> Option.orElse withExprOpt

                    let srcExprTy =
                        capturingLogger.LogDebug(">>> Entering srcExprTy()")
                        spreadSrcOpt
                        |> Option.map (fun (_, spreadSrcTy) ->
                          capturingLogger.LogDebug("<<< Exiting srcExprTy()")
                          spreadSrcTy)
                        |> Option.defaultValue overallTy

                    match srcExprOpt, lid, exprBeingAssigned with
                    | _, [ id ], _ -> false, [], id, exprBeingAssigned
                    | Some srcExpr, lid, Some exprBeingAssigned ->
                        let (path, id), exprBeingAssigned =
                            TransformAstForNestedUpdates cenv env srcExprTy lid exprBeingAssigned srcExpr

                        true, path, id, Some exprBeingAssigned
                    | _ ->
                        let (path, id) = List.frontAndBack lid
                        capturingLogger.LogDebug(">>> Entering isFromNestedUpdate(transformedFieldExpr={TransformedFieldExpr})", transformedFieldExpr)
                        false, path, id, exprBeingAssigned

                let isFromSpread = Option.isSome spreadSrcOpt

                let errorAmbiguousShadowing () =
                    capturingLogger.LogDebug(">>> Entering errorAmbiguousShadowing()")
                    if not isFromNestedUpdate || isFromSpread then
                        capturingLogger.LogDebug("<<< Exiting errorAmbiguousShadowing()")
                        errorR (Error(FSComp.SR.tcMultipleFieldsInRecord fieldId.idText, m))

                let infoExplicitShadowing () =
                    capturingLogger.LogDebug(">>> Entering infoExplicitShadowing()")
                    if not isFromNestedUpdate then
                        capturingLogger.LogDebug("<<< Exiting infoExplicitShadowing()")
                        capturingLogger.LogDebug(">>> Entering tcField(expr={Expr})", expr)
                        informationalWarning (Error(FSComp.SR.tcRecordExplicitFieldShadowsSpreadField fieldId.idText, m))

                fieldId, path, field, errorAmbiguousShadowing, infoExplicitShadowing

            let tcSpread (SynExprSpread(expr = expr; range = m)) =
                let mExpr = expr.Range

                if Option.isSome withExprOpt then
                    errorR (Error(FSComp.SR.tcRecordExprSpreadWithCannotBeUsedWithSpreads (), m))

                let flex = false

                let spreadSrcExpr, _tpenv =
                    capturingLogger.LogDebug(">>> Entering spreadSrcExpr(_tpenv={_tpenv})", _tpenv)
                    capturingLogger.LogDebug(">>> Entering spreadSrcExpr()")
                    TcExprFlex cenv flex false (NewInferenceType g) env tpenv expr

                let tyOfSpreadSrcExpr = tyOfExpr g spreadSrcExpr

                let spreadSrcTyIsNullable =
                    capturingLogger.LogDebug(">>> Entering spreadSrcTyIsNullable()")
                    g.checkNullness
                    capturingLogger.LogDebug("<<< Exiting spreadSrcTyIsNullable()")
                    && (nullnessOfTy g tyOfSpreadSrcExpr).Evaluate() = NullnessInfo.WithNull

                let spreadSrcTyIsRecd =
                    capturingLogger.LogDebug(">>> Entering spreadSrcTyIsRecd()")
                    isRecdTy g tyOfSpreadSrcExpr || isAnonRecdTy g tyOfSpreadSrcExpr

                let isValidSpreadSrcTy = not spreadSrcTyIsNullable && spreadSrcTyIsRecd

                if isValidSpreadSrcTy then
                    let spreadSrcAddrExpr, spreadSrc =
                        capturingLogger.LogDebug(">>> Entering spreadSrcAddrExpr(spreadSrc={SpreadSrc})", spreadSrc)
                        let srcTyIsStruct = isStructTy g tyOfSpreadSrcExpr
                        capturingLogger.LogDebug("<<< Exiting spreadSrcAddrExpr(spreadSrc={SpreadSrc})", spreadSrc)

                        let spreadSrcAddrVal, spreadSrcAddrExpr =
                            capturingLogger.LogDebug(">>> Entering spreadSrcAddrVal(spreadSrcAddrExpr={SpreadSrcAddrExpr})", spreadSrcAddrExpr)
                            mkCompGenLocal
                            capturingLogger.LogDebug("<<< Exiting spreadSrcAddrVal(spreadSrcAddrExpr={SpreadSrcAddrExpr})", spreadSrcAddrExpr)
                                mWholeExpr
                                "spreadSrc"
                                (if srcTyIsStruct then
                                     mkByrefTy g tyOfSpreadSrcExpr
                                 else
                                     tyOfSpreadSrcExpr)

                        let wrap, oldAddr, _readonly, _writeonly =
                            capturingLogger.LogDebug(">>> Entering wrap(_writeonly={_writeonly})", _writeonly)
                            capturingLogger.LogDebug(">>> Entering spreadSrcAddrExpr(spreadSrcExpr={SpreadSrcExpr})", spreadSrcExpr)
                            capturingLogger.LogDebug("<<< Exiting spreadSrcAddrExpr(spreadSrcExpr={SpreadSrcExpr})", spreadSrcExpr)
                            mkExprAddrOfExpr g srcTyIsStruct false NeverMutates spreadSrcExpr None m

                        spreadSrcAddrExpr, (fun expr -> wrap (mkCompGenLet m spreadSrcAddrVal oldAddr expr))

                    let recordFieldsFromSpread =
                        capturingLogger.LogDebug(">>> Entering recordFieldsFromSpread()")
                        if isRecdTy g tyOfSpreadSrcExpr then
                            capturingLogger.LogDebug("<<< Exiting recordFieldsFromSpread()")
                            ResolveRecordOrClassFieldsOfType cenv.nameResolver m ad tyOfSpreadSrcExpr false
                        else
                            tryDestAnonRecdTy g tyOfSpreadSrcExpr
                            |> ValueOption.map (fun (anonInfo, tys) ->
                                anonInfo.SortedIds
                                |> List.ofArray
                                |> List.mapi (fun i id -> Item.AnonRecdField(anonInfo, tys, i, id.idRange)))
                            |> ValueOption.defaultValue []

                    let fields =
                        recordFieldsFromSpread
                        |> List.choose (fun field ->
                            match field with
                            | Item.RecdField fieldInfo ->
                                let fieldExpr =
                                    mkRecdFieldGetViaExprAddr (spreadSrcAddrExpr, fieldInfo.RecdFieldRef, fieldInfo.TypeInst, mExpr)

                                let fieldId = ident (fieldInfo.RecdField.Id.idText, mExpr)
                                let ty = fieldInfo.FieldType

                                let warnAmbiguousShadowing () =
                                    let fmtedSpreadField =
                                        NicePrint.stringOfRecdField env.DisplayEnv cenv.infoReader fieldInfo.TyconRef fieldInfo.RecdField

                                    warning (Error(FSComp.SR.tcRecordExprSpreadFieldShadowsExplicitField fmtedSpreadField, m))

                                let infoSpreadShadowing () =
                                    let fmtedSpreadField =
                                        NicePrint.stringOfRecdField env.DisplayEnv cenv.infoReader fieldInfo.TyconRef fieldInfo.RecdField

                                    informationalWarning (Error(FSComp.SR.tcRecordExprSpreadFieldShadowsSpreadField fmtedSpreadField, m))

                                Some(fieldId, ExplicitOrSpread.Spread(ty, fieldExpr), warnAmbiguousShadowing, infoSpreadShadowing)

                            | Item.AnonRecdField(anonInfo, tys, fieldIndex, _) ->
                                let fieldExpr =
                                    mkAnonRecdFieldGet g (anonInfo, spreadSrcAddrExpr, tys, fieldIndex, mExpr)

                                let fieldId = anonInfo.SortedIds[fieldIndex]
                                let ty = tys[fieldIndex]

                                let getFmtedSpreadField () =
                                    let typars =
                                        tryAppTy g ty
                                        |> ValueOption.map (snd >> List.choose (tryDestTyparTy g >> ValueOption.toOption))
                                        |> ValueOption.defaultValue []

                                    LayoutRender.showL (
                                        NicePrint.prettyLayoutOfMemberSig env.DisplayEnv ([], fieldId.idText, typars, [], ty)
                                    )

                                let warnAmbiguousShadowing () =
                                    warning (Error(FSComp.SR.tcRecordExprSpreadFieldShadowsExplicitField (getFmtedSpreadField ()), m))

                                let infoSpreadShadowing () =
                                    informationalWarning (
                                        Error(FSComp.SR.tcRecordExprSpreadFieldShadowsSpreadField (getFmtedSpreadField ()), m)
                                    )

                                Some(fieldId, ExplicitOrSpread.Spread(ty, fieldExpr), warnAmbiguousShadowing, infoSpreadShadowing)

                            | _ -> None)

                    Some(spreadSrc, tyOfSpreadSrcExpr, fields)
                else
                    if not expr.IsArbExprAndThusAlreadyReportedError then
                        if not spreadSrcTyIsRecd then
                            errorR (Error(FSComp.SR.tcRecordExprSpreadSourceMustBeRecord (), m))
                        elif spreadSrcTyIsNullable then
                            errorR (Error(FSComp.SR.tcRecordExprSpreadSourceCannotBeNullable (), m))

                    None

            let checkSpreadsLanguageFeature m =
                capturingLogger.LogDebug(">>> Entering checkSpreadsLanguageFeature(m={M})", m)
                checkLanguageFeatureAndRecover g.langVersion LanguageFeature.RecordSpreads m

            establishFields checkSpreadsLanguageFeature tcField tcSpread fieldsAndSpreads

    /// Functions for checking anonymous record spreads.
    module AnonymousRecords =
        let private establishFields
            checkSpreadsLanguageFeature
            tcField
            tcSpread
            (targetAnonRecordTy, targetAnonRecordTyContainsField)
            (fieldsAndSpreads: SynExprAnonRecordFieldOrSpread list)
            =
            let rec loop fields i spreadSrcExprs interveningSpreadSrcs fieldsAndSpreads =
                capturingLogger.LogDebug(">>> Entering loop(fields={Fields},i={I},spreadSrcExprs={SpreadSrcExprs},interveningSpreadSrcs={InterveningSpreadSrcs},fieldsAndSpreads={FieldsAndSpreads})", fields, i, spreadSrcExprs, interveningSpreadSrcs, fieldsAndSpreads)
                match fieldsAndSpreads with
                | [] ->
                    let processedFieldsList = Map.toList fields

                    let processedFieldsList =
                        capturingLogger.LogDebug(">>> Entering processedFieldsList()")
                        // If the target type is a known anonymous record type,
                        // keep only those fields that are present in that type
                        // or that are explicitly defined in this one.
                        capturingLogger.LogDebug("<<< Exiting processedFieldsList()")
                        if targetAnonRecordTy then
                            processedFieldsList
                            |> List.filter (function
                                | _, (LeftwardExplicit, _, _) -> true
                                | fieldId, (NoLeftwardExplicit, _, _) -> targetAnonRecordTyContainsField fieldId)
                        else
                            processedFieldsList

                    let (|Head|) = List.head

                    let fieldsInAlphabeticalOrder =
                        capturingLogger.LogDebug(">>> Entering fieldsInAlphabeticalOrder()")
                        processedFieldsList |> List.sortBy (fun (fieldName, _) -> fieldName)

                    let fieldTysInAlphabeticalOrder =
                        capturingLogger.LogDebug(">>> Entering fieldTysInAlphabeticalOrder()")
                        fieldsInAlphabeticalOrder
                        capturingLogger.LogDebug("<<< Exiting fieldTysInAlphabeticalOrder()")
                        |> List.map (fun (_, (_, _, Head(_, (_, fieldTy, _)))) -> fieldTy)

                    let fieldIdsInAlphabeticalOrder =
                        capturingLogger.LogDebug(">>> Entering fieldIdsInAlphabeticalOrder()")
                        fieldsInAlphabeticalOrder
                        capturingLogger.LogDebug("<<< Exiting fieldIdsInAlphabeticalOrder()")
                        |> List.map (fun (_, (_, _, Head(_, (fieldId, _, _)))) -> fieldId)

                    let fieldsInSrcOrder =
                        capturingLogger.LogDebug(">>> Entering fieldsInSrcOrder()")
                        processedFieldsList
                        |> List.collect (fun (_, (_, _, dupes)) -> dupes)
                        |> List.sortBy (fun (i, _) ->
                          capturingLogger.LogDebug("<<< Exiting fieldsInSrcOrder()")
                          i)
                        |> List.map (fun (_, field) -> field)

                    List.rev spreadSrcExprs, fieldIdsInAlphabeticalOrder, fieldTysInAlphabeticalOrder, fieldsInSrcOrder

                | SynExprAnonRecordFieldOrSpread.Field(SynExprAnonRecordField(fieldName = synLongId) as synExprAnonRecordField, _) :: fieldsAndSpreads ->
                    let interveningSpreadSrc =
                        interveningSpreadSrcs |> Map.tryFind (textOfId (List.head synLongId.LongIdent))

                    let fieldId, fieldTy, transformedFieldExpr, mkTcField, errorAmbiguousShadowing, infoExplicitShadowing =
                        tcField interveningSpreadSrc synExprAnonRecordField

                    let fields =
                        fields
                        |> Map.change (textOfId fieldId) (function
                            | None ->
                                Some(LeftwardExplicit, transformedFieldExpr, [ i, (fieldId, fieldTy, mkTcField transformedFieldExpr) ])
                            | Some(LeftwardExplicit, NestedUpdate transformedFieldExpr groupedExpr, _ :: dupes) ->
                                Some(LeftwardExplicit, groupedExpr, (i, (fieldId, fieldTy, mkTcField groupedExpr)) :: dupes)
                            | Some(LeftwardExplicit, _dupeExpr, dupes) ->
                                errorAmbiguousShadowing ()

                                Some(
                                    LeftwardExplicit,
                                    transformedFieldExpr,
                                    (i, (fieldId, fieldTy, mkTcField transformedFieldExpr)) :: dupes
                                )
                            | Some(NoLeftwardExplicit, _dupeExpr, _dupes) ->
                                infoExplicitShadowing ()
                                Some(LeftwardExplicit, transformedFieldExpr, [ i, (fieldId, fieldTy, mkTcField transformedFieldExpr) ]))

                    loop fields (i + 1) spreadSrcExprs interveningSpreadSrcs fieldsAndSpreads

                | SynExprAnonRecordFieldOrSpread.Spread(SynExprSpread(expr = spreadSrcSynExpr; range = m), _) :: fieldsAndSpreads ->
                    checkSpreadsLanguageFeature m

                    match tcSpread spreadSrcSynExpr m with
                    | Some(spreadSrcExpr, spreadSrcTy, fieldsFromSpread) ->
                        let rec collectFieldsFromSpread fields i interveningSpreadSrcs fieldsFromSpread =
                            capturingLogger.LogDebug(">>> Entering collectFieldsFromSpread(fields={Fields},i={I},interveningSpreadSrcs={InterveningSpreadSrcs},fieldsFromSpread={FieldsFromSpread})", fields, i, interveningSpreadSrcs, fieldsFromSpread)
                            match fieldsFromSpread with
                            | [] -> fields, i, interveningSpreadSrcs
                            | (fieldId, fieldTy, tcField, warnAmbiguousShadowing, infoSpreadShadowing) :: fieldsFromSpread ->
                                let tys =
                                    capturingLogger.LogDebug(">>> Entering tys()")
                                    fields
                                    |> Map.change (textOfId fieldId) (function
                                        | None -> Some(NoLeftwardExplicit, spreadSrcSynExpr, [ i, (fieldId, fieldTy, tcField) ])
                                        | Some(LeftwardExplicit, _existingExpr, _dupes) ->
                                            warnAmbiguousShadowing ()
                                            Some(LeftwardExplicit, spreadSrcSynExpr, [ i, (fieldId, fieldTy, tcField) ])
                                        | Some(NoLeftwardExplicit, _existingExpr, _dupes) ->
                                            infoSpreadShadowing ()
                                            Some(NoLeftwardExplicit, spreadSrcSynExpr, [ i, (fieldId, fieldTy, tcField) ]))

                                let interveningSpreadSrcs =
                                    interveningSpreadSrcs
                                    |> Map.add (textOfId fieldId) (spreadSrcSynExpr, spreadSrcTy)

                                collectFieldsFromSpread tys (i + 1) interveningSpreadSrcs fieldsFromSpread

                        let fields, i, interveningSpreadSrcs =
                            collectFieldsFromSpread fields i interveningSpreadSrcs fieldsFromSpread

                        loop fields i (spreadSrcExpr :: spreadSrcExprs) interveningSpreadSrcs fieldsAndSpreads

                    | None -> loop fields i spreadSrcExprs interveningSpreadSrcs fieldsAndSpreads

            loop Map.empty 0 [] Map.empty fieldsAndSpreads

        /// Typechecks the given list of anonymous record fields or spreads.
        let check
            TcExprFlex
            TcAdjustExprForTypeDirectedConversions
            MustConvertTo
            UnifyOverallType
            errorRIfSpreadUsedWithWith
            (g: TcGlobals)
            (env: TcEnv)
            (cenv: TcFileState)
            (tpenv: UnscopedTyparEnv)
            (ad: AccessorDomain)
            (mWholeExpr: range)
            (maybeAnonRecdTargetTy: (AnonRecdTypeInfo * TType list) voption)
            (origExprOpt: (SynExpr * BlockSeparator) option)
            (origExprTyOrOverallTy: TType)
            (unsortedFieldIdsAndSynExprsGiven: SynExprAnonRecordFieldOrSpread list)
            =
            let checkSpreadsLanguageFeature m =
                checkLanguageFeatureAndRecover g.langVersion LanguageFeature.RecordSpreads m

            let possibleTargetTyAt =
                capturingLogger.LogDebug(">>> Entering possibleTargetTyAt()")
                match maybeAnonRecdTargetTy with
                    capturingLogger.LogDebug("<<< Exiting possibleTargetTyAt()")
                | ValueSome(anonInfo, tys) ->
                    let names = anonInfo.SortedNames
                    let tys = List.toArray tys

                    fun name ->
                        let i = Array.BinarySearch(names, name)
                        if i < 0 then ValueNone else ValueSome tys[i]
                | ValueNone -> fun _ -> ValueNone

            let tcField
                (spreadSrcOpt: (SynExpr * TType) option)
                (SynExprAnonRecordField(fieldName = SynLongIdent(fieldLid, _, _) as synLongIdent; expr = expr; range = m))
                =
                let isFromNestedUpdate, fieldId, transformedFieldExpr =
                    let srcExpr, srcTy =
                        capturingLogger.LogDebug(">>> Entering srcExpr(srcTy={SrcTy})", srcTy)
                        spreadSrcOpt
                        |> Option.map (fun (spreadSrc, spreadSrcTy) -> (spreadSrc, (spreadSrc.Range, None)), spreadSrcTy)
                        |> Option.orElseWith (fun () -> origExprOpt |> Option.map (fun origExpr -> origExpr, origExprTyOrOverallTy))
                        |> Option.defaultWith (fun () ->
                            capturingLogger.LogDebug("<<< Exiting srcExpr(srcTy={SrcTy})", srcTy)
                            (arbExpr ("nestedUpdateSrcExpr", synLongIdent.Range), (synLongIdent.Range, None)), origExprTyOrOverallTy)

                    match fieldLid with
                    | [] -> error (Error(FSComp.SR.nrUnexpectedEmptyLongId (), mWholeExpr))
                    | [ id ] -> false, id, expr
                    | lid ->
                        let (_, id), exprBeingAssigned =
                            TransformAstForNestedUpdates cenv env srcTy lid expr srcExpr

                        true, id, exprBeingAssigned

                let fieldTy =
                    capturingLogger.LogDebug(">>> Entering fieldTy()")
                    possibleTargetTyAt fieldId.idText
                    capturingLogger.LogDebug("<<< Exiting fieldTy()")
                    |> ValueOption.defaultWith (fun () -> NewInferenceType g)

                let tcField expr =
                    capturingLogger.LogDebug(">>> Entering tcField(expr={Expr})", expr)
                    fun () -> let fieldExpr, _ = TcExprFlex cenv true false fieldTy env tpenv expr in fieldExpr

                let errorAmbiguousShadowing () =
                    if not isFromNestedUpdate then
                        errorR (Error(FSComp.SR.tcAnonRecdDuplicateFieldId fieldId.idText, m))

                let infoExplicitShadowing () =
                    if not isFromNestedUpdate then
                        informationalWarning (Error(FSComp.SR.tcRecordExplicitFieldShadowsSpreadField fieldId.idText, m))

                fieldId, fieldTy, transformedFieldExpr, tcField, errorAmbiguousShadowing, infoExplicitShadowing

            let tcSpread (expr: SynExpr) m =
                capturingLogger.LogDebug(">>> Entering tcSpread(expr={Expr})", expr)
                errorRIfSpreadUsedWithWith m

                capturingLogger.LogDebug("<<< Exiting tcSpread(expr={Expr})", expr)
                let flex = false

                let spreadSrcExpr, _ =
                    TcExprFlex cenv flex false (NewInferenceType g) env tpenv expr

                let tyOfSpreadSrcExpr = tyOfExpr g spreadSrcExpr

                let spreadSrcTyIsNullable =
                    g.checkNullness
                    && (nullnessOfTy g tyOfSpreadSrcExpr).Evaluate() = NullnessInfo.WithNull

                let spreadSrcTyIsRecd =
                    isRecdTy g tyOfSpreadSrcExpr || isAnonRecdTy g tyOfSpreadSrcExpr

                let isValidSpreadSrcTy = not spreadSrcTyIsNullable && spreadSrcTyIsRecd

                if isValidSpreadSrcTy then
                    let spreadSrcAddrExpr, spreadSrcExpr =
                        let srcTyIsStruct = isStructTy g tyOfSpreadSrcExpr

                        let spreadSrcAddrVal, spreadSrcAddrExpr =
                            mkCompGenLocal
                                mWholeExpr
                                "spreadSrc"
                                (if srcTyIsStruct then
                                     mkByrefTy g tyOfSpreadSrcExpr
                                 else
                                     tyOfSpreadSrcExpr)

                        let wrap, oldAddr, _readonly, _writeonly =
                            mkExprAddrOfExpr g srcTyIsStruct false NeverMutates spreadSrcExpr None m

                        spreadSrcAddrExpr, (fun expr -> wrap (mkCompGenLet m spreadSrcAddrVal oldAddr expr))

                    let recordFieldsFromSpread =
                        if isRecdTy g tyOfSpreadSrcExpr then
                            ResolveRecordOrClassFieldsOfType cenv.nameResolver m ad tyOfSpreadSrcExpr false
                        else
                            tryDestAnonRecdTy g tyOfSpreadSrcExpr
                            |> ValueOption.map (fun (anonInfo, tys) ->
                                anonInfo.SortedIds
                                |> List.ofArray
                                |> List.mapi (fun i id -> Item.AnonRecdField(anonInfo, tys, i, id.idRange)))
                            |> ValueOption.defaultValue []

                    let fields =
                        recordFieldsFromSpread
                        |> List.choose (fun field ->
                            match field with
                            | Item.RecdField fieldInfo ->
                                let fieldId = fieldInfo.RecdField.Id

                                let ty =
                                    possibleTargetTyAt fieldId.idText
                                    |> ValueOption.defaultValue fieldInfo.FieldType

                                let tcField () =
                                    let get =
                                        mkRecdFieldGetViaExprAddr (spreadSrcAddrExpr, fieldInfo.RecdFieldRef, fieldInfo.TypeInst, m)

                                    let overallTy = MustConvertTo(false, ty)
                                    UnifyOverallType cenv env m overallTy fieldInfo.FieldType

                                    let fieldExpr =
                                        TcAdjustExprForTypeDirectedConversions cenv overallTy fieldInfo.FieldType env m get

                                    let fieldExpr = mkCoerceIfNeeded g ty (tyOfExpr g fieldExpr) fieldExpr
                                    fieldExpr

                                let warnAmbiguousShadowing () =
                                    let fmtedSpreadField =
                                        NicePrint.stringOfRecdField env.DisplayEnv cenv.infoReader fieldInfo.TyconRef fieldInfo.RecdField

                                    warning (Error(FSComp.SR.tcRecordExprSpreadFieldShadowsExplicitField fmtedSpreadField, m))

                                let infoSpreadShadowing () =
                                    let fmtedSpreadField =
                                        NicePrint.stringOfRecdField env.DisplayEnv cenv.infoReader fieldInfo.TyconRef fieldInfo.RecdField

                                    informationalWarning (Error(FSComp.SR.tcRecordExprSpreadFieldShadowsSpreadField fmtedSpreadField, m))

                                Some(fieldId, ty, tcField, warnAmbiguousShadowing, infoSpreadShadowing)

                            | Item.AnonRecdField(anonInfo, tys, fieldIndex, _) ->
                                let fieldId = anonInfo.SortedIds[fieldIndex]

                                let ty =
                                    possibleTargetTyAt fieldId.idText
                                    |> ValueOption.defaultWith (fun () -> tys[fieldIndex])

                                let tcField () =
                                    let get =
                                        mkAnonRecdFieldGetViaExprAddr (anonInfo, spreadSrcAddrExpr, tys, fieldIndex, m)

                                    let overallTy = MustConvertTo(false, ty)
                                    UnifyOverallType cenv env m overallTy tys[fieldIndex]

                                    let fieldExpr =
                                        TcAdjustExprForTypeDirectedConversions cenv overallTy tys[fieldIndex] env m get

                                    let fieldExpr = mkCoerceIfNeeded g ty (tyOfExpr g fieldExpr) fieldExpr
                                    fieldExpr

                                let getFmtedSpreadField () =
                                    let typars =
                                        tryAppTy g ty
                                        |> ValueOption.map (snd >> List.choose (tryDestTyparTy g >> ValueOption.toOption))
                                        |> ValueOption.defaultValue []

                                    LayoutRender.showL (
                                        NicePrint.prettyLayoutOfMemberSig env.DisplayEnv ([], fieldId.idText, typars, [], ty)
                                    )

                                let warnAmbiguousShadowing () =
                                    warning (Error(FSComp.SR.tcRecordExprSpreadFieldShadowsExplicitField (getFmtedSpreadField ()), m))

                                let infoSpreadShadowing () =
                                    informationalWarning (
                                        Error(FSComp.SR.tcRecordExprSpreadFieldShadowsSpreadField (getFmtedSpreadField ()), m)
                                    )

                                Some(fieldId, ty, tcField, warnAmbiguousShadowing, infoSpreadShadowing)

                            | _ -> None)

                    Some(spreadSrcExpr, tyOfSpreadSrcExpr, fields)
                else
                    if not expr.IsArbExprAndThusAlreadyReportedError then
                        if not spreadSrcTyIsRecd then
                            errorR (Error(FSComp.SR.tcAnonRecordExprSpreadSourceMustBeRecord (), expr.Range))
                        elif spreadSrcTyIsNullable then
                            errorR (Error(FSComp.SR.tcAnonRecordExprSpreadSourceCannotBeNullable (), m))

                    None

            let targetAnonRecordTy, targetAnonRecordTyContainsField =
                capturingLogger.LogDebug(">>> Entering targetAnonRecordTy(targetAnonRecordTyContainsField={TargetAnonRecordTyContainsField})", targetAnonRecordTyContainsField)
                maybeAnonRecdTargetTy
                |> ValueOption.map (fun (anonInfo, _) ->
                    let sortedNames = anonInfo.SortedNames
                    capturingLogger.LogDebug("<<< Exiting targetAnonRecordTy(targetAnonRecordTyContainsField={TargetAnonRecordTyContainsField})", targetAnonRecordTyContainsField)
                    true, fun fieldId -> Array.BinarySearch(sortedNames, fieldId) >= 0)
                |> ValueOption.defaultValue (false, fun _ -> false)

            establishFields
                checkSpreadsLanguageFeature
                tcField
                tcSpread
                (targetAnonRecordTy, targetAnonRecordTyContainsField)
                unsortedFieldIdsAndSynExprsGiven
