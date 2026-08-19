// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module internal FSharp.Compiler.AbstractIL.Morphs

open System.Collections.Generic
open Internal.Utilities.Library
open FSharp.Compiler.AbstractIL.IL

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
let mutable morphCustomAttributeData = false

let enableMorphCustomAttributeData () = morphCustomAttributeData <- true

let disableMorphCustomAttributeData () = morphCustomAttributeData <- false

let code_instr2instr f (code: ILCode) =
    capturingLogger.LogDebug(">>> Entering code_instr2instr(f={F},code={Code})", f, code)
    { code with
        capturingLogger.LogDebug("code_instr2instr(f={F},code={Code}): Instrs → {Instrs}", f, code, Instrs)
        capturingLogger.LogDebug("<<< Exiting code_instr2instr(f={F},code={Code})", f, code)
        Instrs = Array.map f code.Instrs
    }

let code_instr2instrs f (code: ILCode) =
    capturingLogger.LogDebug(">>> Entering code_instr2instrs(f={F},code={Code})", f, code)
    let instrs = code.Instrs
    let codebuf = ResizeArray()
    capturingLogger.LogDebug("code_instr2instrs(f={F},code={Code}): codebuf → {Codebuf}", f, code, codebuf)
    let adjust = Dictionary()
    capturingLogger.LogDebug("code_instr2instrs(f={F},code={Code}): adjust → {Adjust}", f, code, adjust)
    let mutable old = 0
    let mutable nw = 0

    for instr in instrs do
        adjust[old] <- nw
        let instrs: _ list = f instr

        for instr2 in instrs do
            codebuf.Add instr2
            nw <- nw + 1

        capturingLogger.LogDebug("<<< Exiting code_instr2instrs(f={F},code={Code})", f, code)
        old <- old + 1

    adjust[old] <- nw

    let labels =
        capturingLogger.LogDebug(">>> Entering labels()")
        let dict = Dictionary.newWithSize (code.Labels.Count * 2) // Decrease chance of collisions by oversizing the hashtable

        capturingLogger.LogDebug("labels(): dict → {Dict}", dict)
        for kvp in code.Labels do
            capturingLogger.LogDebug("<<< Exiting labels()")
            dict.Add(kvp.Key, adjust[kvp.Value])

        dict

    { code with
        Instrs = codebuf.ToArray()
        Labels = labels
    }

let code_instr2instr_ty2ty (finstr, fTy) (code: ILCode) =
    let codeR = code_instr2instr finstr code

    let exnSpecsR =
        [
            for exnSpec in codeR.Exceptions do
                let clause =
                    match exnSpec.Clause with
                    | ILExceptionClause.TypeCatch(ilTy, b) -> ILExceptionClause.TypeCatch(fTy ilTy, b)
                    | cl -> cl

                { exnSpec with Clause = clause }
        ]

    { codeR with Exceptions = exnSpecsR }

// --------------------------------------------------------------------
// Standard morphisms - mapping types etc.
// --------------------------------------------------------------------

let rec morphILTypeRefsInILType f x =
    match x with
    | ILType.Ptr t -> ILType.Ptr(morphILTypeRefsInILType f t)
    | ILType.FunctionPointer x ->
        ILType.FunctionPointer
            { x with
                capturingLogger.LogDebug(">>> Entering morphILTypeRefsInILType(f={F},x={X})", f, x)
                capturingLogger.LogDebug("morphILTypeRefsInILType(f={F},x={X}): ArgTypes → {ArgTypes}", f, x, ArgTypes)
                capturingLogger.LogDebug("morphILTypeRefsInILType(f={F},x={X}): ReturnType → {ReturnType}", f, x, ReturnType)
                ArgTypes = List.map (morphILTypeRefsInILType f) x.ArgTypes
                capturingLogger.LogDebug("<<< Exiting morphILTypeRefsInILType(f={F},x={X})", f, x)
                ReturnType = morphILTypeRefsInILType f x.ReturnType
            }
    | ILType.Byref t -> ILType.Byref(morphILTypeRefsInILType f t)
    | ILType.Boxed cr -> mkILBoxedType (tspec_tref2tref f cr)
    | ILType.Value ir -> ILType.Value(tspec_tref2tref f ir)
    | ILType.Array(s, ty) -> ILType.Array(s, morphILTypeRefsInILType f ty)
    | ILType.TypeVar v -> ILType.TypeVar v
    | ILType.Modified(req, tref, ty) -> ILType.Modified(req, f tref, morphILTypeRefsInILType f ty)
    | ILType.Void -> ILType.Void

and tspec_tref2tref f (tspec: ILTypeSpec) =
    mkILTySpec (f tspec.TypeRef, List.map (morphILTypeRefsInILType f) tspec.GenericArgs)

