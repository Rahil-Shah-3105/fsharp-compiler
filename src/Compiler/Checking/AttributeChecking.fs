// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

/// Logic associated with checking "ObsoleteAttribute" and other attributes 
/// on items from name resolution
module internal FSharp.Compiler.AttributeChecking

open System
open System.Collections.Generic
open FSharp.Compiler.Text.Range
open Internal.Utilities.Library
open FSharp.Compiler.AbstractIL.IL 
open FSharp.Compiler 
open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.Import
open FSharp.Compiler.Infos
open FSharp.Compiler.TcGlobals
open FSharp.Compiler.Text
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeOps
open FSharp.Compiler.TypeHierarchy

#if !NO_TYPEPROVIDERS
open FSharp.Compiler.TypeProviders
open FSharp.Core.CompilerServices
#endif
let capturingLogger = CapturingDiagnosticsLogger(loggerName)

let fail() = failwith "This custom attribute has an argument that cannot yet be converted using this API"

let rec private evalILAttribElem elem = 
    capturingLogger.LogDebug(">>> Entering evalILAttribElem(elem={Elem})", elem)
    match elem with 
    | ILAttribElem.String (Some x) -> box x
    | ILAttribElem.String None -> null
    | ILAttribElem.Bool x -> box x
    | ILAttribElem.Char x -> box x
    | ILAttribElem.SByte x -> box x
    | ILAttribElem.Int16 x -> box x
    | ILAttribElem.Int32 x -> box x
    | ILAttribElem.Int64 x -> box x
    | ILAttribElem.Byte x -> box x
    | ILAttribElem.UInt16 x -> box x
    | ILAttribElem.UInt32 x -> box x
    | ILAttribElem.UInt64 x -> box x
    | ILAttribElem.Single x -> box x
    | ILAttribElem.Double x -> box x
    | ILAttribElem.Null -> null
    | ILAttribElem.Array (_, a) -> box [| for i in a -> evalILAttribElem i |]
    // An enum value: evaluate to its underlying integer value (the enum type itself is not materialized here).
    | ILAttribElem.Enum (_, value) ->
      capturingLogger.LogDebug("<<< Exiting evalILAttribElem(elem={Elem})", elem)
      evalILAttribElem value
    // TODO: typeof<..> in attribute values
    | ILAttribElem.Type (Some _t) -> fail() 
    | ILAttribElem.Type None -> null
    | ILAttribElem.TypeRef (Some _t) -> fail()
    | ILAttribElem.TypeRef None -> null

let rec private evalFSharpAttribArg g attribExpr = 
    capturingLogger.LogDebug(">>> Entering evalFSharpAttribArg(g={G},attribExpr={AttribExpr})", g, attribExpr)
    match stripDebugPoints attribExpr with
    | Expr.Const (c, _, _) -> 
        match c with 
        | Const.Bool b -> box b
        | Const.SByte i -> box i
        | Const.Int16 i -> box  i
        | Const.Int32 i -> box i
        | Const.Int64 i -> box i  
        | Const.Byte i -> box i
        | Const.UInt16 i -> box i
        | Const.UInt32 i -> box i
        | Const.UInt64 i -> box i
        | Const.Single i -> box i
        | Const.Double i -> box i
        | Const.Char i -> box i
        | Const.Zero -> null
        | Const.String s ->  box s
        | _ -> fail()
    | Expr.Op (TOp.Array, _, a, _) -> box [| for i in a -> evalFSharpAttribArg g i |]
    | TypeOfExpr g ty ->
      capturingLogger.LogDebug("<<< Exiting evalFSharpAttribArg(g={G},attribExpr={AttribExpr})", g, attribExpr)
      box ty
    // TODO: | TypeDefOfExpr g ty
    | _ -> fail()

type AttribInfo = 
    | FSAttribInfo of TcGlobals * Attrib
    | ILAttribInfo of TcGlobals * ImportMap * ILScopeRef * ILAttribute * range

    member x.Range = 
         capturingLogger.LogDebug(">>> Entering Range()")
         match x with 
             capturingLogger.LogDebug("<<< Exiting Range()")
         | FSAttribInfo(_, attrib) -> attrib.Range
         | ILAttribInfo (_, _, _, _, m) -> m

    member x.TyconRef = 
         capturingLogger.LogDebug(">>> Entering TyconRef()")
         match x with 
             capturingLogger.LogDebug("<<< Exiting TyconRef()")
         | FSAttribInfo(_g, Attrib(tcref, _, _, _, _, _, _)) -> tcref
         | ILAttribInfo (g, amap, scoref, a, m) -> 
             // We are skipping nullness check here because this reference is an attribute usage, nullness does not apply.
             let ty = RescopeAndImportILTypeSkipNullness scoref amap m [] a.Method.DeclaringType
             tcrefOfAppTy g ty

    member x.ConstructorArguments = 
         capturingLogger.LogDebug(">>> Entering ConstructorArguments()")
         match x with 
             capturingLogger.LogDebug("<<< Exiting ConstructorArguments()")
         | FSAttribInfo(g, Attrib(_, _, unnamedArgs, _, _, _, _)) -> 
             unnamedArgs
             |> List.map (fun (AttribExpr(origExpr, evaluatedExpr)) -> 
                    let ty = tyOfExpr g origExpr
                    let obj = evalFSharpAttribArg g evaluatedExpr
                    ty, obj) 
         | ILAttribInfo (_g, amap, scoref, cattr, m) -> 
              let params_, _args = decodeILAttribData cattr 
              [ for argTy, arg in Seq.zip cattr.Method.FormalArgTypes params_ ->
                    // We are skipping nullness check here because this reference is an attribute usage, nullness does not apply.
                    let ty = RescopeAndImportILTypeSkipNullness scoref amap m [] argTy
                    let obj = evalILAttribElem arg
                    ty, obj ]

    member x.NamedArguments = 
         capturingLogger.LogDebug(">>> Entering NamedArguments()")
         match x with 
             capturingLogger.LogDebug("<<< Exiting NamedArguments()")
         | FSAttribInfo(g, Attrib(_, _, _, namedArgs, _, _, _)) -> 
             namedArgs
             |> List.map (fun (AttribNamedArg(nm, _, isField, AttribExpr(origExpr, evaluatedExpr))) -> 
                    let ty = tyOfExpr g origExpr
                    let obj = evalFSharpAttribArg g evaluatedExpr
                    ty, nm, isField, obj) 
         | ILAttribInfo (_g, amap, scoref, cattr, m) -> 
              let _params_, namedArgs = decodeILAttribData cattr 
              [ for nm, argTy, isProp, arg in namedArgs ->
                    // We are skipping nullness check here because this reference is an attribute usage, nullness does not apply.
                    let ty = RescopeAndImportILTypeSkipNullness scoref amap m [] argTy
                    let obj = evalILAttribElem arg
                    let isField = not isProp 
                    ty, nm, isField, obj ]


/// Check custom attributes. This is particularly messy because custom attributes come in in three different
/// formats.
let AttribInfosOfIL g amap scoref m (attribs: ILAttributes) = 
    attribs.AsList()  |> List.map (fun a -> ILAttribInfo (g, amap, scoref, a, m))

