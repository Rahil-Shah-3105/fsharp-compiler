// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module internal FSharp.Compiler.AbstractIL.ILX.EraseClosures

open Internal.Utilities.Library
open FSharp.Compiler.AbstractIL.ILX.Types
open FSharp.Compiler.AbstractIL.Morphs
open FSharp.Compiler.AbstractIL.IL
open FSharp.Compiler.IlxGenSupport
open FSharp.Compiler.Syntax.PrettyNaming

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
// --------------------------------------------------------------------
// Erase closures and function types
// by compiling down to code pointers, classes etc.
// --------------------------------------------------------------------

let rec stripUpTo n test dest x =
    capturingLogger.LogDebug(">>> Entering stripUpTo(n={N},test={Test},dest={Dest},x={X})", n, test, dest, x)
    if n = 0 then
        capturingLogger.LogDebug("<<< Exiting stripUpTo(n={N},test={Test},dest={Dest},x={X})", n, test, dest, x)
        ([], x)
    else if test x then
        let l, r = dest x
        let ls, res = stripUpTo (n - 1) test dest r
        (l :: ls), res
    else
        ([], x)

// --------------------------------------------------------------------
// Flags.  These need to match the various classes etc. in the
// ILX standard library, and the parts
// of the makefile that select the right standard library for a given
// combination of flags.
//
// Beyond this, the translation inserts classes or value classes for
// the closure environment.
// --------------------------------------------------------------------

let destTyLambda =
    capturingLogger.LogDebug(">>> Entering destTyLambda()")
    function
        capturingLogger.LogDebug("<<< Exiting destTyLambda()")
    | Lambdas_forall(l, r) -> (l, r)
    | _ -> failwith "no"

let isTyLambda =
    capturingLogger.LogDebug(">>> Entering isTyLambda()")
    function
        capturingLogger.LogDebug("<<< Exiting isTyLambda()")
    | Lambdas_forall _ -> true
    | _ -> false

let isTyApp =
    capturingLogger.LogDebug(">>> Entering isTyApp()")
    function
        capturingLogger.LogDebug("<<< Exiting isTyApp()")
    | Apps_tyapp _ -> true
    | _ -> false

let stripTyLambdasUpTo n lambdas =
    capturingLogger.LogDebug(">>> Entering stripTyLambdasUpTo(n={N},lambdas={Lambdas})", n, lambdas)
    stripUpTo n isTyLambda destTyLambda lambdas

// --------------------------------------------------------------------
// Three tables related to indirect calling
// -------------------------------------------------------------------- *)

// Supported indirect calling conventions:
// 1
// 1_1
// 1_1_1
// 1_1_1_1
// 1_1_1_1_1
// plus type applications - up to 7 in one step
// Nb. later code currently takes advantage of the fact that term
// and type applications are never mixed in a single step.
let stripSupportedIndirectCall apps =
    capturingLogger.LogDebug(">>> Entering stripSupportedIndirectCall(apps={Apps})", apps)
    match apps with
        capturingLogger.LogDebug("<<< Exiting stripSupportedIndirectCall(apps={Apps})", apps)
    | Apps_app(x, Apps_app(y, Apps_app(z, Apps_app(w, Apps_app(v, rest))))) -> [], [ x; y; z; w; v ], rest
    | Apps_app(x, Apps_app(y, Apps_app(z, Apps_app(w, rest)))) -> [], [ x; y; z; w ], rest
    | Apps_app(x, Apps_app(y, Apps_app(z, rest))) -> [], [ x; y; z ], rest
    | Apps_app(x, Apps_app(y, rest)) -> [], [ x; y ], rest
    | Apps_app(x, rest) -> [], [ x ], rest
    | Apps_tyapp _ ->
        let maxTyApps = 1
        let tys, rest = stripUpTo maxTyApps isTyApp destTyFuncApp apps
        tys, [], rest
    | rest -> [], [], rest

// Supported conventions for baking closures:
// 0
// 1
// 1_1
// 1_1_1
// 1_1_1_1
// 1_1_1_1_1
// plus type applications - up to 7 in one step
// Nb. later code currently takes advantage of the fact that term
// and type applications are never mixed in a single step.
let stripSupportedAbstraction lambdas =
    capturingLogger.LogDebug(">>> Entering stripSupportedAbstraction(lambdas={Lambdas})", lambdas)
    match lambdas with
        capturingLogger.LogDebug("<<< Exiting stripSupportedAbstraction(lambdas={Lambdas})", lambdas)
    | Lambdas_lambda(x, Lambdas_lambda(y, Lambdas_lambda(z, Lambdas_lambda(w, Lambdas_lambda(v, rest))))) -> [], [ x; y; z; w; v ], rest
    | Lambdas_lambda(x, Lambdas_lambda(y, Lambdas_lambda(z, Lambdas_lambda(w, rest)))) -> [], [ x; y; z; w ], rest
    | Lambdas_lambda(x, Lambdas_lambda(y, Lambdas_lambda(z, rest))) -> [], [ x; y; z ], rest
    | Lambdas_lambda(x, Lambdas_lambda(y, rest)) -> [], [ x; y ], rest
    | Lambdas_lambda(x, rest) -> [], [ x ], rest
    | Lambdas_forall _ ->
        let maxTyApps = 1
        let tys, rest = stripTyLambdasUpTo maxTyApps lambdas
        tys, [], rest
    | rest -> [], [], rest