let rec ty_scoref2scoref_tyvar2ty (_fscope, fTyvar as fs) ty =
    capturingLogger.LogDebug(">>> Entering ty_scoref2scoref_tyvar2ty(_fscope={_fscope},fTyvar={FTyvar})", _fscope, fTyvar)
    match ty with
        capturingLogger.LogDebug("<<< Exiting ty_scoref2scoref_tyvar2ty(_fscope={_fscope},fTyvar={FTyvar})", _fscope, fTyvar)
    | ILType.Ptr elemTy -> ILType.Ptr(ty_scoref2scoref_tyvar2ty fs elemTy)
    | ILType.FunctionPointer callsig -> ILType.FunctionPointer(callsig_scoref2scoref_tyvar2ty fs callsig)
    | ILType.Byref elemTy -> ILType.Byref(ty_scoref2scoref_tyvar2ty fs elemTy)
    | ILType.Boxed tspec -> mkILBoxedType (tspec_scoref2scoref_tyvar2ty fs tspec)
    | ILType.Value tspec -> ILType.Value(tspec_scoref2scoref_tyvar2ty fs tspec)
    | ILType.Array(shape, elemTy) -> ILType.Array(shape, ty_scoref2scoref_tyvar2ty fs elemTy)
    | ILType.TypeVar idx -> fTyvar idx
    | x -> x

and tspec_scoref2scoref_tyvar2ty fs (x: ILTypeSpec) =
    ILTypeSpec.Create(morphILScopeRefsInILTypeRef (fst fs) x.TypeRef, tys_scoref2scoref_tyvar2ty fs x.GenericArgs)

and callsig_scoref2scoref_tyvar2ty f x =
    { x with
        ArgTypes = List.map (ty_scoref2scoref_tyvar2ty f) x.ArgTypes
        ReturnType = ty_scoref2scoref_tyvar2ty f x.ReturnType
    }

and tys_scoref2scoref_tyvar2ty f i =
    List.map (ty_scoref2scoref_tyvar2ty f) i

and morphILScopeRefsInILTypeRef fscope (tref: ILTypeRef) =
    ILTypeRef.Create(scope = fscope tref.Scope, enclosing = tref.Enclosing, name = tref.Name)

let callsig_ty2ty f (callsig: ILCallingSignature) =
    capturingLogger.LogDebug(">>> Entering callsig_ty2ty(f={F},callsig={Callsig})", f, callsig)
    {
        CallingConv = callsig.CallingConv
        ArgTypes = List.map f callsig.ArgTypes
        capturingLogger.LogDebug("callsig_ty2ty(f={F},callsig={Callsig}): CallingConv → {CallingConv}", f, callsig, CallingConv)
        capturingLogger.LogDebug("callsig_ty2ty(f={F},callsig={Callsig}): ReturnType → {ReturnType}", f, callsig, ReturnType)
        capturingLogger.LogDebug("callsig_ty2ty(f={F},callsig={Callsig}): ArgTypes → {ArgTypes}", f, callsig, ArgTypes)
        capturingLogger.LogDebug("<<< Exiting callsig_ty2ty(f={F},callsig={Callsig})", f, callsig)
        ReturnType = f callsig.ReturnType
    }

let gparam_ty2ty f gf =
    { gf with
        capturingLogger.LogDebug(">>> Entering gparam_ty2ty(f={F},gf={Gf})", f, gf)
        capturingLogger.LogDebug("gparam_ty2ty(f={F},gf={Gf}): Constraints → {Constraints}", f, gf, Constraints)
        capturingLogger.LogDebug("<<< Exiting gparam_ty2ty(f={F},gf={Gf})", f, gf)
        Constraints = List.map f gf.Constraints
    }

let gparams_ty2ty f gfs = List.map (gparam_ty2ty f) gfs
let tys_ty2ty (f: ILType -> ILType) x = List.map f x

let mref_ty2ty (f: ILType -> ILType) (x: ILMethodRef) =
    capturingLogger.LogDebug(">>> Entering mref_ty2ty(f={F})", f)
    ILMethodRef.Create(
        enclosingTypeRef = (f (mkILBoxedType (mkILNonGenericTySpec x.DeclaringTypeRef))).TypeRef,
        callingConv = x.CallingConv,
        name = x.Name,
        genericArity = x.GenericArity,
        argTypes = List.map f x.ArgTypes,
        capturingLogger.LogDebug("mref_ty2ty(f={F}): argTypes → {ArgTypes}", f, argTypes)
        capturingLogger.LogDebug("mref_ty2ty(f={F}): name → {Name}", f, name)
        capturingLogger.LogDebug("mref_ty2ty(f={F}): callingConv → {CallingConv}", f, callingConv)
        capturingLogger.LogDebug("mref_ty2ty(f={F}): returnType → {ReturnType}", f, returnType)
        capturingLogger.LogDebug("mref_ty2ty(f={F}): genericArity → {GenericArity}", f, genericArity)
        capturingLogger.LogDebug("mref_ty2ty(f={F}): enclosingTypeRef → {EnclosingTypeRef}", f, enclosingTypeRef)
        capturingLogger.LogDebug("<<< Exiting mref_ty2ty(f={F})", f)
        returnType = f x.ReturnType
    )

type formal_scopeCtxt = Choice<ILMethodSpec, ILFieldSpec>