let AttribInfosOfFS g attribs = 
    capturingLogger.LogDebug(">>> Entering AttribInfosOfFS(g={G},attribs={Attribs})", g, attribs)
    attribs |> List.map (fun a -> FSAttribInfo (g, a))

let GetAttribInfosOfEntity g amap m (tcref:TyconRef) = 
    match metadataOfTycon tcref.Deref with 
#if !NO_TYPEPROVIDERS
    // TODO: provided attributes
    | ProvidedTypeMetadata _info -> []
        //let provAttribs = info.ProvidedType.PApply((fun a -> (a :> IProvidedCustomAttributeProvider)), m)
        //match provAttribs.PUntaint((fun a -> a. .GetAttributeConstructorArgs(provAttribs.TypeProvider.PUntaintNoFailure(id), atref.FullName)), m) with
        //| Some args -> f3 args
        //| None -> None
#endif
    | ILTypeMetadata (TILObjectReprData(scoref, _, tdef)) -> 
        tdef.CustomAttrs |> AttribInfosOfIL g amap scoref m
    | FSharpOrArrayOrByrefOrTupleOrExnTypeMetadata -> 
        tcref.Attribs |> List.map (fun a -> FSAttribInfo (g, a))


let rec GetAttribInfosOfMethod amap m minfo = 
    capturingLogger.LogDebug(">>> Entering GetAttribInfosOfMethod(amap={Amap},m={M},minfo={Minfo})", amap, m, minfo)
    match minfo with 
        capturingLogger.LogDebug("<<< Exiting GetAttribInfosOfMethod(amap={Amap},m={M},minfo={Minfo})", amap, m, minfo)
    | ILMeth (g, ilminfo, _) -> ilminfo.RawMetadata.CustomAttrs  |> AttribInfosOfIL g amap ilminfo.MetadataScope m
    | FSMeth (g, _, vref, _) -> vref.Attribs |> AttribInfosOfFS g 
    | MethInfoWithModifiedReturnType(mi,_) -> GetAttribInfosOfMethod amap m mi
    | DefaultStructCtor _ -> []
    | RecdCtor _ -> []
#if !NO_TYPEPROVIDERS
    // TODO: provided attributes
    | ProvidedMeth (_, _mi, _, _m) -> 
            []

#endif

let GetAttribInfosOfProp amap m pinfo = 
    capturingLogger.LogDebug(">>> Entering GetAttribInfosOfProp(amap={Amap},m={M},pinfo=<redacted>)", amap, m)
    match pinfo with 
        capturingLogger.LogDebug("<<< Exiting GetAttribInfosOfProp(amap={Amap},m={M},pinfo=<redacted>)", amap, m)
    | ILProp ilpinfo -> ilpinfo.RawMetadata.CustomAttrs |> AttribInfosOfIL ilpinfo.TcGlobals amap ilpinfo.ILTypeInfo.ILScopeRef m
    | FSProp(g, _, Some vref, _) 
    | FSProp(g, _, _, Some vref) -> vref.Attribs |> AttribInfosOfFS g 
    | FSProp _ -> failwith "GetAttribInfosOfProp: unreachable"
#if !NO_TYPEPROVIDERS
    // TODO: provided attributes
    | ProvidedProp _ ->  []
#endif

let GetAttribInfosOfEvent amap m einfo = 
    capturingLogger.LogDebug(">>> Entering GetAttribInfosOfEvent(amap={Amap},m={M},einfo={Einfo})", amap, m, einfo)
    match einfo with 
        capturingLogger.LogDebug("<<< Exiting GetAttribInfosOfEvent(amap={Amap},m={M},einfo={Einfo})", amap, m, einfo)
    | ILEvent ileinfo -> ileinfo.RawMetadata.CustomAttrs |> AttribInfosOfIL einfo.TcGlobals amap ileinfo.ILTypeInfo.ILScopeRef m
    | FSEvent(_, pi, _vref1, _vref2) -> GetAttribInfosOfProp amap m pi
#if !NO_TYPEPROVIDERS
    // TODO: provided attributes
    | ProvidedEvent _ -> []
#endif

/// Analyze three cases for attributes declared on methods: IL-declared attributes, F#-declared attributes and
/// provided attributes.
let rec BindMethInfoAttributes m minfo f1 f2 f3 = 
    capturingLogger.LogDebug(">>> Entering BindMethInfoAttributes(m={M},minfo={Minfo},f1={F1},f2={F2},f3={F3})", m, minfo, f1, f2, f3)
    ignore m; ignore f3
    capturingLogger.LogDebug("<<< Exiting BindMethInfoAttributes(m={M},minfo={Minfo},f1={F1},f2={F2},f3={F3})", m, minfo, f1, f2, f3)
    match minfo with 
    | ILMeth (_, x, _) -> f1 x.RawMetadata.CustomAttrs 
    | FSMeth (_, _, vref, _) -> f2 vref.Attribs
    | MethInfoWithModifiedReturnType(mi,_) -> BindMethInfoAttributes m mi f1 f2 f3
    | DefaultStructCtor _ -> f2 []
    | RecdCtor _ -> f2 []
#if !NO_TYPEPROVIDERS
    | ProvidedMeth (_, mi, _, _) -> f3 (mi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m))
#endif

/// Analyze three cases for attributes declared on methods: IL-declared attributes, F#-declared attributes and
/// provided attributes.
let TryBindMethInfoAttribute g (m: range) (AttribInfo(atref, _) as attribSpec) minfo f1 f2 f3 = 
#if NO_TYPEPROVIDERS
    // to prevent unused parameter warning
    ignore f3
#endif
    BindMethInfoAttributes m minfo 
        (fun ilAttribs -> TryDecodeILAttribute atref ilAttribs |> Option.bind f1)
        (fun fsAttribs -> TryFindFSharpAttribute g attribSpec fsAttribs |> Option.bind f2)
#if !NO_TYPEPROVIDERS
        (fun provAttribs -> 
            match provAttribs.PUntaint((fun a -> a.GetAttributeConstructorArgs(provAttribs.TypeProvider.PUntaintNoFailure(id), atref.FullName)), m) with
            | Some args -> f3 args
            | None -> None)
#else
        (fun _provAttribs -> None)
#endif

/// Try to find a specific attribute on a method, where the attribute accepts a string argument.
///
/// This is just used for the 'ConditionalAttribute' attribute
let TryFindMethInfoStringAttribute g (m: range) attribSpec minfo  =
    capturingLogger.LogDebug(">>> Entering TryFindMethInfoStringAttribute(g={G},m={M})", g, m)
    TryBindMethInfoAttribute g m attribSpec minfo 
    capturingLogger.LogDebug("<<< Exiting TryFindMethInfoStringAttribute(g={G},m={M})", g, m)
                    (function [ILAttribElem.String (Some msg) ], _ -> Some msg | _ -> None) 
                    (function Attrib(_, _, [ AttribStringArg msg ], _, _, _, _) -> Some msg | _ -> None)
                    (function [ Some (:? string as msg : obj) ], _ -> Some msg | _ -> None)