// --------------------------------------------------------------------
// Prelude for function types.  Only use System.Func for now, prepare
// for more refined types later.
// --------------------------------------------------------------------

[<Literal>]
let fsharpCoreNamespace = "Microsoft.FSharp.Core"

let mkFuncTypeRef fsharpCoreAssemblyScopeRef n =
    capturingLogger.LogDebug(">>> Entering mkFuncTypeRef(fsharpCoreAssemblyScopeRef={FsharpCoreAssemblyScopeRef},n={N})", fsharpCoreAssemblyScopeRef, n)
    if n = 1 then
        capturingLogger.LogDebug("<<< Exiting mkFuncTypeRef(fsharpCoreAssemblyScopeRef={FsharpCoreAssemblyScopeRef},n={N})", fsharpCoreAssemblyScopeRef, n)
        mkILTyRef (fsharpCoreAssemblyScopeRef, fsharpCoreNamespace + ".FSharpFunc`2")
    else
        mkILNestedTyRef (fsharpCoreAssemblyScopeRef, [ fsharpCoreNamespace + ".OptimizedClosures" ], "FSharpFunc`" + string (n + 1))

type cenv =
    {
        ilg: ILGlobals

        tref_Func: ILTypeRef[]

        mkILTyFuncTy: ILType

        addFieldGeneratedAttrs: ILFieldDef -> ILFieldDef

        addFieldNeverAttrs: ILFieldDef -> ILFieldDef

        addMethodGeneratedAttrs: ILMethodDef -> ILMethodDef
    }

    override _.ToString() = "<cenv>"

let addMethodGeneratedAttrsToTypeDef cenv (tdef: ILTypeDef) =
    capturingLogger.LogDebug(">>> Entering addMethodGeneratedAttrsToTypeDef(cenv={Cenv},tdef={Tdef})", cenv, tdef)
    tdef.With(
        methods =
            (tdef.Methods.AsList()
             |> List.map (fun md -> md |> cenv.addMethodGeneratedAttrs)
            capturingLogger.LogDebug("<<< Exiting addMethodGeneratedAttrsToTypeDef(cenv={Cenv},tdef={Tdef})", cenv, tdef)
             |> mkILMethods)
    )

let newIlxPubCloEnv (ilg, addMethodGeneratedAttrs, addFieldGeneratedAttrs, addFieldNeverAttrs) =
    capturingLogger.LogDebug(">>> Entering newIlxPubCloEnv(ilg={Ilg},addMethodGeneratedAttrs={AddMethodGeneratedAttrs},addFieldGeneratedAttrs={AddFieldGeneratedAttrs},addFieldNeverAttrs={AddFieldNeverAttrs})", ilg, addMethodGeneratedAttrs, addFieldGeneratedAttrs, addFieldNeverAttrs)
    {
        ilg = ilg
        tref_Func = Array.init 10 (fun i -> mkFuncTypeRef ilg.fsharpCoreAssemblyScopeRef (i + 1))
        mkILTyFuncTy =
            ILType.Boxed(mkILNonGenericTySpec (mkILTyRef (ilg.fsharpCoreAssemblyScopeRef, fsharpCoreNamespace + ".FSharpTypeFunc")))
        addMethodGeneratedAttrs = addMethodGeneratedAttrs
        addFieldGeneratedAttrs = addFieldGeneratedAttrs
        capturingLogger.LogDebug("newIlxPubCloEnv(ilg={Ilg},addMethodGeneratedAttrs={AddMethodGeneratedAttrs},addFieldGeneratedAttrs={AddFieldGeneratedAttrs},addFieldNeverAttrs={AddFieldNeverAttrs}): tref_Func → {Tref_Func}", ilg, addMethodGeneratedAttrs, addFieldGeneratedAttrs, addFieldNeverAttrs, tref_Func)
        capturingLogger.LogDebug("<<< Exiting newIlxPubCloEnv(ilg={Ilg},addMethodGeneratedAttrs={AddMethodGeneratedAttrs},addFieldGeneratedAttrs={AddFieldGeneratedAttrs},addFieldNeverAttrs={AddFieldNeverAttrs})", ilg, addMethodGeneratedAttrs, addFieldGeneratedAttrs, addFieldNeverAttrs)
        addFieldNeverAttrs = addFieldNeverAttrs
    }

let mkILTyFuncTy cenv = cenv.mkILTyFuncTy

let inline private (|IsVoidPtr|_|) ty =
    capturingLogger.LogDebug(">>> Entering inline(private={Private})", private)
    match ty with
        capturingLogger.LogDebug("<<< Exiting inline(private={Private})", private)
    | ILType.Ptr ILType.Void -> true
    | _ -> false

let private fixVoidPtrForGenericArg (ilg: ILGlobals) ty =
    capturingLogger.LogDebug(">>> Entering fixVoidPtrForGenericArg(ilg={Ilg})", ilg)
    match ty with
        capturingLogger.LogDebug("<<< Exiting fixVoidPtrForGenericArg(ilg={Ilg})", ilg)
    | IsVoidPtr -> ilg.typ_IntPtr
    | _ -> ty

let mkILFuncTy cenv dty rty =
    let dty = fixVoidPtrForGenericArg cenv.ilg dty
    let rty = fixVoidPtrForGenericArg cenv.ilg rty
    capturingLogger.LogDebug("<<< Exiting mkILFuncTy(cenv={Cenv},dty={Dty},rty={Rty})", cenv, dty, rty)
    mkILBoxedTy cenv.tref_Func[0] [ dty; rty ]