let mspec_ty2ty ((factualTy: ILType -> ILType, fformalTy: formal_scopeCtxt -> ILType -> ILType)) (x: ILMethodSpec) =
    mkILMethSpecForMethRefInTy (
        mref_ty2ty (fformalTy (Choice1Of2 x)) x.MethodRef,
        factualTy x.DeclaringType,
        capturingLogger.LogDebug(">>> Entering mspec_ty2ty(fformalTy={FformalTy})", fformalTy)
        capturingLogger.LogDebug("<<< Exiting mspec_ty2ty(fformalTy={FformalTy})", fformalTy)
        tys_ty2ty factualTy x.GenericArgs
    )

let fref_ty2ty (f: ILType -> ILType) fref =
    capturingLogger.LogDebug(">>> Entering fref_ty2ty(f={F})", f)
    { fref with
        DeclaringTypeRef = (f (mkILBoxedType (mkILNonGenericTySpec fref.DeclaringTypeRef))).TypeRef
        capturingLogger.LogDebug("fref_ty2ty(f={F}): Type → {Type}", f, Type)
        capturingLogger.LogDebug("fref_ty2ty(f={F}): DeclaringTypeRef → {DeclaringTypeRef}", f, DeclaringTypeRef)
        capturingLogger.LogDebug("<<< Exiting fref_ty2ty(f={F})", f)
        Type = f fref.Type
    }

let fspec_ty2ty ((factualTy, fformalTy: formal_scopeCtxt -> ILType -> ILType)) fspec =
    {
    capturingLogger.LogDebug(">>> Entering fspec_ty2ty(fformalTy={FformalTy})", fformalTy)
        FieldRef = fref_ty2ty (fformalTy (Choice2Of2 fspec)) fspec.FieldRef
        capturingLogger.LogDebug("fspec_ty2ty(fformalTy={FformalTy}): FieldRef → {FieldRef}", fformalTy, FieldRef)
        capturingLogger.LogDebug("fspec_ty2ty(fformalTy={FformalTy}): DeclaringType → {DeclaringType}", fformalTy, DeclaringType)
        capturingLogger.LogDebug("<<< Exiting fspec_ty2ty(fformalTy={FformalTy})", fformalTy)
        DeclaringType = factualTy fspec.DeclaringType
    }

let rec celem_ty2ty f celem =
    match celem with
        capturingLogger.LogDebug(">>> Entering celem_ty2ty(f={F},celem={Celem})", f, celem)
    | ILAttribElem.Type(Some ty) ->
      capturingLogger.LogDebug("<<< Exiting celem_ty2ty(f={F},celem={Celem})", f, celem)
      ILAttribElem.Type(Some(f ty))
    | ILAttribElem.TypeRef(Some tref) -> ILAttribElem.TypeRef(Some (f (mkILBoxedType (mkILNonGenericTySpec tref))).TypeRef)
    | ILAttribElem.Array(elemTy, elems) -> ILAttribElem.Array(f elemTy, List.map (celem_ty2ty f) elems)
    | ILAttribElem.Enum(enumTy, value) -> ILAttribElem.Enum(f enumTy, celem_ty2ty f value)
    | _ -> celem

let cnamedarg_ty2ty f ((nm, ty, isProp, elem): ILAttributeNamedArg) = (nm, f ty, isProp, celem_ty2ty f elem)

let cattr_ty2ty f (c: ILAttribute) =
    capturingLogger.LogDebug(">>> Entering cattr_ty2ty(f={F},c={C})", f, c)
    let meth = mspec_ty2ty (f, (fun _ -> f)) c.Method
    // dev11 M3 defensive coding: if anything goes wrong with attribute decoding or encoding, then back out.
    capturingLogger.LogDebug("<<< Exiting cattr_ty2ty(f={F},c={C})", f, c)
    capturingLogger.LogDebug("cattr_ty2ty(f={F},c={C}): meth → {Meth}", f, c, meth)
    if morphCustomAttributeData then
        try
            let elems, namedArgs = decodeILAttribData c
            let elems = elems |> List.map (celem_ty2ty f)
            let namedArgs = namedArgs |> List.map (cnamedarg_ty2ty f)
            capturingLogger.LogDebug("cattr_ty2ty(f={F},c={C}): namedArgs → {NamedArgs}", f, c, namedArgs)
            mkILCustomAttribMethRef (meth, elems, namedArgs)
        with _ ->
            capturingLogger.LogError("Exception in cattr_ty2ty(f={F},c={C}): {Arg2}", f, c, _.Message)
            c.WithMethod(meth)
    else
        c.WithMethod(meth)

let cattrs_ty2ty f (cs: ILAttributes) =
    mkILCustomAttrs (List.map (cattr_ty2ty f) (cs.AsList()))

let fdef_ty2ty fTyInCtxt (fdef: ILFieldDef) =
    fdef.With(fieldType = fTyInCtxt fdef.FieldType, customAttrs = cattrs_ty2ty fTyInCtxt fdef.CustomAttrs)

let morphILLocal f (l: ILLocal) = { l with Type = f l.Type }

let morphILVarArgs f (varargs: ILVarArgs) = Option.map (List.map f) varargs