/// Check if a method has a specific attribute.
let MethInfoHasAttribute g m attribSpec minfo  =
    capturingLogger.LogDebug(">>> Entering MethInfoHasAttribute(g={G},m={M},attribSpec={AttribSpec},minfo={Minfo})", g, m, attribSpec, minfo)
    TryBindMethInfoAttribute g m attribSpec minfo 
    capturingLogger.LogDebug("<<< Exiting MethInfoHasAttribute(g={G},m={M},attribSpec={AttribSpec},minfo={Minfo})", g, m, attribSpec, minfo)
                    (fun _ -> Some ()) 
                    (fun _ -> Some ())
                    (fun _ -> Some ())
        |> Option.isSome

/// Bundles the IL flag, Val flag, and AttribInfo for a well-known attribute
/// that can appear on method infos across metadata kinds.
[<Struct; NoEquality; NoComparison>]
type WellKnownMethAttribute =
    { ILFlag: WellKnownILAttributes
      ValFlag: WellKnownValAttributes
      AttribInfo: BuiltinAttribInfo }

/// Fast O(1) attribute check for ILMeth (cached IL flags) and FSMeth (cached Val flags).
/// Falls back to MethInfoHasAttribute for provided methods.
let rec MethInfoHasWellKnownAttribute g (m: range) (ilFlag: WellKnownILAttributes) (valFlag: WellKnownValAttributes) (attribSpec: BuiltinAttribInfo) (minfo: MethInfo) =
    capturingLogger.LogDebug(">>> Entering MethInfoHasWellKnownAttribute(g={G},m={M},ilFlag={IlFlag},valFlag={ValFlag},attribSpec={AttribSpec},minfo={Minfo})", g, m, ilFlag, valFlag, attribSpec, minfo)
    match minfo with
        capturingLogger.LogDebug("<<< Exiting MethInfoHasWellKnownAttribute(g={G},m={M},ilFlag={IlFlag},valFlag={ValFlag},attribSpec={AttribSpec},minfo={Minfo})", g, m, ilFlag, valFlag, attribSpec, minfo)
    | ILMeth(_, ilMethInfo, _) -> ilMethInfo.RawMetadata.HasWellKnownAttribute(g, ilFlag)
    | FSMeth(_, _, vref, _) -> ValHasWellKnownAttribute g valFlag vref.Deref
    | DefaultStructCtor _ -> false
    | RecdCtor _ -> false
    | MethInfoWithModifiedReturnType(mi, _) -> MethInfoHasWellKnownAttribute g m ilFlag valFlag attribSpec mi
#if !NO_TYPEPROVIDERS
    | ProvidedMeth _ -> MethInfoHasAttribute g m attribSpec minfo
#endif

/// Check if a MethInfo has a well-known attribute, using a bundled spec.
let MethInfoHasWellKnownAttributeSpec (g: TcGlobals) (m: range) (spec: WellKnownMethAttribute) (minfo: MethInfo) =
    capturingLogger.LogDebug(">>> Entering MethInfoHasWellKnownAttributeSpec(g={G})", g)
    MethInfoHasWellKnownAttribute g m spec.ILFlag spec.ValFlag spec.AttribInfo minfo

let private reportObsoleteDiagnostic m diagnostic =
    capturingLogger.LogDebug(">>> Entering reportObsoleteDiagnostic(m={M},diagnostic={Diagnostic})", m, diagnostic)
    match diagnostic with
        capturingLogger.LogDebug("<<< Exiting reportObsoleteDiagnostic(m={M},diagnostic={Diagnostic})", m, diagnostic)
    | Some(ObsoleteDiagnosticInfo(isError, id, msg, urlFormat)) ->
        let obsoleteDiagnostic = ObsoleteDiagnostic(isError, id, msg |> Option.map RichText.mkText, urlFormat, m)
        capturingLogger.LogDebug("reportObsoleteDiagnostic(m={M},diagnostic={Diagnostic}): obsoleteDiagnostic → {ObsoleteDiagnostic}", m, diagnostic, obsoleteDiagnostic)
        if isError then
            ErrorD(obsoleteDiagnostic)
        else
            WarnD(obsoleteDiagnostic)

    | _ -> CompleteD

let private HasCompilerFeatureRequiredAttribute (cattrs: ILAttributes) =
    capturingLogger.LogDebug(">>> Entering HasCompilerFeatureRequiredAttribute(cattrs={Cattrs})", cattrs)
    match cattrs with
        capturingLogger.LogDebug("<<< Exiting HasCompilerFeatureRequiredAttribute(cattrs={Cattrs})", cattrs)
    | ILAttribDecoded WellKnownILAttributes.CompilerFeatureRequiredAttribute ([ ILAttribElem.String(Some featureName) ], _) -> featureName = "RequiredMembers"
    | _ -> false

let private extractILAttribValueFrom name namedArgs   =
    capturingLogger.LogDebug(">>> Entering extractILAttribValueFrom(name={Name},namedArgs={NamedArgs})", name, namedArgs)
    match namedArgs with 
        capturingLogger.LogDebug("<<< Exiting extractILAttribValueFrom(name={Name},namedArgs={NamedArgs})", name, namedArgs)
    | ExtractILAttributeNamedArg name (AttribElemStringArg v) -> Some v 
    | _ -> None

let private extractILObsoleteAttributeInfo namedArgs =
    capturingLogger.LogDebug(">>> Entering extractILObsoleteAttributeInfo(namedArgs={NamedArgs})", namedArgs)
    let diagnosticId = extractILAttribValueFrom "DiagnosticId" namedArgs
    let urlFormat = extractILAttribValueFrom "UrlFormat" namedArgs
    capturingLogger.LogDebug("extractILObsoleteAttributeInfo(namedArgs={NamedArgs}): diagnosticId → {DiagnosticId}", namedArgs, diagnosticId)
    capturingLogger.LogDebug("extractILObsoleteAttributeInfo(namedArgs={NamedArgs}): urlFormat → {UrlFormat}", namedArgs, urlFormat)
    capturingLogger.LogDebug("<<< Exiting extractILObsoleteAttributeInfo(namedArgs={NamedArgs})", namedArgs)
    diagnosticId, urlFormat

let private CheckILExperimentalAttributes cattrs m =
    capturingLogger.LogDebug(">>> Entering CheckILExperimentalAttributes(cattrs={Cattrs},m={M})", cattrs, m)
    match cattrs with
    // [Experimental("DiagnosticId")]
    // [Experimental(diagnosticId: "DiagnosticId")]
    // [Experimental("DiagnosticId", UrlFormat = "UrlFormat")]
    // [Experimental(diagnosticId = "DiagnosticId", UrlFormat = "UrlFormat")]
    capturingLogger.LogDebug("<<< Exiting CheckILExperimentalAttributes(cattrs={Cattrs},m={M})", cattrs, m)
    // Constructors deciding on DiagnosticId and UrlFormat properties.
    | ILAttribDecoded WellKnownILAttributes.ExperimentalAttribute ([ attribElement ], namedArgs) ->
        let diagnosticId = 
            capturingLogger.LogDebug(">>> Entering diagnosticId()")
            match attribElement with 
                capturingLogger.LogDebug("<<< Exiting diagnosticId()")
            | ILAttribElem.String (Some msg) -> Some msg
            | ILAttribElem.String None
            | _ -> None

        let message = extractILAttribValueFrom "Message" namedArgs
        let urlFormat = extractILAttribValueFrom "UrlFormat" namedArgs

        WarnD(Experimental(message, diagnosticId, urlFormat, m))
    // Empty constructor or only UrlFormat property are not allowed.
    | _ -> CompleteD

