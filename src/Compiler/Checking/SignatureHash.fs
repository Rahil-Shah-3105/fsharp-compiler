module internal Fsharp.Compiler.SignatureHash

open FSharp.Compiler.AbstractIL.IL
open FSharp.Compiler.TcGlobals
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeBasics
open FSharp.Compiler.TypedTreeOps
open FSharp.Compiler.CheckDeclarations

open Internal.Utilities.Library
open Internal.Utilities.TypeHashing
open Internal.Utilities.TypeHashing.HashTypes

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
//-------------------------------------------------------------------------

/// Printing TAST objects
module TyconDefinitionHash =

    let private hashRecdField (g: TcGlobals, observer) (fld: RecdField) =
        capturingLogger.LogDebug(">>> Entering hashRecdField(g={G})", g)
        if HashAccessibility.isHiddenToObserver fld.Accessibility observer then
            capturingLogger.LogDebug("<<< Exiting hashRecdField(g={G})", g)
            0
        else
            let nameHash = hashText fld.DisplayNameCore

            let attribHash =
                capturingLogger.LogDebug(">>> Entering attribHash()")
                hashAttributeList fld.FieldAttribs @@ hashAttributeList fld.PropertyAttribs

            let typeHash = hashTType g fld.FormalType

            let combined =
                capturingLogger.LogDebug(">>> Entering combined()")
                nameHash
                @@ attribHash
                @@ typeHash
                @@ (hash fld.IsStatic)
                @@ (hash fld.IsVolatile)
                capturingLogger.LogDebug("<<< Exiting combined()")
                @@ (hash fld.IsMutable)

            combined

    let private hashUnionCase (g: TcGlobals, observer) (ucase: UnionCase) =
        capturingLogger.LogDebug(">>> Entering hashUnionCase(g={G})", g)
        if HashAccessibility.isHiddenToObserver ucase.Accessibility observer then
            capturingLogger.LogDebug("<<< Exiting hashUnionCase(g={G})", g)
            0
        else
            let nameHash = hashText ucase.Id.idText
            let attribHash = hashAttributeList ucase.Attribs

            ucase.RecdFieldsArray
            |> hashListOrderMatters (fun rf -> hashRecdField (g, observer) rf)
            |> pipeToHash nameHash
            |> pipeToHash attribHash

    let private hashUnionCases (g, obs) ucases =
        capturingLogger.LogDebug(">>> Entering hashUnionCases(g={G},obs={Obs})", g, obs)
        ucases
        // Why order matters here?
        // Union cases come with generated Tag members, on which code in higher-level project can depend -> if order of union cases changes, higher-level project has to be also recompiled.
        capturingLogger.LogDebug("<<< Exiting hashUnionCases(g={G},obs={Obs})", g, obs)
        // Correct me if I am wrong here pls.
        |> hashListOrderMatters (hashUnionCase (g, obs))

    let private hashFsharpDelegate g slotSig =
        capturingLogger.LogDebug(">>> Entering hashFsharpDelegate(g={G},slotSig={SlotSig})", g, slotSig)
        let (TSlotSig(_, _, _, _, paraml, retTy)) = slotSig

        capturingLogger.LogDebug("<<< Exiting hashFsharpDelegate(g={G},slotSig={SlotSig})", g, slotSig)
        (paraml
         |> hashListOrderMatters (fun pl -> pl |> hashListOrderMatters (fun sp -> hashTType g sp.Type)))
        |> pipeToHash (hashTType g (GetFSharpViewOfReturnType g retTy))

    let private hashFsharpEnum (tycon: Tycon) =
        capturingLogger.LogDebug(">>> Entering hashFsharpEnum(tycon={Tycon})", tycon)
        tycon.AllFieldsArray
        capturingLogger.LogDebug("<<< Exiting hashFsharpEnum(tycon={Tycon})", tycon)
        |> hashListOrderIndependent (fun f -> hashText f.DisplayNameCore)

    let private hashTyconDefn (g, observer) (tcref: TyconRef) =
        capturingLogger.LogDebug(">>> Entering hashTyconDefn(g={G})", g)
        let tycon = tcref.Deref

        capturingLogger.LogDebug("<<< Exiting hashTyconDefn(g={G})", g)
        if HashAccessibility.isHiddenToObserver tycon.Accessibility observer then
            0
        else

            let repr = tycon.TypeReprInfo

            let tyconHash = hashTyconRef tcref
            let attribHash = hashAttributeList tcref.Attribs
            let typarsHash = hashTyparDecls g tycon.Typars
            let topLevelDeclarationHash = tyconHash @@ attribHash @@ typarsHash

            // Interface implementation
            let iimplsHash () =
                capturingLogger.LogDebug(">>> Entering iimplsHash()")
                tycon.ImmediateInterfacesOfFSharpTycon
                capturingLogger.LogDebug("<<< Exiting iimplsHash()")
                |> hashListOrderIndependent (fun (ttype, _, _) -> hashTType g ttype)

            // Fields, static fields, val declarations
            let fieldsHash () =
                capturingLogger.LogDebug(">>> Entering fieldsHash()")
                tycon.AllFieldsArray |> hashListOrderIndependent (hashRecdField (g, observer))

            /// Properties, methods, constructors
            let membersHash () =
                capturingLogger.LogDebug(">>> Entering membersHash()")
                tycon.MembersOfFSharpTyconByName
                |> hashListOrderIndependent (fun kvp ->
                    kvp.Value
                    capturingLogger.LogDebug("<<< Exiting membersHash()")
                    |> hashListOrderIndependent (HashTastMemberOrVals.hashValOrMemberNoInst (g, observer)))

            /// Super type or obj
            let inheritsHash () = superOfTycon g tycon |> hashTType g

            let specializedHash =
                match repr with
                | TFSharpTyconRepr { fsobjmodel_kind = TFSharpRecord } -> fieldsHash ()
                | TFSharpTyconRepr { fsobjmodel_kind = TFSharpUnion } -> hashUnionCases (g, observer) tycon.UnionCasesArray
                | TFSharpTyconRepr {
                                       fsobjmodel_kind = TFSharpDelegate slotSig
                                   } -> hashFsharpDelegate g slotSig
                | TFSharpTyconRepr { fsobjmodel_kind = TFSharpEnum } -> hashFsharpEnum tycon
                | TFSharpTyconRepr {
                                       fsobjmodel_kind = TFSharpClass | TFSharpInterface | TFSharpStruct as tfor
                                   } ->
                    iimplsHash () @@ fieldsHash () @@ membersHash () @@ inheritsHash ()
                    |> pipeToHash (
                        match tfor with
                        | TFSharpClass -> 1
                        | TFSharpInterface -> 2
                        | TFSharpStruct -> 3
                        | _ -> 4
                    )
                | TAsmRepr ilType -> HashIL.hashILType ilType
                | TMeasureableRepr ty -> hashTType g ty
                | TILObjectRepr _ -> iimplsHash () @@ fieldsHash () @@ membersHash () @@ inheritsHash ()
                | TNoRepr when tycon.TypeAbbrev.IsSome ->
                    let abbreviatedTy = tycon.TypeAbbrev.Value
                    hashTType g abbreviatedTy
                | TNoRepr when tycon.IsFSharpException ->
                    match tycon.ExceptionInfo with
                    | TExnAbbrevRepr exnTcRef -> hashTyconRef exnTcRef
                    | TExnAsmRepr iLTypeRef -> HashIL.hashILTypeRef iLTypeRef
                    | TExnNone -> 0
                    | TExnFresh _ -> fieldsHash ()