let morphILTypesInILInstr ((factualTy, fformalTy)) i =
    capturingLogger.LogDebug(">>> Entering morphILTypesInILInstr()")
    capturingLogger.LogDebug("morphILTypesInILInstr(): factualTy → {FactualTy}", factualTy)
    let factualTy = factualTy (Some i)
    capturingLogger.LogDebug("<<< Exiting morphILTypesInILInstr()")

    let conv_fspec fr =
        capturingLogger.LogDebug(">>> Entering conv_fspec(fr={Fr})", fr)
        fspec_ty2ty (factualTy, fformalTy (Some i)) fr

    let conv_mspec mr =
        capturingLogger.LogDebug(">>> Entering conv_mspec(mr={Mr})", mr)
        mspec_ty2ty (factualTy, fformalTy (Some i)) mr

    match i with
    | I_calli(a, mref, varargs) -> I_calli(a, callsig_ty2ty factualTy mref, morphILVarArgs factualTy varargs)
    | I_call(a, mr, varargs) -> I_call(a, conv_mspec mr, morphILVarArgs factualTy varargs)
    | I_callvirt(a, mr, varargs) -> I_callvirt(a, conv_mspec mr, morphILVarArgs factualTy varargs)
    | I_callconstraint(callvirt, a, ty, mr, varargs) ->
        I_callconstraint(callvirt, a, factualTy ty, conv_mspec mr, morphILVarArgs factualTy varargs)
    | I_newobj(mr, varargs) -> I_newobj(conv_mspec mr, morphILVarArgs factualTy varargs)
    | I_ldftn mr -> I_ldftn(conv_mspec mr)
    | I_ldvirtftn mr -> I_ldvirtftn(conv_mspec mr)
    | I_ldfld(a, b, fr) -> I_ldfld(a, b, conv_fspec fr)
    | I_ldsfld(a, fr) -> I_ldsfld(a, conv_fspec fr)
    | I_ldsflda fr -> I_ldsflda(conv_fspec fr)
    | I_ldflda fr -> I_ldflda(conv_fspec fr)
    | I_stfld(a, b, fr) -> I_stfld(a, b, conv_fspec fr)
    | I_stsfld(a, fr) -> I_stsfld(a, conv_fspec fr)
    | I_castclass ty -> I_castclass(factualTy ty)
    | I_isinst ty -> I_isinst(factualTy ty)
    | I_initobj ty -> I_initobj(factualTy ty)
    | I_cpobj ty -> I_cpobj(factualTy ty)
    | I_stobj(al, vol, ty) -> I_stobj(al, vol, factualTy ty)
    | I_ldobj(al, vol, ty) -> I_ldobj(al, vol, factualTy ty)
    | I_box ty -> I_box(factualTy ty)
    | I_unbox ty -> I_unbox(factualTy ty)
    | I_unbox_any ty -> I_unbox_any(factualTy ty)
    | I_ldelem_any(shape, ty) -> I_ldelem_any(shape, factualTy ty)
    | I_stelem_any(shape, ty) -> I_stelem_any(shape, factualTy ty)
    | I_newarr(shape, ty) -> I_newarr(shape, factualTy ty)
    | I_ldelema(ro, isNativePtr, shape, ty) -> I_ldelema(ro, isNativePtr, shape, factualTy ty)
    | I_sizeof ty -> I_sizeof(factualTy ty)
    | I_ldtoken tok ->
        match tok with
        | ILToken.ILType ty -> I_ldtoken(ILToken.ILType(factualTy ty))
        | ILToken.ILMethod mr -> I_ldtoken(ILToken.ILMethod(conv_mspec mr))
        | ILToken.ILField fr -> I_ldtoken(ILToken.ILField(conv_fspec fr))
    | x -> x

let morphILReturn f (r: ILReturn) =
    capturingLogger.LogDebug(">>> Entering morphILReturn(f={F},r={R})", f, r)
    { r with
        Type = f r.Type
        capturingLogger.LogDebug("morphILReturn(f={F},r={R}): Type → {Type}", f, r, Type)
        capturingLogger.LogDebug("morphILReturn(f={F},r={R}): CustomAttrsStored → {CustomAttrsStored}", f, r, CustomAttrsStored)
        capturingLogger.LogDebug("<<< Exiting morphILReturn(f={F},r={R})", f, r)
        CustomAttrsStored = storeILCustomAttrs (cattrs_ty2ty f r.CustomAttrs)
    }

let morphILParameter f (p: ILParameter) =
    { p with
        capturingLogger.LogDebug(">>> Entering morphILParameter(f={F},p={P})", f, p)
        Type = f p.Type
        capturingLogger.LogDebug("morphILParameter(f={F},p={P}): CustomAttrsStored → {CustomAttrsStored}", f, p, CustomAttrsStored)
        capturingLogger.LogDebug("morphILParameter(f={F},p={P}): Type → {Type}", f, p, Type)
        capturingLogger.LogDebug("<<< Exiting morphILParameter(f={F},p={P})", f, p)
        CustomAttrsStored = storeILCustomAttrs (cattrs_ty2ty f p.CustomAttrs)
    }