let TryGetILObsoleteInfo (g: TcGlobals) isByrefLikeTyconRef cattrs : ObsoleteDiagnosticInfo option =
    capturingLogger.LogDebug(">>> Entering TryGetILObsoleteInfo(g={G})", g)
    if isByrefLikeTyconRef then
        capturingLogger.LogDebug("<<< Exiting TryGetILObsoleteInfo(g={G})", g)
        None
    else
        match TryDecodeILAttribute g.attrib_SystemObsolete.TypeRef cattrs with
        | Some([ attribElement ], namedArgs) ->
            let diagnosticId, urlFormat = extractILObsoleteAttributeInfo namedArgs
            let msg =
                capturingLogger.LogDebug(">>> Entering msg()")
                match attribElement with
                    capturingLogger.LogDebug("<<< Exiting msg()")
                | ILAttribElem.String(Some msg) -> Some msg
                | ILAttribElem.String None
                | _ -> None

            Some(ObsoleteDiagnosticInfo(false, diagnosticId, msg, urlFormat))

        | Some([ILAttribElem.String msg; ILAttribElem.Bool isError ], namedArgs) ->
            let diagnosticId, urlFormat = extractILObsoleteAttributeInfo namedArgs
            Some(ObsoleteDiagnosticInfo(isError, diagnosticId, msg, urlFormat))

        | Some(_, namedArgs) ->
            let diagnosticId, urlFormat = extractILObsoleteAttributeInfo namedArgs
            Some(ObsoleteDiagnosticInfo(false, diagnosticId, None, urlFormat))

        | None -> None

let private CheckILObsoleteAttributes (g: TcGlobals) isByrefLikeTyconRef cattrs m =
    capturingLogger.LogDebug(">>> Entering CheckILObsoleteAttributes(g={G})", g)
    // In some cases C# will generate both ObsoleteAttribute and CompilerFeatureRequiredAttribute.
    // Specifically, when default constructor is generated for class with any required members in them.
    // ObsoleteAttribute should be ignored if CompilerFeatureRequiredAttribute is present, and its name is "RequiredMembers".
    capturingLogger.LogDebug("<<< Exiting CheckILObsoleteAttributes(g={G})", g)
    if isByrefLikeTyconRef || HasCompilerFeatureRequiredAttribute cattrs then
        CompleteD
    else
        TryGetILObsoleteInfo g isByrefLikeTyconRef cattrs |> reportObsoleteDiagnostic m

/// Check IL attributes for Experimental, warnings as data
let private CheckILAttributes (g: TcGlobals) isByrefLikeTyconRef cattrs m =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckILAttributes(g={G})", g)
        do! CheckILObsoleteAttributes g isByrefLikeTyconRef cattrs m
        capturingLogger.LogDebug("<<< Exiting CheckILAttributes(g={G})", g)
        do! CheckILExperimentalAttributes cattrs m
    }

let private extractObsoleteAttributeInfo namedArgs =
    capturingLogger.LogDebug(">>> Entering extractObsoleteAttributeInfo(namedArgs={NamedArgs})", namedArgs)
    let extractILAttribValueFrom name namedArgs   =
        match namedArgs with 
        | ExtractAttribNamedArg name (AttribStringArg v) -> Some v 
        | _ -> None
    let diagnosticId = extractILAttribValueFrom "DiagnosticId" namedArgs
    let urlFormat = extractILAttribValueFrom "UrlFormat" namedArgs
    (diagnosticId, urlFormat)

let TryGetFSharpObsoleteInfo g attribs : ObsoleteDiagnosticInfo option =
    capturingLogger.LogDebug(">>> Entering TryGetFSharpObsoleteInfo(g={G},attribs={Attribs},ObsoleteDiagnosticInfo={ObsoleteDiagnosticInfo},option={Option})", g, attribs, ObsoleteDiagnosticInfo, option)
    // [<Obsolete>]
    // [<Obsolete("Message")>]
    // [<Obsolete("Message", true)>]
    // [<Obsolete("Message", DiagnosticId = "DiagnosticId")>]
    // [<Obsolete("Message", DiagnosticId = "DiagnosticId", UrlFormat = "UrlFormat")>]
    // [<Obsolete(DiagnosticId = "DiagnosticId")>]
    // [<Obsolete(DiagnosticId = "DiagnosticId", UrlFormat = "UrlFormat")>]
    // [<Obsolete("Message", true, DiagnosticId = "DiagnosticId")>]
    // [<Obsolete("Message", true, DiagnosticId = "DiagnosticId", UrlFormat = "UrlFormat")>]
    // Constructors deciding on IsError and Message properties.
    match TryFindFSharpAttribute g g.attrib_SystemObsolete attribs with
    | Some(Attrib(unnamedArgs = [ AttribStringArg s ]; propVal = namedArgs)) ->
        let diagnosticId, urlFormat = extractObsoleteAttributeInfo namedArgs
        Some(ObsoleteDiagnosticInfo(false, diagnosticId, Some s, urlFormat))

    | Some(Attrib(unnamedArgs = [ AttribStringArg s; AttribBoolArg(isError) ]; propVal = namedArgs)) -> 
        let diagnosticId, urlFormat = extractObsoleteAttributeInfo namedArgs
        capturingLogger.LogDebug("<<< Exiting TryGetFSharpObsoleteInfo(g={G},attribs={Attribs},ObsoleteDiagnosticInfo={ObsoleteDiagnosticInfo},option={Option})", g, attribs, ObsoleteDiagnosticInfo, option)
        Some(ObsoleteDiagnosticInfo(isError, diagnosticId, Some s, urlFormat))

    // Only DiagnosticId, UrlFormat
    | Some(Attrib(propVal = namedArgs)) ->
        let diagnosticId, urlFormat = extractObsoleteAttributeInfo namedArgs
        Some(ObsoleteDiagnosticInfo(false, diagnosticId, None, urlFormat))

    | None -> None

let private CheckObsoleteAttributes g attribs m =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckObsoleteAttributes(g={G},attribs={Attribs},m={M})", g, attribs, m)
        match TryGetFSharpObsoleteInfo g attribs with
            capturingLogger.LogDebug("<<< Exiting CheckObsoleteAttributes(g={G},attribs={Attribs},m={M})", g, attribs, m)
        | Some _ as diag ->
            do! reportObsoleteDiagnostic m diag
        | _ -> ()
    }
    