let mkILCurriedFuncTy cenv dtys rty =
    List.foldBack (mkILFuncTy cenv) dtys rty

let typ_Func cenv (dtys: ILType list) rty =
    let n = dtys.Length

    let tref =
        capturingLogger.LogDebug(">>> Entering tref()")
        if n <= 10 then
            capturingLogger.LogDebug("<<< Exiting tref()")
            cenv.tref_Func[n - 1]
        else
            mkFuncTypeRef cenv.ilg.fsharpCoreAssemblyScopeRef n

    let dtys = dtys |> List.map (fixVoidPtrForGenericArg cenv.ilg)
    let rty = fixVoidPtrForGenericArg cenv.ilg rty
    capturingLogger.LogDebug("<<< Exiting typ_Func(cenv={Cenv},dtys={Dtys})", cenv, dtys)
    mkILBoxedTy tref (dtys @ [ rty ])

let rec mkTyOfApps cenv apps =
    capturingLogger.LogDebug(">>> Entering mkTyOfApps(cenv={Cenv},apps={Apps})", cenv, apps)
    match apps with
        capturingLogger.LogDebug("<<< Exiting mkTyOfApps(cenv={Cenv},apps={Apps})", cenv, apps)
    | Apps_tyapp _ -> cenv.mkILTyFuncTy
    | Apps_app(dty, rest) -> mkILFuncTy cenv dty (mkTyOfApps cenv rest)
    | Apps_done rty -> rty

let rec mkTyOfLambdas cenv lam =
    capturingLogger.LogDebug(">>> Entering mkTyOfLambdas(cenv={Cenv},lam={Lam})", cenv, lam)
    match lam with
        capturingLogger.LogDebug("<<< Exiting mkTyOfLambdas(cenv={Cenv},lam={Lam})", cenv, lam)
    | Lambdas_return rty -> rty
    | Lambdas_lambda(d, r) -> mkILFuncTy cenv d.Type (mkTyOfLambdas cenv r)
    | Lambdas_forall _ -> cenv.mkILTyFuncTy

// --------------------------------------------------------------------
// Method to call for a particular multi-application
// --------------------------------------------------------------------

let mkMethSpecForMultiApp cenv (argTys: ILType list, retTy) =
    let n = argTys.Length
    let formalArgTys = List.mapi (fun i _ -> ILType.TypeVar(uint16 i)) argTys
    let formalRetTy = ILType.TypeVar(uint16 n)
    let argTys = argTys |> List.map (fixVoidPtrForGenericArg cenv.ilg)
    capturingLogger.LogDebug("mkMethSpecForMultiApp(cenv={Cenv},argTys={ArgTys}): argTys → {ArgTys1}", cenv, argTys, argTys)
    let retTy = fixVoidPtrForGenericArg cenv.ilg retTy
    let inst = argTys @ [ retTy ]

    capturingLogger.LogDebug("<<< Exiting mkMethSpecForMultiApp(cenv={Cenv},argTys={ArgTys})", cenv, argTys)
    if n = 1 then
        true, (mkILNonGenericInstanceMethSpecInTy (mkILBoxedTy cenv.tref_Func[0] inst, "Invoke", formalArgTys, formalRetTy))
    else
        false,
        (mkILStaticMethSpecInTy (
            mkILFuncTy cenv inst[0] inst[1],
            "InvokeFast",
            [ mkILCurriedFuncTy cenv formalArgTys formalRetTy ] @ formalArgTys,
            formalRetTy,
            inst.Tail.Tail
        ))

let mkCallBlockForMultiValueApp cenv doTailCall (argTys, retTy) =
    let callvirt, mr = mkMethSpecForMultiApp cenv (argTys, retTy)

    [
        (if callvirt then
             I_callvirt(doTailCall, mr, None)
         else
             capturingLogger.LogDebug("<<< Exiting mkCallBlockForMultiValueApp(cenv={Cenv},doTailCall={DoTailCall})", cenv, doTailCall)
             I_call(doTailCall, mr, None))
    ]

// --------------------------------------------------------------------
// Translate instructions....
// --------------------------------------------------------------------

let mkLdFreeVar (clospec: IlxClosureSpec) (fv: IlxClosureFreeVar) =
    capturingLogger.LogDebug(">>> Entering mkLdFreeVar(clospec={Clospec})", clospec)
    [
        mkLdarg0
    capturingLogger.LogDebug("<<< Exiting mkLdFreeVar(clospec={Clospec})", clospec)
        mkNormalLdfld (mkILFieldSpecInTy (clospec.ILType, fv.fvName, fv.fvType))
    ]