let morphILMethodDefs f (m: ILMethodDefs) = mkILMethods (List.map f (m.AsList()))

let morphILFieldDefs f (fdefs: ILFieldDefs) =
    capturingLogger.LogDebug(">>> Entering morphILFieldDefs(f={F},fdefs={Fdefs})", f, fdefs)
    mkILFields (List.map f (fdefs.AsList()))

let morphILTypeDefs isInKnownSet f (tdefs: ILTypeDefs) =
    capturingLogger.LogDebug(">>> Entering morphILTypeDefs(isInKnownSet={IsInKnownSet},f={F},tdefs={Tdefs})", isInKnownSet, f, tdefs)
    let filtered (tdefs: ILTypeDef array) =
        capturingLogger.LogDebug(">>> Entering filtered(tdefs={Tdefs})", tdefs)
        // The key ensures that items in the Known Set are not duplicated everything else may be.
        let mkKey (i, td: ILTypeDef) =
            capturingLogger.LogDebug(">>> Entering mkKey(i={I},td={Td})", i, td)
            if isInKnownSet td.Name then
                capturingLogger.LogDebug("<<< Exiting mkKey(i={I},td={Td})", i, td)
                struct (0, td.Name)
            else
                struct (i + 1, td.Name)

        tdefs
        |> Array.indexed
        |> Array.distinctBy mkKey
        |> Array.map (fun (_, td) -> td)

    mkILTypeDefsFromArray (Array.map f (filtered (tdefs.AsArray())))

let morphILLocals f locals = List.map (morphILLocal f) locals

let morphILDebugImport fs debugImport =
    capturingLogger.LogDebug(">>> Entering morphILDebugImport(fs={Fs},debugImport={DebugImport})", fs, debugImport)
    let _, f = fs

    capturingLogger.LogDebug("<<< Exiting morphILDebugImport(fs={Fs},debugImport={DebugImport})", fs, debugImport)
    match debugImport with
    | ILDebugImport.ImportType ty -> ILDebugImport.ImportType(f ty)
    | ILDebugImport.ImportNamespace _ns -> debugImport

let morphILDebugImports fs ilDebugImports =
    capturingLogger.LogDebug(">>> Entering morphILDebugImports(fs={Fs},ilDebugImports={IlDebugImports})", fs, ilDebugImports)
    ilDebugImports |> Array.map (morphILDebugImport fs)

let ilmbody_instr2instr_ty2ty fs (ilmbody: ILMethodBody) =
    let _, fTyInCtxt = fs

    { ilmbody with
        Code = code_instr2instr_ty2ty fs ilmbody.Code
        capturingLogger.LogDebug(">>> Entering ilmbody_instr2instr_ty2ty(fs={Fs},ilmbody={Ilmbody})", fs, ilmbody)
        capturingLogger.LogDebug("ilmbody_instr2instr_ty2ty(fs={Fs},ilmbody={Ilmbody}): Code → {Code}", fs, ilmbody, Code)
        capturingLogger.LogDebug("ilmbody_instr2instr_ty2ty(fs={Fs},ilmbody={Ilmbody}): Locals → {Locals}", fs, ilmbody, Locals)
        Locals = morphILLocals fTyInCtxt ilmbody.Locals
        capturingLogger.LogDebug("<<< Exiting ilmbody_instr2instr_ty2ty(fs={Fs},ilmbody={Ilmbody})", fs, ilmbody)
        DebugImports =
            match ilmbody.DebugImports with
            | None -> None
            | Some imports ->
                Some(
                    { imports with
                        Imports = morphILDebugImports fs imports.Imports
                    }
                capturingLogger.LogDebug("ilmbody_instr2instr_ty2ty(fs={Fs},ilmbody={Ilmbody}): Imports → {Imports}", fs, ilmbody, Imports)
                )
    }

let morphILMethodBody fMethBody (x: MethodBody) =
    capturingLogger.LogDebug(">>> Entering morphILMethodBody(fMethBody={FMethBody},x={X})", fMethBody, x)
    match x with
        capturingLogger.LogDebug("<<< Exiting morphILMethodBody(fMethBody={FMethBody},x={X})", fMethBody, x)
    | MethodBody.IL il ->
        let ilCode = fMethBody il.Value // Eager
        MethodBody.IL(InterruptibleLazy.FromValue ilCode)
    | x -> x

let ospec_ty2ty f (OverridesSpec(mref, ty)) = OverridesSpec(mref_ty2ty f mref, f ty)