let private CheckCompilerMessageAttribute g attribs m =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckCompilerMessageAttribute(g={G},attribs={Attribs},m={M})", g, attribs, m)
        match attribs with
            capturingLogger.LogDebug("<<< Exiting CheckCompilerMessageAttribute(g={G},attribs={Attribs},m={M})", g, attribs, m)
        | EntityAttrib g WellKnownEntityAttributes.CompilerMessageAttribute (Attrib(unnamedArgs= [ AttribStringArg s ; AttribInt32Arg n ]; propVal= namedArgs)) ->
            let msg = UserCompilerMessage(RichText.mkText s, n, m)
            capturingLogger.LogDebug("CheckCompilerMessageAttribute(g={G},attribs={Attribs},m={M}): msg → {Msg}", g, attribs, m, msg)
            let isError = 
                capturingLogger.LogDebug(">>> Entering isError()")
                match namedArgs with 
                    capturingLogger.LogDebug("<<< Exiting isError()")
                | ExtractAttribNamedArg "IsError" (AttribBoolArg v) -> v 
                | _ -> false 
            // If we are using a compiler that supports nameof then error 3501 is always suppressed.
            // See attribute on FSharp.Core 'nameof'
            if n = 3501 then
                ()
            elif isError && (not g.compilingFSharpCore || n <> 1204) then
                do! ErrorD msg 
            else
                do! WarnD msg
        | _ -> 
            ()
    }
    
let private CheckFSharpExperimentalAttribute g attribs m =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckFSharpExperimentalAttribute(g={G},attribs={Attribs},m={M})", g, attribs, m)
        match attribs with
            capturingLogger.LogDebug("<<< Exiting CheckFSharpExperimentalAttribute(g={G},attribs={Attribs},m={M})", g, attribs, m)
        // [<Experimental("Message")>]
        | EntityAttrib g WellKnownEntityAttributes.ExperimentalAttribute (Attrib(unnamedArgs= [ AttribStringArg(s) ])) ->
            let isExperimentalAttributeDisabled (s:string) =
                capturingLogger.LogDebug(">>> Entering isExperimentalAttributeDisabled(s={S})", s)
                if g.compilingFSharpCore then
                    capturingLogger.LogDebug("<<< Exiting isExperimentalAttributeDisabled(s={S})", s)
                    true
                else
                    g.langVersion.IsPreviewEnabled && (s.IndexOf("--langversion:preview", StringComparison.OrdinalIgnoreCase) >= 0)
            if not (isExperimentalAttributeDisabled s) then
                do! WarnD(Experimental(Some s, None, None, m))
        // Empty constructor is not allowed.
        | _ -> ()
    }
    
let private CheckUnverifiableAttribute g attribs m  =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckUnverifiableAttribute(g={G},attribs={Attribs},m={M})", g, attribs, m)
        match attribs with
            capturingLogger.LogDebug("<<< Exiting CheckUnverifiableAttribute(g={G},attribs={Attribs},m={M})", g, attribs, m)
        | EntityAttrib g WellKnownEntityAttributes.UnverifiableAttribute _ -> 
            do! WarnD(PossibleUnverifiableCode(m))
        | _ -> ()
    }

/// Check F# attributes for 'ObsoleteAttribute', 'CompilerMessageAttribute' and 'ExperimentalAttribute',
/// returning errors and warnings as data
let CheckFSharpAttributes (g:TcGlobals) attribs m =
    if isNil attribs then CompleteD
    else
        trackErrors {
        capturingLogger.LogDebug(">>> Entering CheckFSharpAttributes(g={G})", g)
            do! CheckObsoleteAttributes g attribs m
            capturingLogger.LogDebug("<<< Exiting CheckFSharpAttributes(g={G})", g)
            do! CheckCompilerMessageAttribute g attribs m
            do! CheckFSharpExperimentalAttribute g attribs m
            do! CheckUnverifiableAttribute g attribs m
        }

#if !NO_TYPEPROVIDERS
let TryGetProvidedObsoleteInfo (g: TcGlobals) m (provAttribs: Tainted<IProvidedCustomAttributeProvider>) : ObsoleteDiagnosticInfo option =
    capturingLogger.LogDebug(">>> Entering TryGetProvidedObsoleteInfo(g={G})", g)
    let (AttribInfo(tref, _)) = g.attrib_SystemObsolete
    capturingLogger.LogDebug("<<< Exiting TryGetProvidedObsoleteInfo(g={G})", g)
    match provAttribs.PUntaint(_.GetAttributeConstructorArgs(provAttribs.TypeProvider.PUntaintNoFailure(id), tref.FullName), m) with
    | Some([ Some (:? string as msg) ], _) ->
        Some(ObsoleteDiagnosticInfo(false, None, Some msg, None))

    | Some([ Some (:? string as msg); Some (:? bool as isError) ], _) ->
        Some(ObsoleteDiagnosticInfo(isError, None, Some msg, None))

    | Some _ ->
        Some(ObsoleteDiagnosticInfo(false, None, None, None))

    | _ -> None

/// Check a list of provided attributes for 'ObsoleteAttribute', returning errors and warnings as data
let private CheckProvidedAttributes (g: TcGlobals) m (provAttribs: Tainted<IProvidedCustomAttributeProvider>) =
    capturingLogger.LogDebug(">>> Entering CheckProvidedAttributes(g={G})", g)
    TryGetProvidedObsoleteInfo g m provAttribs |> reportObsoleteDiagnostic m
#endif

/// Indicate if IL attributes contain 'ObsoleteAttribute'. Used to suppress the item in intellisense.
/// Uses cached well-known flags for O(1) check when ILAttributesStored is available.
/// See also: CheckILAttributesForUnseen for the non-cached variant on ILAttributes.
let CheckILAttributesForUnseenStored (g: TcGlobals) (cattrsStored: ILAttributesStored) =
    capturingLogger.LogDebug(">>> Entering CheckILAttributesForUnseenStored(g={G})", g)
    if cattrsStored.HasWellKnownAttribute(g, WellKnownILAttributes.ObsoleteAttribute) then
        capturingLogger.LogDebug("<<< Exiting CheckILAttributesForUnseenStored(g={G})", g)
        not (cattrsStored.HasWellKnownAttribute(g, WellKnownILAttributes.IsByRefLikeAttribute))
    else
        false

/// Indicate if a list of IL attributes contains 'ObsoleteAttribute'. Used to suppress the item in intellisense.
/// Non-cached variant operating on ILAttributes directly. See CheckILAttributesForUnseenStored for cached version.
let CheckILAttributesForUnseen (cattrs: ILAttributes) =
    capturingLogger.LogDebug(">>> Entering CheckILAttributesForUnseen(cattrs={Cattrs})", cattrs)
    cattrs.HasWellKnownAttribute(WellKnownILAttributes.ObsoleteAttribute)
    capturingLogger.LogDebug("<<< Exiting CheckILAttributesForUnseen(cattrs={Cattrs})", cattrs)
    && not (cattrs.HasWellKnownAttribute(WellKnownILAttributes.IsByRefLikeAttribute))

/// Checks the attributes for CompilerMessageAttribute, which has an IsHidden argument that allows
/// items to be suppressed from intellisense.
let CheckFSharpAttributesForHidden g attribs = 
    capturingLogger.LogDebug(">>> Entering CheckFSharpAttributesForHidden(g={G},attribs={Attribs})", g, attribs)
    not (isNil attribs) &&         
    (match attribs with
        | EntityAttrib g WellKnownEntityAttributes.CompilerMessageAttribute (Attrib(_, _, _, ExtractAttribNamedArg "IsHidden" (AttribBoolArg v), _, _, _)) -> v
        | _ -> false)
    || 
    (match attribs with
     | EntityAttrib g WellKnownEntityAttributes.EditorBrowsableAttribute (Attrib(_, _, [AttribInt32Arg state], _, _, _, _)) ->
       capturingLogger.LogDebug("<<< Exiting CheckFSharpAttributesForHidden(g={G},attribs={Attribs})", g, attribs)
       state = int System.ComponentModel.EditorBrowsableState.Never
     | _ -> false)