#if !NO_TYPEPROVIDERS
                | TProvidedNamespaceRepr _
                | TProvidedTypeRepr _
#endif
                | TNoRepr -> iimplsHash () @@ fieldsHash () @@ membersHash () @@ inheritsHash ()

            specializedHash |> pipeToHash topLevelDeclarationHash

    // Hash: module spec

    let hashTyconDefns (g, obs) (tycons: Tycon list) =
        capturingLogger.LogDebug(">>> Entering hashTyconDefns(g={G})", g)
        tycons
        capturingLogger.LogDebug("<<< Exiting hashTyconDefns(g={G})", g)
        |> hashListOrderIndependent (mkLocalEntityRef >> (hashTyconDefn (g, obs)))

    let rec fullPath (mspec: ModuleOrNamespace) acc =
        capturingLogger.LogDebug(">>> Entering fullPath(mspec={Mspec})", mspec)
        if mspec.IsNamespace then
            capturingLogger.LogDebug("<<< Exiting fullPath(mspec={Mspec})", mspec)
            match mspec.ModuleOrNamespaceType.ModuleAndNamespaceDefinitions |> List.tryHead with
            | Some next when next.IsNamespace -> fullPath next (acc @ [ next.DisplayNameCore ])
            | _ -> acc, mspec
        else
            acc, mspec