let mdef_ty2ty_ilmbody2ilmbody fs (md: ILMethodDef) =
    capturingLogger.LogDebug(">>> Entering mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md})", fs, md)
    let fTyInCtxt, fMethBody = fs
    let fTyInCtxtR = fTyInCtxt (Some md)
    capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): fTyInCtxtR → {FTyInCtxtR}", fs, md, fTyInCtxtR)
    let bodyR = morphILMethodBody (fMethBody (Some md)) md.Body
    capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): bodyR → {BodyR}", fs, md, bodyR)

    capturingLogger.LogDebug("<<< Exiting mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md})", fs, md)
    md.With(
        genericParams = gparams_ty2ty fTyInCtxtR md.GenericParams,
        body = notlazy bodyR,
        parameters = List.map (morphILParameter fTyInCtxtR) md.Parameters,
        ret = morphILReturn fTyInCtxtR md.Return,
        capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): body → {Body}", fs, md, body)
        capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): ret → {Ret}", fs, md, ret)
        capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): parameters → {Parameters}", fs, md, parameters)
        capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): genericParams → {GenericParams}", fs, md, genericParams)
        capturingLogger.LogDebug("mdef_ty2ty_ilmbody2ilmbody(fs={Fs},md={Md}): customAttrs → {CustomAttrs}", fs, md, customAttrs)
        customAttrs = cattrs_ty2ty fTyInCtxtR md.CustomAttrs
    )

let fdefs_ty2ty f fdefs = morphILFieldDefs (fdef_ty2ty f) fdefs

let mdefs_ty2ty_ilmbody2ilmbody fs mdefs =
    capturingLogger.LogDebug(">>> Entering mdefs_ty2ty_ilmbody2ilmbody(fs={Fs},mdefs={Mdefs})", fs, mdefs)
    morphILMethodDefs (mdef_ty2ty_ilmbody2ilmbody fs) mdefs

let mimpl_ty2ty f mimpl =
    capturingLogger.LogDebug(">>> Entering mimpl_ty2ty(f={F},mimpl={Mimpl})", f, mimpl)
    {
        Overrides = ospec_ty2ty f mimpl.Overrides
    capturingLogger.LogDebug("mimpl_ty2ty(f={F},mimpl={Mimpl}): Overrides → {Overrides}", f, mimpl, Overrides)
    capturingLogger.LogDebug("mimpl_ty2ty(f={F},mimpl={Mimpl}): OverrideBy → {OverrideBy}", f, mimpl, OverrideBy)
    capturingLogger.LogDebug("<<< Exiting mimpl_ty2ty(f={F},mimpl={Mimpl})", f, mimpl)
        OverrideBy = mspec_ty2ty (f, (fun _ -> f)) mimpl.OverrideBy
    }

let edef_ty2ty f (edef: ILEventDef) =
    edef.With(
    capturingLogger.LogDebug(">>> Entering edef_ty2ty(f={F},edef={Edef})", f, edef)
        eventType = Option.map f edef.EventType,
        addMethod = mref_ty2ty f edef.AddMethod,
        removeMethod = mref_ty2ty f edef.RemoveMethod,
        fireMethod = Option.map (mref_ty2ty f) edef.FireMethod,
        otherMethods = List.map (mref_ty2ty f) edef.OtherMethods,
        capturingLogger.LogDebug("edef_ty2ty(f={F},edef={Edef}): eventType → {EventType}", f, edef, eventType)
        capturingLogger.LogDebug("edef_ty2ty(f={F},edef={Edef}): otherMethods → {OtherMethods}", f, edef, otherMethods)
        capturingLogger.LogDebug("edef_ty2ty(f={F},edef={Edef}): removeMethod → {RemoveMethod}", f, edef, removeMethod)
        capturingLogger.LogDebug("edef_ty2ty(f={F},edef={Edef}): customAttrs → {CustomAttrs}", f, edef, customAttrs)
        capturingLogger.LogDebug("edef_ty2ty(f={F},edef={Edef}): addMethod → {AddMethod}", f, edef, addMethod)
        capturingLogger.LogDebug("edef_ty2ty(f={F},edef={Edef}): fireMethod → {FireMethod}", f, edef, fireMethod)
        capturingLogger.LogDebug("<<< Exiting edef_ty2ty(f={F},edef={Edef})", f, edef)
        customAttrs = cattrs_ty2ty f edef.CustomAttrs
    )

let pdef_ty2ty f (pdef: ILPropertyDef) =
    pdef.With(
        setMethod = Option.map (mref_ty2ty f) pdef.SetMethod,
        getMethod = Option.map (mref_ty2ty f) pdef.GetMethod,
        propertyType = f pdef.PropertyType,
        args = List.map f pdef.Args,
        capturingLogger.LogDebug(">>> Entering pdef_ty2ty(f={F},pdef={Pdef})", f, pdef)
        capturingLogger.LogDebug("pdef_ty2ty(f={F},pdef={Pdef}): args → {Args}", f, pdef, args)
        capturingLogger.LogDebug("pdef_ty2ty(f={F},pdef={Pdef}): propertyType → {PropertyType}", f, pdef, propertyType)
        capturingLogger.LogDebug("pdef_ty2ty(f={F},pdef={Pdef}): setMethod → {SetMethod}", f, pdef, setMethod)
        capturingLogger.LogDebug("pdef_ty2ty(f={F},pdef={Pdef}): customAttrs → {CustomAttrs}", f, pdef, customAttrs)
        capturingLogger.LogDebug("pdef_ty2ty(f={F},pdef={Pdef}): getMethod → {GetMethod}", f, pdef, getMethod)
        capturingLogger.LogDebug("<<< Exiting pdef_ty2ty(f={F},pdef={Pdef})", f, pdef)
        customAttrs = cattrs_ty2ty f pdef.CustomAttrs
    )