/// Indicate if a list of F# attributes contains 'ObsoleteAttribute'. Used to suppress the item in intellisense.
let CheckFSharpAttributesForObsolete (g: TcGlobals) attribs =
    capturingLogger.LogDebug(">>> Entering CheckFSharpAttributesForObsolete(g={G})", g)
    not (isNil attribs)
    && (attribsHaveEntityFlag g WellKnownEntityAttributes.ObsoleteAttribute attribs)
    && // Exclude types marked with IsByRefLikeAttribute from being considered obsolete,
       // even if ObsoleteAttribute is present. This avoids improper suppression of types
       capturingLogger.LogDebug("<<< Exiting CheckFSharpAttributesForObsolete(g={G})", g)
       // like Span and ReadOnlySpan in completion lists due to their dual attributes.
    not (attribsHaveEntityFlag g WellKnownEntityAttributes.IsByRefLikeAttribute attribs)

/// Indicates if a list of F# attributes contains 'ObsoleteAttribute' or CompilerMessageAttribute', which has an IsHidden argument
/// May be used to suppress items from intellisense.
let CheckFSharpAttributesForUnseen g attribs allowObsolete = 
    capturingLogger.LogDebug(">>> Entering CheckFSharpAttributesForUnseen(g={G},attribs={Attribs},allowObsolete={AllowObsolete})", g, attribs, allowObsolete)
    not (isNil attribs) &&         
    capturingLogger.LogDebug("<<< Exiting CheckFSharpAttributesForUnseen(g={G},attribs={Attribs},allowObsolete={AllowObsolete})", g, attribs, allowObsolete)
    (not allowObsolete && CheckFSharpAttributesForObsolete g attribs || CheckFSharpAttributesForHidden g attribs)
      
#if !NO_TYPEPROVIDERS
/// Indicate if a list of provided attributes contains 'ObsoleteAttribute'. Used to suppress the item in intellisense.
let CheckProvidedAttributesForUnseen (provAttribs: Tainted<IProvidedCustomAttributeProvider>) m = 
    capturingLogger.LogDebug(">>> Entering CheckProvidedAttributesForUnseen(provAttribs={ProvAttribs})", provAttribs)
    provAttribs.PUntaint((fun a -> a.GetAttributeConstructorArgs(provAttribs.TypeProvider.PUntaintNoFailure(id), !! typeof<ObsoleteAttribute>.FullName).IsSome), m)
#endif

/// Check the attributes associated with a property, returning warnings and errors as data.
let CheckPropInfoAttributes pinfo m = 
    capturingLogger.LogDebug(">>> Entering CheckPropInfoAttributes(pinfo=<redacted>,m={M})", m)
    match pinfo with
        capturingLogger.LogDebug("<<< Exiting CheckPropInfoAttributes(pinfo=<redacted>,m={M})", m)
    | ILProp(ILPropInfo(_, pdef)) -> CheckILAttributes pinfo.TcGlobals false pdef.CustomAttrs m
    | FSProp(g, _, Some vref, _) 
    | FSProp(g, _, _, Some vref) -> CheckFSharpAttributes g vref.Attribs m
    | FSProp _ -> failwith "CheckPropInfoAttributes: unreachable"
#if !NO_TYPEPROVIDERS
    | ProvidedProp (amap, pi, m) ->  
        CheckProvidedAttributes amap.g m (pi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m))
#endif

let TryGetPropObsoleteInfo pinfo =
    capturingLogger.LogDebug(">>> Entering TryGetPropObsoleteInfo(pinfo=<redacted>)")
    match pinfo with
        capturingLogger.LogDebug("<<< Exiting TryGetPropObsoleteInfo(pinfo=<redacted>)")
    | ILProp(ILPropInfo(_, pdef)) -> TryGetILObsoleteInfo pinfo.TcGlobals false pdef.CustomAttrs
    | FSProp(g, _, Some vref, _) 
    | FSProp(g, _, _, Some vref) -> TryGetFSharpObsoleteInfo g vref.Attribs
    | FSProp _ -> failwith "CheckPropInfoAttributes: unreachable"
#if !NO_TYPEPROVIDERS
    | ProvidedProp (amap, pi, m) ->
        TryGetProvidedObsoleteInfo amap.g m (pi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m)) 
#endif
      
/// Check the attributes associated with a IL field, returning warnings and errors as data.
let CheckILFieldAttributes g (finfo: ILFieldInfo) m = 
    capturingLogger.LogDebug(">>> Entering CheckILFieldAttributes(g={G},finfo={Finfo})", g, finfo)
    match finfo with 
        capturingLogger.LogDebug("<<< Exiting CheckILFieldAttributes(g={G},finfo={Finfo})", g, finfo)
    | ILFieldInfo(_, pd) -> 
        CheckILAttributes g false pd.CustomAttrs m |> CommitOperationResult
#if !NO_TYPEPROVIDERS
    | ProvidedField (amap, fi, m) -> 
        CheckProvidedAttributes amap.g m (fi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m)) |> CommitOperationResult
#endif

let TryGetILFieldObsoleteInfo g (finfo : ILFieldInfo) =
    capturingLogger.LogDebug(">>> Entering TryGetILFieldObsoleteInfo(g={G},finfo={Finfo})", g, finfo)
    match finfo with 
        capturingLogger.LogDebug("<<< Exiting TryGetILFieldObsoleteInfo(g={G},finfo={Finfo})", g, finfo)
    | ILFieldInfo(_, pd) -> TryGetILObsoleteInfo g false pd.CustomAttrs
#if !NO_TYPEPROVIDERS
    | ProvidedField (amap, fi, m) -> 
        TryGetProvidedObsoleteInfo amap.g m (fi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m))
#endif

/// Check the attributes on an entity, returning errors and warnings as data.
let CheckEntityAttributes g (tcref: TyconRef) m =    
    if tcref.IsILTycon then
        CheckILAttributes g (isByrefLikeTyconRef g m tcref) tcref.ILTyconRawMetadata.CustomAttrs m
    else
        capturingLogger.LogDebug("<<< Exiting CheckEntityAttributes(g={G},tcref={Tcref})", g, tcref)
        CheckFSharpAttributes g tcref.Attribs m

let TryGetEntityObsoleteInfo g (tcref: TyconRef) =
    capturingLogger.LogDebug(">>> Entering TryGetEntityObsoleteInfo(g={G},tcref={Tcref})", g, tcref)
    if tcref.IsILTycon then
        capturingLogger.LogDebug("<<< Exiting TryGetEntityObsoleteInfo(g={G},tcref={Tcref})", g, tcref)
        TryGetILObsoleteInfo g (isByrefLikeTyconRef g range0 tcref) tcref.ILTyconRawMetadata.CustomAttrs
    else
        TryGetFSharpObsoleteInfo g tcref.Attribs
    