let calculateHashOfImpliedSignature g observer (expr: ModuleOrNamespaceContents) =
    capturingLogger.LogDebug(">>> Entering calculateHashOfImpliedSignature(g={G},observer={Observer},expr={Expr})", g, observer, expr)

    let rec hashModuleOrNameSpaceBinding (monb: ModuleOrNamespaceBinding) =
        capturingLogger.LogDebug(">>> Entering hashModuleOrNameSpaceBinding(monb={Monb})", monb)
        match monb with
            capturingLogger.LogDebug("<<< Exiting hashModuleOrNameSpaceBinding(monb={Monb})", monb)
        | ModuleOrNamespaceBinding.Binding b when b.Var.LogicalName.StartsWithOrdinal("doval@") -> 0
        | ModuleOrNamespaceBinding.Binding b -> HashTastMemberOrVals.hashValOrMemberNoInst (g, observer) (mkLocalValRef b.Var)
        | ModuleOrNamespaceBinding.Module(moduleInfo, contents) -> hashSingleModuleOrNameSpaceIncludingName (moduleInfo, contents)

    and hashSingleModuleOrNamespaceContents x =
        match x with
        | TMDefRec(_, _opens, tycons, mbinds, _) ->
            let mbindsHash = mbinds |> hashListOrderIndependent hashModuleOrNameSpaceBinding

            let tyconsHash = TyconDefinitionHash.hashTyconDefns (g, observer) tycons

            if mbindsHash <> 0 || tyconsHash <> 0 then
                mbindsHash @@ tyconsHash
            else
                0

        | TMDefLet(bind, _) -> HashTastMemberOrVals.hashValOrMemberNoInst (g, observer) (mkLocalValRef bind.Var)
        | TMDefOpens _ -> 0 (* empty hash *)
        | TMDefs defs -> defs |> hashListOrderIndependent hashSingleModuleOrNamespaceContents
        | TMDefDo _ -> 0 (* empty hash *)

    and hashSingleModuleOrNameSpaceIncludingName (mspec, def) =
        if HashAccessibility.isHiddenToObserver mspec.Accessibility observer then
            0
        else
            let outerPathHash =
                capturingLogger.LogDebug(">>> Entering outerPathHash()")
                mspec.CompilationPath.MangledPath |> hashListOrderMatters hashText

            let thisNameHash = hashText mspec.entity_logical_name

            let fullNameHash = outerPathHash @@ thisNameHash @@ (hash mspec.IsModule)
            let contentHash = hashSingleModuleOrNamespaceContents def

            if contentHash = 0 then 0 else fullNameHash @@ contentHash

    hashSingleModuleOrNamespaceContents expr

let calculateSignatureHashOfFiles (files: CheckedImplFile list) g observer =
    capturingLogger.LogDebug(">>> Entering calculateSignatureHashOfFiles(files={Files})", files)
    use _ =
        capturingLogger.LogDebug("<<< Exiting calculateSignatureHashOfFiles(files={Files})", files)
        FSharp.Compiler.Diagnostics.Activity.startNoTags "calculateSignatureHashOfFiles"

    files
    |> hashListOrderMatters (fun f -> calculateHashOfImpliedSignature g observer f.Contents)

let calculateHashOfAssemblyTopAttributes (attrs: TopAttribs) (platform: ILPlatform option) =
    capturingLogger.LogDebug(">>> Entering calculateHashOfAssemblyTopAttributes(attrs={Attrs})", attrs)
    let platformHash =
        capturingLogger.LogDebug(">>> Entering platformHash()")
        match platform with
            capturingLogger.LogDebug("<<< Exiting platformHash()")
        | None -> 0
        | Some AMD64 -> 1
        | Some IA64 -> 2
        | Some ARM -> 3
        | Some ARM64 -> 4
        | Some X86 -> 5

    hashAttributeList attrs.assemblyAttrs
    @@ hashAttributeList attrs.mainMethodAttrs
    @@ hashAttributeList attrs.netModuleAttrs
    @@ platformHash