let pdefs_ty2ty f (pdefs: ILPropertyDefs) =
    capturingLogger.LogDebug(">>> Entering pdefs_ty2ty(f={F},pdefs={Pdefs})", f, pdefs)
    mkILProperties (pdefs.AsList() |> List.map (pdef_ty2ty f))

let edefs_ty2ty f (edefs: ILEventDefs) =
    capturingLogger.LogDebug(">>> Entering edefs_ty2ty(f={F},edefs={Edefs})", f, edefs)
    mkILEvents (edefs.AsList() |> List.map (edef_ty2ty f))

let mimpls_ty2ty f (mimpls: ILMethodImplDefs) =
    capturingLogger.LogDebug(">>> Entering mimpls_ty2ty(f={F},mimpls={Mimpls})", f, mimpls)
    mkILMethodImpls (mimpls.AsList() |> List.map (mimpl_ty2ty f))

let rec tdef_ty2ty_ilmbody2ilmbody_mdefs2mdefs isInKnownSet enc fs (tdef: ILTypeDef) =
    capturingLogger.LogDebug(">>> Entering tdef_ty2ty_ilmbody2ilmbody_mdefs2mdefs(isInKnownSet={IsInKnownSet},enc={Enc},fs={Fs},tdef={Tdef})", isInKnownSet, enc, fs, tdef)
    let fTyInCtxt, fMethodDefs = fs
    let fTyInCtxtR = fTyInCtxt (Some(enc, tdef)) None
    capturingLogger.LogDebug("tdef_ty2ty_ilmbody2ilmbody_mdefs2mdefs(isInKnownSet={IsInKnownSet},enc={Enc},fs={Fs},tdef={Tdef}): fTyInCtxtR → {FTyInCtxtR}", isInKnownSet, enc, fs, tdef, fTyInCtxtR)
    let mdefsR = fMethodDefs (enc, tdef) tdef.Methods
    capturingLogger.LogDebug("<<< Exiting tdef_ty2ty_ilmbody2ilmbody_mdefs2mdefs(isInKnownSet={IsInKnownSet},enc={Enc},fs={Fs},tdef={Tdef})", isInKnownSet, enc, fs, tdef)
    capturingLogger.LogDebug("tdef_ty2ty_ilmbody2ilmbody_mdefs2mdefs(isInKnownSet={IsInKnownSet},enc={Enc},fs={Fs},tdef={Tdef}): mdefsR → {MdefsR}", isInKnownSet, enc, fs, tdef, mdefsR)
    let fdefsR = fdefs_ty2ty fTyInCtxtR tdef.Fields

    let implements =
        tdef.Implements.Value
        |> List.map (fun x -> { x with Type = fTyInCtxtR x.Type })
        |> notlazy

    let extends = tdef.Extends.Value |> Option.map fTyInCtxtR |> notlazy

    tdef.With(
        implements = implements,
        genericParams = gparams_ty2ty fTyInCtxtR tdef.GenericParams,
        extends = extends,
        methods = mdefsR,
        nestedTypes = tdefs_ty2ty_ilmbody2ilmbody_mdefs2mdefs isInKnownSet (enc @ [ tdef ]) fs tdef.NestedTypes,
        fields = fdefsR,
        methodImpls = mimpls_ty2ty fTyInCtxtR tdef.MethodImpls,
        events = edefs_ty2ty fTyInCtxtR tdef.Events,
        properties = pdefs_ty2ty fTyInCtxtR tdef.Properties,
        customAttrs = storeILCustomAttrs (cattrs_ty2ty fTyInCtxtR tdef.CustomAttrs)
    )

and tdefs_ty2ty_ilmbody2ilmbody_mdefs2mdefs isInKnownSet enc fs tdefs =
    morphILTypeDefs isInKnownSet (tdef_ty2ty_ilmbody2ilmbody_mdefs2mdefs isInKnownSet enc fs) tdefs

// --------------------------------------------------------------------
// Derived versions of the above, e.g. with defaults added
// --------------------------------------------------------------------

let manifest_ty2ty f (m: ILAssemblyManifest) =
    capturingLogger.LogDebug(">>> Entering manifest_ty2ty(f={F},m={M})", f, m)
    { m with
        capturingLogger.LogDebug("manifest_ty2ty(f={F},m={M}): CustomAttrsStored → {CustomAttrsStored}", f, m, CustomAttrsStored)
        capturingLogger.LogDebug("<<< Exiting manifest_ty2ty(f={F},m={M})", f, m)
        CustomAttrsStored = storeILCustomAttrs (cattrs_ty2ty f m.CustomAttrs)
    }