let CheckILEventAttributes g (tcref: TyconRef) cattrs m  =    
    capturingLogger.LogDebug(">>> Entering CheckILEventAttributes(g={G},tcref={Tcref})", g, tcref)
    CheckILAttributes g (isByrefLikeTyconRef g m tcref) cattrs m

let TryGetEventObsoleteInfo (einfo: EventInfo) =
    capturingLogger.LogDebug(">>> Entering TryGetEventObsoleteInfo(einfo={Einfo})", einfo)
    match einfo with
        capturingLogger.LogDebug("<<< Exiting TryGetEventObsoleteInfo(einfo={Einfo})", einfo)
    | ILEvent(ILEventInfo(_, ilEventDef)) -> TryGetILObsoleteInfo einfo.TcGlobals false ilEventDef.CustomAttrs 
    | _ -> None

let CheckUnitOfMeasureAttributes g (measure: Measure) = 
    capturingLogger.LogDebug(">>> Entering CheckUnitOfMeasureAttributes(g={G},measure={Measure})", g, measure)
    let checkAttribs tm m =
        capturingLogger.LogDebug(">>> Entering checkAttribs(tm={Tm},m={M})", tm, m)
        let attribs =
            capturingLogger.LogDebug(">>> Entering attribs()")
            ListMeasureConOccsWithNonZeroExponents g true tm
            |> List.map fst
            |> List.map(_.Attribs)
            capturingLogger.LogDebug("<<< Exiting attribs()")
            |> List.concat

        CheckFSharpAttributes g attribs m |> CommitOperationResult
                
    match measure with
    | Measure.Const(range = m) -> checkAttribs measure m
    | Measure.Inv ms -> checkAttribs measure ms.Range
    | Measure.One(m) -> checkAttribs measure m
    | Measure.RationalPower(measure = ms1) -> checkAttribs measure ms1.Range
    | Measure.Prod(measure1= ms1; measure2= ms2) ->
        checkAttribs ms1 ms1.Range
        checkAttribs ms2 ms2.Range
    | Measure.Var(typar) -> checkAttribs measure typar.Range

/// Check the attributes associated with a method, returning warnings and errors as data.
let CheckMethInfoAttributes g m tyargsOpt (minfo: MethInfo) =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckMethInfoAttributes(g={G},m={M},tyargsOpt={TyargsOpt},minfo={Minfo})", g, m, tyargsOpt, minfo)
        match stripTyEqns g minfo.ApparentEnclosingAppType with
            capturingLogger.LogDebug("<<< Exiting CheckMethInfoAttributes(g={G},m={M},tyargsOpt={TyargsOpt},minfo={Minfo})", g, m, tyargsOpt, minfo)
        | TType_app(tcref, _, _) -> do! CheckEntityAttributes g tcref m 
        | _ -> ()

        let search =
            BindMethInfoAttributes m minfo 
                (fun ilAttribs -> Some(CheckILAttributes g false ilAttribs m)) 
                (fun fsAttribs -> 
                    let res =
                        trackErrors {
                        capturingLogger.LogDebug(">>> Entering search()")
                             do! CheckFSharpAttributes g fsAttribs m
                             capturingLogger.LogDebug(">>> Entering res()")
                             if Option.isNone tyargsOpt && (attribsHaveValFlag g WellKnownValAttributes.RequiresExplicitTypeArgumentsAttribute fsAttribs) then
                                capturingLogger.LogDebug("<<< Exiting res()")
                                capturingLogger.LogDebug("<<< Exiting search()")
                                do! ErrorD(Error(FSComp.SR.tcFunctionRequiresExplicitTypeArguments(RichText.mkMethod minfo.LogicalName), m))
                        }
                        
                    Some res) 
#if !NO_TYPEPROVIDERS
                (fun provAttribs -> Some (CheckProvidedAttributes g m provAttribs)) 
#else
                (fun _provAttribs -> None)
#endif 
        match search with
        | Some res -> do! res
        | None -> () // no attribute = no errors 
}

let TryGetMethodObsoleteInfo minfo =
    capturingLogger.LogDebug(">>> Entering TryGetMethodObsoleteInfo(minfo={Minfo})", minfo)
    BindMethInfoAttributes range0 minfo
    capturingLogger.LogDebug("<<< Exiting TryGetMethodObsoleteInfo(minfo={Minfo})", minfo)
        (TryGetILObsoleteInfo minfo.TcGlobals false)
        (TryGetFSharpObsoleteInfo minfo.TcGlobals)
#if !NO_TYPEPROVIDERS
        (TryGetProvidedObsoleteInfo minfo.TcGlobals range0)
#else
        (fun _provAttribs -> None)
#endif 

/// Indicate if a method has 'Obsolete', 'CompilerMessageAttribute' or 'TypeProviderEditorHideMethodsAttribute'. 
/// Used to suppress the item in intellisense.
let MethInfoIsUnseen g (m: range) (ty: TType) minfo allowObsolete = 
    capturingLogger.LogDebug(">>> Entering MethInfoIsUnseen(g={G},m={M},ty={Ty})", g, m, ty)
    let isUnseenByObsoleteAttrib () =
        capturingLogger.LogDebug(">>> Entering isUnseenByObsoleteAttrib()")
        match BindMethInfoAttributes m minfo 
        capturingLogger.LogDebug("<<< Exiting isUnseenByObsoleteAttrib()")
                (fun ilAttribs -> Some(not allowObsolete && CheckILAttributesForUnseen ilAttribs)) 
                (fun fsAttribs -> Some(CheckFSharpAttributesForUnseen g fsAttribs allowObsolete))
#if !NO_TYPEPROVIDERS
                (fun provAttribs -> Some(not allowObsolete && CheckProvidedAttributesForUnseen provAttribs m))
#else
                (fun _provAttribs -> None)
#endif
                    with
        | Some res -> res
        | None -> false

    let isUnseenByHidingAttribute () = 
#if !NO_TYPEPROVIDERS
        not (isObjTyAnyNullness g ty) &&
        isAppTy g ty &&
        isObjTyAnyNullness g minfo.ApparentEnclosingType &&
        let tcref = tcrefOfAppTy g ty 
        match tcref.TypeReprInfo with 
        | TProvidedTypeRepr info -> 
            info.ProvidedType.PUntaint((fun st -> (st :> IProvidedCustomAttributeProvider).GetHasTypeProviderEditorHideMethodsAttribute(info.ProvidedType.TypeProvider.PUntaintNoFailure(id))), m)
        | _ -> 
        // This attribute check is done by name to ensure compilation doesn't take a dependency 
        // on Microsoft.FSharp.Core.CompilerServices.TypeProviderEditorHideMethodsAttribute.
        //
        // We are only interested in filtering out the method on System.Object, so it is sufficient
        // just to look at the attributes on IL methods.
        if tcref.IsILTycon then 
                tcref.ILTyconRawMetadata.CustomAttrs.AsArray()
                |> Array.exists (fun attr -> attr.Method.DeclaringType.TypeSpec.Name = !! typeof<TypeProviderEditorHideMethodsAttribute>.FullName)
        else 
            false
#else
        ty |> ignore
        false