let mkCallFunc cenv allocLocal numThisGenParams tailness apps =
    capturingLogger.LogDebug(">>> Entering mkCallFunc(cenv={Cenv},allocLocal={AllocLocal},numThisGenParams={NumThisGenParams},tailness={Tailness},apps={Apps})", cenv, allocLocal, numThisGenParams, tailness, apps)

    // "callfunc" and "callclo" instructions become a series of indirect
    // calls or a single direct call.
    let varCount = numThisGenParams

    // Unwind the stack until the arguments given in the apps have
    // all been popped off.  The apps given to this function is
    // what remains after the first "strip" of suitable arguments for the
    // first call.
    // Loaders and storers are returned in groups.  Storers are used to pop
    // the arguments off the stack that correspond to all the arguments in
    capturingLogger.LogDebug("<<< Exiting mkCallFunc(cenv={Cenv},allocLocal={AllocLocal},numThisGenParams={NumThisGenParams},tailness={Tailness},apps={Apps})", cenv, allocLocal, numThisGenParams, tailness, apps)
    // the apps, and the loaders are used to load them back on.
    let rec unwind apps =
        capturingLogger.LogDebug(">>> Entering unwind(apps={Apps})", apps)
        match apps with
            capturingLogger.LogDebug("<<< Exiting unwind(apps={Apps})", apps)
        | Apps_tyapp(actual, rest) ->
            let rest = instAppsAux varCount [ actual ] rest
            let storers, loaders = unwind rest
            [] :: storers, [] :: loaders
        | Apps_app(arg, rest) ->
            let storers, loaders = unwind rest

            let argStorers, argLoaders =
                capturingLogger.LogDebug(">>> Entering argStorers(argLoaders={ArgLoaders})", argLoaders)
                let locn = allocLocal arg
                capturingLogger.LogDebug("<<< Exiting argStorers(argLoaders={ArgLoaders})", argLoaders)
                [ mkStloc locn ], [ mkLdloc locn ]

            argStorers :: storers, argLoaders :: loaders
        | Apps_done _ -> [], []

    let rec computePreCall fst n rest (loaders: ILInstr list) =
        capturingLogger.LogDebug(">>> Entering computePreCall(fst={Fst},n={N},rest={Rest},loaders={Loaders})", fst, n, rest, loaders)
        if fst then
            capturingLogger.LogDebug("<<< Exiting computePreCall(fst={Fst},n={N},rest={Rest},loaders={Loaders})", fst, n, rest, loaders)
            let storers, (loaders2: ILInstr list list) = unwind rest
            (List.rev (List.concat storers): ILInstr list), List.concat loaders2
        else
            stripUpTo
                n
                (function
                | _x :: _y -> true
                | _ -> false)
                (function
                | x :: y -> (x, y)
                | _ -> failwith "no!")
                loaders

    let rec buildApp fst loaders apps =
        capturingLogger.LogDebug(">>> Entering buildApp(fst={Fst},loaders={Loaders},apps={Apps})", fst, loaders, apps)
        // Strip off one valid indirect call.  [fst] indicates if this is the
        // first indirect call we're making. The code below makes use of the
        // fact that term and type applications are never currently mixed for
        // direct calls.
        match stripSupportedIndirectCall apps with
            capturingLogger.LogDebug("<<< Exiting buildApp(fst={Fst},loaders={Loaders},apps={Apps})", fst, loaders, apps)
        // Type applications: REVIEW: get rid of curried tyapps - just tuple them
        | tyargs, [], _ when not (isNil tyargs) ->
            // strip again, instantiating as we go.  we could do this while we count.
            let revInstTyArgs, rest' =
                capturingLogger.LogDebug(">>> Entering revInstTyArgs()")
                (([], apps), tyargs)
                ||> List.fold (fun (revArgsSoFar, cs) _ ->
                    let actual, rest' = destTyFuncApp cs
                    let rest'' = instAppsAux varCount [ actual ] rest'
                    capturingLogger.LogDebug("<<< Exiting revInstTyArgs()")
                    ((actual :: revArgsSoFar), rest''))

            let instTyargs = List.rev revInstTyArgs
            let precall, loaders' = computePreCall fst 0 rest' loaders
            let doTailCall = andTailness tailness false

            let instrs1 =
                precall
                @ [
                    I_callvirt(
                        doTailCall,
                        (mkILInstanceMethSpecInTy (cenv.mkILTyFuncTy, "Specialize", [], cenv.ilg.typ_Object, instTyargs)),
                        None
                    capturingLogger.LogDebug(">>> Entering instrs1()")
                    capturingLogger.LogDebug("<<< Exiting instrs1()")
                    )
                ]

            let instrs1 =
                // TyFunc are represented as Specialize<_> methods returning an object.
                // For value types, recover result via unbox and load.
                // For reference types, recover via cast.
                let rtnTy = mkTyOfApps cenv rest'
                capturingLogger.LogDebug("instrs1(): rtnTy → {RtnTy}", rtnTy)
                instrs1 @ [ I_unbox_any rtnTy ]

            if doTailCall = Tailcall then
                instrs1
            else
                instrs1 @ buildApp false loaders' rest'

        // Term applications
        | [], args, rest when not (isNil args) ->
            let precall, loaders' = computePreCall fst args.Length rest loaders

            let isLast =
                capturingLogger.LogDebug(">>> Entering isLast()")
                (match rest with
                 | Apps_done _ ->
                   capturingLogger.LogDebug("<<< Exiting isLast()")
                   true
                 | _ -> false)

            let rty = mkTyOfApps cenv rest
            let doTailCall = andTailness tailness isLast

            let preCallBlock = precall

            if doTailCall = Tailcall then
                let callBlock = mkCallBlockForMultiValueApp cenv doTailCall (args, rty)
                preCallBlock @ callBlock
            else
                let callBlock = mkCallBlockForMultiValueApp cenv doTailCall (args, rty)
                let restBlock = buildApp false loaders' rest
                preCallBlock @ callBlock @ restBlock

        | [], [], Apps_done _rty -> []
        | _ -> failwith "*** Error: internal error: unknown indirect calling convention returned by stripSupportedIndirectCall"

    buildApp true [] apps