let morphILTypeInILModule_ilmbody2ilmbody_mdefs2mdefs
    isInKnownSet
    (fTyInCtxt: ILModuleDef -> (ILTypeDef list * ILTypeDef) option -> ILMethodDef option -> ILType -> ILType, fMethodDefs)
    modul
    =

    let ftdefs =
        tdefs_ty2ty_ilmbody2ilmbody_mdefs2mdefs isInKnownSet [] (fTyInCtxt modul, fMethodDefs modul)

    { modul with
        capturingLogger.LogDebug(">>> Entering ftdefs()")
        TypeDefs = ftdefs modul.TypeDefs
        CustomAttrsStored = storeILCustomAttrs (cattrs_ty2ty (fTyInCtxt modul None None) modul.CustomAttrs)
        Manifest = Option.map (manifest_ty2ty (fTyInCtxt modul None None)) modul.Manifest
    }

let morphILInstrsAndILTypesInILModule isInKnownSet fs modul =
    capturingLogger.LogDebug(">>> Entering morphILInstrsAndILTypesInILModule(isInKnownSet={IsInKnownSet},fs={Fs},modul={Modul})", isInKnownSet, fs, modul)
    let fCode, fTyInCtxt = fs
    capturingLogger.LogDebug("<<< Exiting morphILInstrsAndILTypesInILModule(isInKnownSet={IsInKnownSet},fs={Fs},modul={Modul})", isInKnownSet, fs, modul)

    let fMethBody modCtxt tdefCtxt mdefCtxt =
        capturingLogger.LogDebug(">>> Entering fMethBody(modCtxt={ModCtxt},tdefCtxt={TdefCtxt},mdefCtxt={MdefCtxt})", modCtxt, tdefCtxt, mdefCtxt)
        ilmbody_instr2instr_ty2ty (fCode modCtxt tdefCtxt mdefCtxt, fTyInCtxt modCtxt (Some tdefCtxt) mdefCtxt)

    let fMethodDefs modCtxt tdefCtxt =
        capturingLogger.LogDebug(">>> Entering fMethodDefs(modCtxt={ModCtxt},tdefCtxt={TdefCtxt})", modCtxt, tdefCtxt)
        mdefs_ty2ty_ilmbody2ilmbody (fTyInCtxt modCtxt (Some tdefCtxt), fMethBody modCtxt tdefCtxt)

    morphILTypeInILModule_ilmbody2ilmbody_mdefs2mdefs isInKnownSet (fTyInCtxt, fMethodDefs) modul

let morphILInstrsInILCode f ilcode = code_instr2instrs f ilcode

let morphILTypeInILModule isInKnownSet fTyInCtxt modul =
    capturingLogger.LogDebug(">>> Entering morphILTypeInILModule(isInKnownSet={IsInKnownSet},fTyInCtxt={FTyInCtxt},modul={Modul})", isInKnownSet, fTyInCtxt, modul)
    let finstr modCtxt tdefCtxt mdefCtxt =
        capturingLogger.LogDebug(">>> Entering finstr(modCtxt={ModCtxt},tdefCtxt={TdefCtxt},mdefCtxt={MdefCtxt})", modCtxt, tdefCtxt, mdefCtxt)
        let fTy = fTyInCtxt modCtxt (Some tdefCtxt) mdefCtxt
        capturingLogger.LogDebug("<<< Exiting finstr(modCtxt={ModCtxt},tdefCtxt={TdefCtxt},mdefCtxt={MdefCtxt})", modCtxt, tdefCtxt, mdefCtxt)
        capturingLogger.LogDebug("finstr(modCtxt={ModCtxt},tdefCtxt={TdefCtxt},mdefCtxt={MdefCtxt}): fTy → {FTy}", modCtxt, tdefCtxt, mdefCtxt, fTy)
        morphILTypesInILInstr ((fun _instrCtxt -> fTy), (fun _instrCtxt _formalCtxt -> fTy))

    morphILInstrsAndILTypesInILModule isInKnownSet (finstr, fTyInCtxt) modul

let morphILTypeRefsInILModuleMemoized isInKnownSet f modul =
    capturingLogger.LogDebug(">>> Entering morphILTypeRefsInILModuleMemoized(isInKnownSet={IsInKnownSet},f={F},modul={Modul})", isInKnownSet, f, modul)
    let fTy = Tables.memoize (morphILTypeRefsInILType f)
    capturingLogger.LogDebug("<<< Exiting morphILTypeRefsInILModuleMemoized(isInKnownSet={IsInKnownSet},f={F},modul={Modul})", isInKnownSet, f, modul)
    capturingLogger.LogDebug("morphILTypeRefsInILModuleMemoized(isInKnownSet={IsInKnownSet},f={F},modul={Modul}): fTy → {FTy}", isInKnownSet, f, modul, fTy)
    morphILTypeInILModule isInKnownSet (fun _ _ _ ty -> fTy ty) modul

let morphILScopeRefsInILModuleMemoized isInKnownSet f modul =
    capturingLogger.LogDebug(">>> Entering morphILScopeRefsInILModuleMemoized(isInKnownSet={IsInKnownSet},f={F},modul={Modul})", isInKnownSet, f, modul)
    morphILTypeRefsInILModuleMemoized isInKnownSet (morphILScopeRefsInILTypeRef f) modul