#endif

    isUnseenByObsoleteAttrib () || isUnseenByHidingAttribute ()

/// Indicate if a property has 'Obsolete' or 'CompilerMessageAttribute'.
/// Used to suppress the item in intellisense.
let PropInfoIsUnseen _m allowObsolete pinfo = 
    capturingLogger.LogDebug(">>> Entering PropInfoIsUnseen(_m={_m},allowObsolete={AllowObsolete},pinfo=<redacted>)", _m, allowObsolete)
    match pinfo with
        capturingLogger.LogDebug("<<< Exiting PropInfoIsUnseen(_m={_m},allowObsolete={AllowObsolete},pinfo=<redacted>)", _m, allowObsolete)
    | ILProp (ILPropInfo(_, pdef) as ilpinfo) -> 
        // Properties on .NET tuple types are resolvable but unseen
        isAnyTupleTy pinfo.TcGlobals ilpinfo.ILTypeInfo.ToType || 
        CheckILAttributesForUnseen pdef.CustomAttrs
    | FSProp (g, _, Some vref, _) 
    | FSProp (g, _, _, Some vref) -> CheckFSharpAttributesForUnseen g vref.Attribs allowObsolete
    | FSProp _ -> failwith "CheckPropInfoAttributes: unreachable"
#if !NO_TYPEPROVIDERS
    | ProvidedProp (_amap, pi, m) -> 
        CheckProvidedAttributesForUnseen (pi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m)) m
#endif

/// Indicate if an ILFieldInfo has 'Obsolete' attribute.
/// Used to suppress the item in intellisense.
let ILFieldInfoIsUnseen (finfo: ILFieldInfo) =
    capturingLogger.LogDebug(">>> Entering ILFieldInfoIsUnseen(finfo={Finfo})", finfo)
    match finfo with
        capturingLogger.LogDebug("<<< Exiting ILFieldInfoIsUnseen(finfo={Finfo})", finfo)
    | ILFieldInfo(_, fdef) -> CheckILAttributesForUnseen fdef.CustomAttrs
#if !NO_TYPEPROVIDERS
    | ProvidedField(_amap, fi, m) ->
        CheckProvidedAttributesForUnseen (fi.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m)) m
#endif

/// Indicate if an EventInfo has 'Obsolete' or 'CompilerMessageAttribute'.
/// Used to suppress the item in intellisense.
let EventInfoIsUnseen allowObsolete (einfo: EventInfo) =
    capturingLogger.LogDebug(">>> Entering EventInfoIsUnseen(allowObsolete={AllowObsolete},einfo={Einfo})", allowObsolete, einfo)
    match einfo with
        capturingLogger.LogDebug("<<< Exiting EventInfoIsUnseen(allowObsolete={AllowObsolete},einfo={Einfo})", allowObsolete, einfo)
    | ILEvent(ILEventInfo(_, ilEventDef)) -> CheckILAttributesForUnseen ilEventDef.CustomAttrs
    | FSEvent(g, _, addValRef, _) -> CheckFSharpAttributesForUnseen g addValRef.Attribs allowObsolete
#if !NO_TYPEPROVIDERS
    | ProvidedEvent(_amap, ei, m) ->
        CheckProvidedAttributesForUnseen (ei.PApply((fun st -> (st :> IProvidedCustomAttributeProvider)), m)) m
#endif

/// Check the attributes on a union case, returning errors and warnings as data.
let CheckUnionCaseAttributes g (x:UnionCaseRef) m =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckUnionCaseAttributes(g={G},x={X})", g, x)
        do! CheckEntityAttributes g x.TyconRef m
        capturingLogger.LogDebug("<<< Exiting CheckUnionCaseAttributes(g={G},x={X})", g, x)
        do! CheckFSharpAttributes g x.Attribs m
    }

/// Check the attributes on a record field, returning errors and warnings as data.
let CheckRecdFieldAttributes g (x:RecdFieldRef) m =
    trackErrors {
    capturingLogger.LogDebug(">>> Entering CheckRecdFieldAttributes(g={G},x={X})", g, x)
        do! CheckEntityAttributes g x.TyconRef m 
        capturingLogger.LogDebug("<<< Exiting CheckRecdFieldAttributes(g={G},x={X})", g, x)
        do! CheckFSharpAttributes g x.PropertyAttribs m
        do! CheckFSharpAttributes g x.RecdField.FieldAttribs m
    }

/// Check the attributes on an F# value, returning errors and warnings as data.
let CheckValAttributes g (x:ValRef) m =
    capturingLogger.LogDebug(">>> Entering CheckValAttributes(g={G},x={X})", g, x)
    CheckFSharpAttributes g x.Attribs m

/// Check the attributes on a record field, returning errors and warnings as data.
let CheckRecdFieldInfoAttributes g (x:RecdFieldInfo) m =
    capturingLogger.LogDebug(">>> Entering CheckRecdFieldInfoAttributes(g={G},x={X})", g, x)
    CheckRecdFieldAttributes g x.RecdFieldRef m

// Identify any security attributes
let IsSecurityAttribute (g: TcGlobals) amap (casmap : IDictionary<Stamp, bool>) (Attrib(tcref, _, _, _, _, _, _)) m =
    capturingLogger.LogDebug(">>> Entering IsSecurityAttribute(g={G})", g)
    // There's no CAS on Silverlight, so we have to be careful here
    capturingLogger.LogDebug("<<< Exiting IsSecurityAttribute(g={G})", g)
    match g.attrib_SecurityAttribute with
    | None -> false
    | Some attr ->
        match attr.TyconRef.TryDeref with
        | ValueSome _ -> 
            let tcs = tcref.Stamp
            match casmap.TryGetValue tcs with
            | true, c -> c
            | _ ->
                let exists = ExistsInEntireHierarchyOfType (fun t -> typeEquiv g t (mkWoNullAppTy attr.TyconRef [])) g amap m AllowMultiIntfInstantiations.Yes (mkWoNullAppTy tcref [])          
                capturingLogger.LogDebug("IsSecurityAttribute(g={G}): exists → {Exists}", g, exists)
                casmap[tcs] <- exists
                exists
        | ValueNone -> false  

let IsSecurityCriticalAttribute g (Attrib(tcref, _, _, _, _, _, _)) =
    capturingLogger.LogDebug(">>> Entering IsSecurityCriticalAttribute(g={G})", g)
    (tyconRefEq g tcref g.attrib_SecurityCriticalAttribute.TyconRef || tyconRefEq g tcref g.attrib_SecuritySafeCriticalAttribute.TyconRef)

// Identify any AssemblyVersion attributes
let IsAssemblyVersionAttribute (g: TcGlobals) (Attrib(tcref, _, _, _, _, _, _)) =
    capturingLogger.LogDebug(">>> Entering IsAssemblyVersionAttribute(g={G})", g)

    capturingLogger.LogDebug("<<< Exiting IsAssemblyVersionAttribute(g={G})", g)
    match g.TryFindSysAttrib("System.Reflection.AssemblyVersionAttribute") with
    | None -> false
    | Some attr ->
        attr.TyconRef.CompiledRepresentationForNamedType.QualifiedName = tcref.CompiledRepresentationForNamedType.QualifiedName