// Fix up I_ret instruction. Generalise to selected instr. Remove tailcalls.
let convReturnInstr ty instr =
    capturingLogger.LogDebug(">>> Entering convReturnInstr(ty={Ty},instr={Instr})", ty, instr)
    match instr with
        capturingLogger.LogDebug("<<< Exiting convReturnInstr(ty={Ty},instr={Instr})", ty, instr)
    | I_ret -> [ I_box ty; I_ret ]
    | I_call(_, mspec, varargs) -> [ I_call(Normalcall, mspec, varargs) ]
    | I_callvirt(_, mspec, varargs) -> [ I_callvirt(Normalcall, mspec, varargs) ]
    | I_callconstraint(callvirt, _, ty, mspec, varargs) -> [ I_callconstraint(callvirt, Normalcall, ty, mspec, varargs) ]
    | I_calli(_, csig, varargs) -> [ I_calli(Normalcall, csig, varargs) ]
    | _ -> [ instr ]

let convILMethodBody (thisClo, boxReturnTy) (il: ILMethodBody) =
    capturingLogger.LogDebug(">>> Entering convILMethodBody(thisClo={ThisClo})", thisClo)
    // This increase in maxstack is historical, though it's harmless
    let newMax =
        capturingLogger.LogDebug(">>> Entering newMax()")
        match thisClo with
            capturingLogger.LogDebug("<<< Exiting newMax()")
        | Some _ -> il.MaxStack + 2
        | None -> il.MaxStack

    let code = il.Code
    // Box before returning? e.g. in the case of a TyFunc returning a struct, which
    // compiles to a Specialise<_> method returning an object
    let code =
        match boxReturnTy with
        | None -> code
        | Some ty -> morphILInstrsInILCode (convReturnInstr ty) code

    { il with
        capturingLogger.LogDebug(">>> Entering code()")
        MaxStack = newMax
        capturingLogger.LogDebug("<<< Exiting code()")
        Code = code
    }

let convMethodBody thisClo =
    capturingLogger.LogDebug(">>> Entering convMethodBody(thisClo={ThisClo})", thisClo)
    function
        capturingLogger.LogDebug("<<< Exiting convMethodBody(thisClo={ThisClo})", thisClo)
    | MethodBody.IL il ->
        let convil = convILMethodBody (thisClo, None) il.Value
        capturingLogger.LogDebug("convMethodBody(thisClo={ThisClo}): convil → {Convil}", thisClo, convil)
        MethodBody.IL(notlazy convil)
    | x -> x

let convMethodDef thisClo (md: ILMethodDef) =
    capturingLogger.LogDebug(">>> Entering convMethodDef(thisClo={ThisClo},md={Md})", thisClo, md)
    let b' = convMethodBody thisClo md.Body
    capturingLogger.LogDebug("<<< Exiting convMethodDef(thisClo={ThisClo},md={Md})", thisClo, md)
    md.With(body = notlazy b')

// --------------------------------------------------------------------
// Make fields for free variables of a type abstraction.
//   REVIEW: change type abstractions to use other closure mechanisms.
// --------------------------------------------------------------------

let mkILFreeVarForParam (p: ILParameter) =
    let nm =
        (match p.Name with
         | Some x -> x
         | None -> failwith "closure parameters must be given names")

    mkILFreeVar (nm, false, p.Type)

let mkILLocalForFreeVar (p: IlxClosureFreeVar) = mkILLocal p.fvType None

let mkILCloFldSpecs _cenv flds =
    flds |> Array.map (fun fv -> (fv.fvName, fv.fvType)) |> Array.toList

let mkILCloFldDefs cenv flds =
    flds
    |> Array.toList
    |> List.map (fun fv ->
        let fdef = mkILInstanceField (fv.fvName, fv.fvType, None, ILMemberAccess.Public)

        if fv.fvCompilerGenerated then
            fdef |> cenv.addFieldNeverAttrs |> cenv.addFieldGeneratedAttrs
        else
            fdef)

// --------------------------------------------------------------------
// Convert a closure.  Split and chop if there are too many arguments,
// otherwise build the appropriate kind of thing depending on whether
// it's a type abstraction or a term abstraction.
// --------------------------------------------------------------------

let rec convIlxClosureDef cenv encl (td: ILTypeDef) clo =
    let newTypeDefs =

        // the following are shared between cases 1 && 2
        let nowFields = clo.cloFreeVars
        let nowTypeRef = mkILNestedTyRef (ILScopeRef.Local, encl, td.Name)
        let nowTy = mkILFormalBoxedTy nowTypeRef td.GenericParams
        let nowCloRef = IlxClosureRef(nowTypeRef, clo.cloStructure, nowFields)
        let nowCloSpec = mkILFormalCloRef td.GenericParams nowCloRef clo.cloUseStaticField
        let nowMethods = List.map (convMethodDef (Some nowCloSpec)) (td.Methods.AsList())
        let ilCloCode = clo.cloCode.Value
        let cloDebugRange = ilCloCode.DebugRange
        let cloImports = ilCloCode.DebugImports

        let tyargsl, tmargsl, laterStruct = stripSupportedAbstraction clo.cloStructure

        // Adjust all the argument and environment accesses
        let rewriteCodeToAccessArgsFromEnv laterCloSpec (argToFreeVarMap: (int * IlxClosureFreeVar) list) =
            let il = clo.cloCode.Value
            let numLocals = il.Locals.Length

            let rewriteInstrToAccessArgsFromEnv instr =
                let fixupArg mkEnv mkArg n =
                    let rec findMatchingArg l c =
                        match l with
                        | (m, _) :: t -> if n = m then mkEnv c else findMatchingArg t (c + 1)
                        | [] -> mkArg (n - argToFreeVarMap.Length + 1)

                    findMatchingArg argToFreeVarMap 0

                match instr with
                | I_ldarg n -> fixupArg (fun x -> [ mkLdloc (uint16 (x + numLocals)) ]) (fun x -> [ mkLdarg (uint16 x) ]) (int n)
                | I_starg n -> fixupArg (fun x -> [ mkStloc (uint16 (x + numLocals)) ]) (fun x -> [ I_starg(uint16 x) ]) (int n)
                | I_ldarga n -> fixupArg (fun x -> [ I_ldloca(uint16 (x + numLocals)) ]) (fun x -> [ I_ldarga(uint16 x) ]) (int n)
                | i -> [ i ]

            let mainCode = morphILInstrsInILCode rewriteInstrToAccessArgsFromEnv il.Code

            let ldenvCode =
                argToFreeVarMap
                |> List.mapi (fun n (_, fv) ->
                  capturingLogger.LogDebug(">>> Entering ldenvCode()")
                  capturingLogger.LogDebug("<<< Exiting ldenvCode()")
                  mkLdFreeVar laterCloSpec fv @ [ mkStloc (uint16 (n + numLocals)) ])
                |> List.concat

            let code = prependInstrsToCode ldenvCode mainCode

            { il with
                Code = code
                Locals = il.Locals @ (List.map (snd >> mkILLocalForFreeVar) argToFreeVarMap)
                // maxstack may increase by 1 due to environment loads
                MaxStack = il.MaxStack + 1
            }

        match tyargsl, tmargsl, laterStruct with
        // CASE 1 - Type abstraction
        | _ :: _, [], _ ->
            let nowReturnTy = (mkTyOfLambdas cenv laterStruct)

            // Both Specialize<> and the T-suffixed closure type must be unconstrained (#14492).
            let unconstrainedGenParams = tyargsl |> List.map stripILGenericParamConstraints

            // CASE 1a. Split a type abstraction.
            // Adjust all the argument and environment accesses
            // Actually that special to do here in the type abstraction case
            // nb. should combine the term and type abstraction cases for
            // to allow for term and type variables to be mixed in a single
            // application.
            if
                (match laterStruct with
                 | Lambdas_return _ -> false
                 | _ -> true)
            then

                let nowStruct =
                    List.foldBack (fun x y -> Lambdas_forall(x, y)) tyargsl (Lambdas_return nowReturnTy)

                let laterTypeName = td.Name + "T"
                let laterTypeRef = mkILNestedTyRef (ILScopeRef.Local, encl, laterTypeName)
                let laterGenericParams = td.GenericParams @ unconstrainedGenParams

                let selfFreeVar =
                    let baseName = CompilerGeneratedName("self" + string nowFields.Length)
                    let existingNames = nowFields |> Array.map (fun fv -> fv.fvName) |> Set.ofArray
                    mkILFreeVar (ChooseUniqueName baseName existingNames, true, nowCloSpec.ILType)

                let laterFields = Array.append nowFields [| selfFreeVar |]
                let laterCloRef = IlxClosureRef(laterTypeRef, laterStruct, laterFields)
                let laterCloSpec = mkILFormalCloRef laterGenericParams laterCloRef false

                let laterCode = rewriteCodeToAccessArgsFromEnv laterCloSpec [ (0, selfFreeVar) ]

                let laterTypeDefs =
                    convIlxClosureDef
                        cenv
                        encl
                        (td.With(genericParams = laterGenericParams, name = laterTypeName, methods = emptyILMethods, fields = emptyILFields))
                        { clo with
                            capturingLogger.LogDebug(">>> Entering laterTypeDefs()")
                            capturingLogger.LogDebug("laterTypeDefs(): cloStructure → {CloStructure}", cloStructure)
                            capturingLogger.LogDebug("laterTypeDefs(): cloFreeVars → {CloFreeVars}", cloFreeVars)
                            capturingLogger.LogDebug("laterTypeDefs(): cloCode → {CloCode}", cloCode)
                            cloStructure = laterStruct
                            capturingLogger.LogDebug("<<< Exiting laterTypeDefs()")
                            cloFreeVars = laterFields
                            cloCode = notlazy laterCode
                        }

                // This is the code which will get called when then "now"
                // arguments get applied. Convert it with the information
                // that it is the code for a closure...
                let nowInstrs =
                    // Load up the environment, including self...
                    [
                        for fld in nowFields do
                            yield! mkLdFreeVar nowCloSpec fld
                        mkLdarg0
                        // Make the instance of the delegated closure && return it.
                        // This passes the method type params. as class type params.
                        I_newobj(laterCloSpec.Constructor, None)
                    ]

                let nowCode =
                    mkILMethodBody (false, [], nowFields.Length + 1, nonBranchingInstrsToCode nowInstrs, cloDebugRange, cloImports)

                let nowTypeDefs =
                    convIlxClosureDef
                        cenv
                        encl
                        td
                        { clo with
                            capturingLogger.LogDebug(">>> Entering nowTypeDefs()")
                            capturingLogger.LogDebug("nowTypeDefs(): cloStructure → {CloStructure}", cloStructure)
                            capturingLogger.LogDebug("nowTypeDefs(): cloCode → {CloCode}", cloCode)
                            cloStructure = nowStruct
                            capturingLogger.LogDebug("<<< Exiting nowTypeDefs()")
                            cloCode = notlazy nowCode
                        }

                let nowTypeDefs = nowTypeDefs |> List.map (addMethodGeneratedAttrsToTypeDef cenv)

                nowTypeDefs @ laterTypeDefs
            else
                // CASE 1b. Build a type application.
                let boxReturnTy = Some nowReturnTy (* box prior to all I_ret *)

                let convil = convILMethodBody (Some nowCloSpec, boxReturnTy) clo.cloCode.Value

                let nowApplyMethDef =
                    mkILGenericVirtualMethod (
                        "Specialize",
                        ILCallingConv.Instance,
                        ILMemberAccess.Public,
                        unconstrainedGenParams,
                        [],
                        mkILReturn cenv.ilg.typ_Object,
                        MethodBody.IL(notlazy convil)
                    )

                let ctorMethodDef =
                    mkILStorageCtor (
                        [ mkLdarg0; mkNormalCall (mkILCtorMethSpecForTy (cenv.mkILTyFuncTy, [])) ],
                        nowTy,
                        mkILCloFldSpecs cenv nowFields |> List.map (fun (name, t) -> (name, t, [])),
                        ILMemberAccess.Assembly,
                        None,
                        None
                    )
                    |> cenv.addMethodGeneratedAttrs

                let cloTypeDef =
                    ILTypeDef(
                        name = td.Name,
                        genericParams = td.GenericParams,
                        attributes = td.Attributes,
                        implements = [],
                        nestedTypes = emptyILTypeDefs,
                        layout = ILTypeDefLayout.Auto,
                        extends = Some cenv.mkILTyFuncTy,
                        methods = mkILMethods (ctorMethodDef :: nowApplyMethDef :: nowMethods),
                        fields = mkILFields (mkILCloFldDefs cenv nowFields @ td.Fields.AsList()),
                        customAttrs = emptyILCustomAttrsStored,
                        methodImpls = emptyILMethodImpls,
                        properties = emptyILProperties,
                        events = emptyILEvents,
                        securityDecls = emptyILSecurityDecls
                    )
                        .WithSpecialName(false)
                        .WithImport(false)
                        .WithHasSecurity(false)
                        .WithAbstract(false)
                        .WithSealed(true)
                        .WithInitSemantics(ILTypeInit.BeforeField)
                        .WithEncoding(ILDefaultPInvokeEncoding.Ansi)

                [ cloTypeDef ]

        // CASE 2 - Term abstraction
        | [], (_ :: _ as nowParams), _ ->
            let nowReturnTy = mkTyOfLambdas cenv laterStruct

            // CASE 2a - Too Many Term Arguments or Remaining Type arguments - Split the Closure Class in Two
            if
                (match laterStruct with
                 | Lambdas_return _ -> false
                 | _ -> true)
            then
                let nowStruct =
                    List.foldBack (fun l r -> Lambdas_lambda(l, r)) nowParams (Lambdas_return nowReturnTy)

                let laterTypeName = td.Name + "D"
                let laterTypeRef = mkILNestedTyRef (ILScopeRef.Local, encl, laterTypeName)
                let laterGenericParams = td.GenericParams
                // Number each argument left-to-right, adding one to account for the "this" pointer
                let selfFreeVar =
                    let baseName = CompilerGeneratedName "self"
                    let existingNames = nowFields |> Array.map (fun fv -> fv.fvName) |> Set.ofArray
                    mkILFreeVar (ChooseUniqueName baseName existingNames, true, nowCloSpec.ILType)

                let argToFreeVarMap =
                    (0, selfFreeVar)
                    :: (nowParams |> List.mapi (fun i p -> i + 1, mkILFreeVarForParam p))

                let laterFreeVars = argToFreeVarMap |> List.map snd |> List.toArray
                let laterFields = Array.append nowFields laterFreeVars
                let laterCloRef = IlxClosureRef(laterTypeRef, laterStruct, laterFields)
                let laterCloSpec = mkILFormalCloRef laterGenericParams laterCloRef false

                let nowInstrs =
                    [ // Load up the environment
                        for nowField in nowFields do
                            yield! mkLdFreeVar nowCloSpec nowField
                        // Load up all the arguments (including self), which become free variables in the delegated closure
                        for n, _ in argToFreeVarMap do
                            mkLdarg (uint16 n)
                        // Make the instance of the delegated closure && return it.
                        I_newobj(laterCloSpec.Constructor, None)
                    ]

                // This is the code which will first get called.
                let nowCode =
                    mkILMethodBody (
                        false,
                        [],
                        argToFreeVarMap.Length + nowFields.Length,
                        nonBranchingInstrsToCode nowInstrs,
                        cloDebugRange,
                        cloImports
                    )

                let nowTypeDefs =
                    convIlxClosureDef
                        cenv
                        encl
                        td
                        { clo with
                            cloStructure = nowStruct
                            cloCode = notlazy nowCode
                        }

                let laterCode = rewriteCodeToAccessArgsFromEnv laterCloSpec argToFreeVarMap

                let laterTypeDefs =
                    convIlxClosureDef
                        cenv
                        encl
                        (td.With(genericParams = laterGenericParams, name = laterTypeName, methods = emptyILMethods, fields = emptyILFields))
                        { clo with
                            cloStructure = laterStruct
                            cloFreeVars = laterFields
                            cloCode = notlazy laterCode
                        }

                // add 'compiler generated' to all the methods in the 'now' classes
                let nowTypeDefs = nowTypeDefs |> List.map (addMethodGeneratedAttrsToTypeDef cenv)

                nowTypeDefs @ laterTypeDefs

            else
                // CASE 2b - Build an Invoke method

                let fixedNowParams =
                    nowParams
                    |> List.map (fun (p: ILParameter) ->
                        { p with
                            capturingLogger.LogDebug(">>> Entering fixedNowParams()")
                            capturingLogger.LogDebug("fixedNowParams(): Type → {Type}", Type)
                            capturingLogger.LogDebug("<<< Exiting fixedNowParams()")
                            Type = fixVoidPtrForGenericArg cenv.ilg p.Type
                        })

                let fixedNowReturnTy = fixVoidPtrForGenericArg cenv.ilg nowReturnTy

                let nowEnvParentClass =
                    typ_Func cenv (typesOfILParams fixedNowParams) fixedNowReturnTy

                let cloTypeDef =
                    let convil = convILMethodBody (Some nowCloSpec, None) clo.cloCode.Value

                    let nowApplyMethDef =
                        mkILNonGenericVirtualInstanceMethod (
                            "Invoke",
                            ILMemberAccess.Public,
                            fixedNowParams,
                            mkILReturn fixedNowReturnTy,
                            MethodBody.IL(notlazy convil)
                        )

                    let ctorMethodDef =
                        mkILStorageCtor (
                            [ mkLdarg0; mkNormalCall (mkILCtorMethSpecForTy (nowEnvParentClass, [])) ],
                            nowTy,
                            mkILCloFldSpecs cenv nowFields |> List.map (fun (name, t) -> (name, t, [])),
                            ILMemberAccess.Assembly,
                            None,
                            cloImports
                        )
                        |> cenv.addMethodGeneratedAttrs

                    ILTypeDef(
                        name = td.Name,
                        genericParams = td.GenericParams,
                        attributes = td.Attributes,
                        implements = [],
                        layout = ILTypeDefLayout.Auto,
                        nestedTypes = emptyILTypeDefs,
                        extends = Some nowEnvParentClass,
                        methods = mkILMethods (ctorMethodDef :: nowApplyMethDef :: nowMethods),
                        fields = mkILFields (mkILCloFldDefs cenv nowFields @ td.Fields.AsList()),
                        customAttrs = emptyILCustomAttrsStored,
                        methodImpls = emptyILMethodImpls,
                        properties = emptyILProperties,
                        events = emptyILEvents,
                        securityDecls = emptyILSecurityDecls
                    )
                        .WithHasSecurity(false)
                        .WithSpecialName(false)
                        .WithAbstract(false)
                        .WithImport(false)
                        .WithEncoding(ILDefaultPInvokeEncoding.Ansi)
                        .WithSealed(true)
                        .WithInitSemantics(ILTypeInit.BeforeField)

                [ cloTypeDef ]

        | [], [], Lambdas_return _ ->

            // No code is being declared: just bake a (mutable) environment
            let cloCodeR =
                match td.Extends.Value with
                | None -> (mkILNonGenericEmptyCtor (cenv.ilg.typ_Object, None, cloImports)).MethodBody
                | Some _ -> convILMethodBody (Some nowCloSpec, None) clo.cloCode.Value

            let ctorMethodDef =
                let flds = (mkILCloFldSpecs cenv nowFields)

                mkILCtor (
                    ILMemberAccess.Public,
                    List.map mkILParamNamed flds,
                    mkMethodBody (
                        cloCodeR.IsZeroInit,
                        cloCodeR.Locals,
                        cloCodeR.MaxStack,
                        prependInstrsToCode
                            (List.concat (
                                List.mapi
                                    (fun n (nm, ty) ->
                                        [
                                            mkLdarg0
                                            mkLdarg (uint16 (n + 1))
                                            mkNormalStfld (mkILFieldSpecInTy (nowTy, nm, ty))
                                        ])
                                    flds
                            ))
                            cloCodeR.Code,
                        None,
                        None
                    )
                )

            let cloTypeDef =
                td.With(
                    implements = td.Implements,
                    extends =
                        (match td.Extends.Value with
                         | None -> Some cenv.ilg.typ_Object |> notlazy
                         | _ -> td.Extends),
                    name = td.Name,
                    genericParams = td.GenericParams,
                    methods = mkILMethods (ctorMethodDef :: nowMethods),
                    fields = mkILFields (mkILCloFldDefs cenv nowFields @ td.Fields.AsList())
                )

            [ cloTypeDef ]

        | a, b, _ ->
            failwith (
                "Unexpected unsupported abstraction sequence, #tyabs = "
                + string a.Length
                + ", #tmabs = "
                + string b.Length
            )

    newTypeDefs
