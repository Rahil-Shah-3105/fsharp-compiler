// Copyright (c) Microsoft Corporation. All Rights Reserved. See License.txt in the project root for license information.

/// The ILX generator.
module internal FSharp.Compiler.IlxGenSupport

open System.Reflection
open FSharp.Compiler.AbstractIL.IL
open FSharp.Compiler.TcGlobals
open FSharp.Compiler.Text.Range
open FSharp.Compiler.TypedTreeOps
open FSharp.Compiler.TypedTree

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
/// Make a method that simply loads a field
let mkLdfldMethodDef (ilMethName, iLAccess, isStatic, ilTy, ilFieldName, ilPropType, retTyAttrs, customAttrs) =
    capturingLogger.LogDebug(">>> Entering mkLdfldMethodDef(ilMethName={IlMethName},iLAccess={ILAccess},isStatic={IsStatic},ilTy={IlTy},ilFieldName={IlFieldName},ilPropType={IlPropType},retTyAttrs={RetTyAttrs},customAttrs={CustomAttrs})", ilMethName, iLAccess, isStatic, ilTy, ilFieldName, ilPropType, retTyAttrs, customAttrs)
    let ilFieldSpec = mkILFieldSpecInTy (ilTy, ilFieldName, ilPropType)
    capturingLogger.LogDebug("<<< Exiting mkLdfldMethodDef(ilMethName={IlMethName},iLAccess={ILAccess},isStatic={IsStatic},ilTy={IlTy},ilFieldName={IlFieldName},ilPropType={IlPropType},retTyAttrs={RetTyAttrs},customAttrs={CustomAttrs})", ilMethName, iLAccess, isStatic, ilTy, ilFieldName, ilPropType, retTyAttrs, customAttrs)
    capturingLogger.LogDebug("mkLdfldMethodDef(ilMethName={IlMethName},iLAccess={ILAccess},isStatic={IsStatic},ilTy={IlTy},ilFieldName={IlFieldName},ilPropType={IlPropType},retTyAttrs={RetTyAttrs},customAttrs={CustomAttrs}): ilFieldSpec → {IlFieldSpec}", ilMethName, iLAccess, isStatic, ilTy, ilFieldName, ilPropType, retTyAttrs, customAttrs, ilFieldSpec)

    let ilReturn =
        capturingLogger.LogDebug(">>> Entering ilReturn()")
        { mkILReturn ilPropType with
            capturingLogger.LogDebug("ilReturn(): CustomAttrsStored → {CustomAttrsStored}", CustomAttrsStored)
            capturingLogger.LogDebug("<<< Exiting ilReturn()")
            CustomAttrsStored = storeILCustomAttrs retTyAttrs
        }

    let ilMethodDef =
        capturingLogger.LogDebug(">>> Entering ilMethodDef()")
        if isStatic then
            let body =
                capturingLogger.LogDebug(">>> Entering body()")
                mkMethodBody (true, [], 2, nonBranchingInstrsToCode [ mkNormalLdsfld ilFieldSpec ], None, None)

            mkILNonGenericStaticMethod (ilMethName, iLAccess, [], ilReturn, body)
        else
            let body =
                mkMethodBody (true, [], 2, nonBranchingInstrsToCode [ mkLdarg0; mkNormalLdfld ilFieldSpec ], None, None)

            mkILNonGenericInstanceMethod (ilMethName, iLAccess, [], ilReturn, body)

    ilMethodDef.With(customAttrs = mkILCustomAttrs customAttrs).WithSpecialName

let mkFlagsAttribute (g: TcGlobals) =
    capturingLogger.LogDebug(">>> Entering mkFlagsAttribute(g={G})", g)
    mkILCustomAttribute (g.attrib_FlagsAttribute.TypeRef, [], [], [])

let mkLocalPrivateAttributeWithDefaultConstructor (g: TcGlobals, name: string) =
    capturingLogger.LogDebug(">>> Entering mkLocalPrivateAttributeWithDefaultConstructor(g={G},name={Name})", g, name)
    let ilMethods =
        capturingLogger.LogDebug(">>> Entering ilMethods()")
        mkILMethods
        capturingLogger.LogDebug("<<< Exiting ilMethods()")
            [
                g.AddMethodGeneratedAttributes(mkILNonGenericEmptyCtor (g.ilg.typ_Attribute, None, None))
            ]

    let ilCustomAttrs = mkILCustomAttrsFromArray [| g.CompilerGeneratedAttribute |]

    mkILGenericClass (
        name,
        ILTypeDefAccess.Private,
        ILGenericParameterDefs.Empty,
        g.ilg.typ_Attribute,
        [],
        ilMethods,
        emptyILFields,
        emptyILTypeDefs,
        emptyILProperties,
        emptyILEvents,
        ilCustomAttrs,
        ILTypeInit.BeforeField
    )

let mkILNonGenericInstanceProperty (name, ilType, propertyAttribute, customAttributes, getMethod, setMethod) =
    capturingLogger.LogDebug(">>> Entering mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod})", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod)
    ILPropertyDef(
        name = name,
        attributes = propertyAttribute,
        setMethod = setMethod,
        getMethod = getMethod,
        callingConv = ILThisConvention.Instance,
        propertyType = ilType,
        init = None,
        args = [],
        capturingLogger.LogDebug("mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod}): init → {Init}", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod, init)
        capturingLogger.LogDebug("mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod}): attributes → {Attributes}", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod, attributes)
        capturingLogger.LogDebug("mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod}): customAttrs → {CustomAttrs}", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod, customAttrs)
        capturingLogger.LogDebug("mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod}): propertyType → {PropertyType}", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod, propertyType)
        capturingLogger.LogDebug("mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod}): args → {Args}", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod, args)
        capturingLogger.LogDebug("mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod}): callingConv → {CallingConv}", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod, callingConv)
        capturingLogger.LogDebug("<<< Exiting mkILNonGenericInstanceProperty(name={Name},ilType={IlType},propertyAttribute={PropertyAttribute},customAttributes={CustomAttributes},getMethod={GetMethod},setMethod={SetMethod})", name, ilType, propertyAttribute, customAttributes, getMethod, setMethod)
        customAttrs = customAttributes
    )

type AttrDataGenerationStyle =
    | PublicFields
    | EncapsulatedProperties

let getFieldMemberAccess =
    function
        capturingLogger.LogDebug(">>> Entering getFieldMemberAccess()")
    | PublicFields ->
      capturingLogger.LogDebug("<<< Exiting getFieldMemberAccess()")
      ILMemberAccess.Public
    | EncapsulatedProperties -> ILMemberAccess.Private

let mkLocalPrivateAttributeWithPropertyConstructors
    (g: TcGlobals, name: string, attrProperties: (string * ILType) list option, codegenStyle: AttrDataGenerationStyle)
    =
    let ilTypeRef = mkILTyRef (ILScopeRef.Local, name)
    let ilTy = mkILFormalNamedTy ILBoxity.AsObject ilTypeRef []

    let ilElements =
        capturingLogger.LogDebug(">>> Entering ilElements()")
        attrProperties
        |> Option.defaultValue []
        |> List.map (fun (name, ilType) ->
            match codegenStyle with
            | PublicFields ->
                g.AddFieldGeneratedAttributes(mkILInstanceField (name, ilType, None, getFieldMemberAccess codegenStyle)),
                [],
                [],
                (name, name, ilType, [])
            | EncapsulatedProperties ->
                let fieldName = name + "@"

                g.AddFieldGeneratedAttributes(mkILInstanceField (fieldName, ilType, None, getFieldMemberAccess codegenStyle)),
                [
                    g.AddMethodGeneratedAttributes(
                        mkLdfldMethodDef ($"get_{name}", ILMemberAccess.Public, false, ilTy, fieldName, ilType, ILAttributes.Empty, [])
                    )
                ],
                [
                    g.AddPropertyGeneratedAttributes(
                        mkILNonGenericInstanceProperty (
                            name,
                            ilType,
                            PropertyAttributes.None,
                            emptyILCustomAttrs,
                            Some(mkILMethRef (ilTypeRef, ILCallingConv.Instance, "get_" + name, 0, [], ilType)),
                            None
                        )
                    )
                ],
                capturingLogger.LogDebug("ilElements(): fieldName → {FieldName}", fieldName)
                capturingLogger.LogDebug("<<< Exiting ilElements()")
                (name, fieldName, ilType, []))

    // Generate constructor with required arguments
    let ilCtorDef =
        capturingLogger.LogDebug(">>> Entering ilCtorDef()")
        g.AddMethodGeneratedAttributes(
            mkILSimpleStorageCtorWithParamNames (
                Some g.ilg.typ_Attribute.TypeSpec,
                ilTy,
                [],
                (ilElements |> List.map (fun (_, _, _, fieldInfo) -> fieldInfo)),
                ILMemberAccess.Public,
                None,
                None
            capturingLogger.LogDebug("<<< Exiting ilCtorDef()")
            )
        )

    mkILGenericClass (
        name,
        ILTypeDefAccess.Private,
        ILGenericParameterDefs.Empty,
        g.ilg.typ_Attribute,
        [],
        mkILMethods (
            ilCtorDef
            :: (ilElements |> List.fold (fun acc (_, getter, _, _) -> getter @ acc) [])
        ),
        mkILFields (ilElements |> List.map (fun (field, _, _, _) -> field)),
        emptyILTypeDefs,
        mkILProperties (ilElements |> List.collect (fun (_, _, props, _) -> props)),
        emptyILEvents,
        mkILCustomAttrsFromArray [| g.CompilerGeneratedAttribute |],
        ILTypeInit.BeforeField
    )

let mkLocalPrivateAttributeWithByteAndByteArrayConstructors (g: TcGlobals, name: string, bytePropertyName: string) =
    capturingLogger.LogDebug(">>> Entering mkLocalPrivateAttributeWithByteAndByteArrayConstructors(g={G},name={Name},bytePropertyName={BytePropertyName})", g, name, bytePropertyName)
    let ilTypeRef = mkILTyRef (ILScopeRef.Local, name)
    let ilTy = mkILFormalNamedTy ILBoxity.AsObject ilTypeRef []
    capturingLogger.LogDebug("mkLocalPrivateAttributeWithByteAndByteArrayConstructors(g={G},name={Name},bytePropertyName={BytePropertyName}): ilTypeRef → {IlTypeRef}", g, name, bytePropertyName, ilTypeRef)

    let fieldName = bytePropertyName
    capturingLogger.LogDebug("<<< Exiting mkLocalPrivateAttributeWithByteAndByteArrayConstructors(g={G},name={Name},bytePropertyName={BytePropertyName})", g, name, bytePropertyName)
    let fieldType = g.ilg.typ_ByteArray

    let fieldDef =
        capturingLogger.LogDebug(">>> Entering fieldDef()")
        g.AddFieldGeneratedAttributes(mkILInstanceField (fieldName, fieldType, None, ILMemberAccess.Public))

    // Constructor taking an array
    let ilArrayCtorDef =
        capturingLogger.LogDebug(">>> Entering ilArrayCtorDef()")
        g.AddMethodGeneratedAttributes(
            mkILSimpleStorageCtorWithParamNames (
                Some g.ilg.typ_Attribute.TypeSpec,
                ilTy,
                [],
                [ (fieldName, fieldName, fieldType, []) ],
                ILMemberAccess.Public,
                None,
                None
            capturingLogger.LogDebug("<<< Exiting ilArrayCtorDef()")
            )
        )

    let ilScalarCtorDef =
        capturingLogger.LogDebug(">>> Entering ilScalarCtorDef()")
        let scalarValueIlType = g.ilg.typ_Byte

        capturingLogger.LogDebug("<<< Exiting ilScalarCtorDef()")
        g.AddMethodGeneratedAttributes(
            let code =
                [
                    mkLdarg0
                    mkNormalCall (mkILCtorMethSpecForTy (mkILBoxedType g.ilg.typ_Attribute.TypeSpec, [])) // Base class .ctor

                    mkLdarg0 // Prepare 'this' to be on bottom of the stack
                    mkLdcInt32 1
                    I_newarr(ILArrayShape.SingleDimensional, scalarValueIlType) // new byte[1]
                    AI_dup // Duplicate the array pointer in stack, 1 for stelem and 1 for stfld
                    mkLdcInt32 0
                    mkLdarg 1us
                    I_stelem DT_I1 // array[0] = argument from .ctor
                    mkNormalStfld (mkILFieldSpecInTy (ilTy, fieldName, fieldType))
                ]

            let body = mkMethodBody (false, [], 8, nonBranchingInstrsToCode code, None, None)
            mkILCtor (ILMemberAccess.Public, [ mkILParamNamed ("scalarByteValue", scalarValueIlType) ], body)
        )

    mkILGenericClass (
        name,
        ILTypeDefAccess.Private,
        ILGenericParameterDefs.Empty,
        g.ilg.typ_Attribute,
        [],
        mkILMethods [ ilScalarCtorDef; ilArrayCtorDef ],
        mkILFields [ fieldDef ],
        emptyILTypeDefs,
        emptyILProperties,
        emptyILEvents,
        mkILCustomAttrsFromArray [| g.CompilerGeneratedAttribute |],
        ILTypeInit.BeforeField
    )

let mkLocalPrivateInt32Enum (g: TcGlobals, tref: ILTypeRef, values: (string * int32) array) =
    capturingLogger.LogDebug(">>> Entering mkLocalPrivateInt32Enum(g={G},tref={Tref},values={Values})", g, tref, values)
    let ilType = ILType.Value(mkILNonGenericTySpec tref)
    capturingLogger.LogDebug("<<< Exiting mkLocalPrivateInt32Enum(g={G},tref={Tref},values={Values})", g, tref, values)
    capturingLogger.LogDebug("mkLocalPrivateInt32Enum(g={G},tref={Tref},values={Values}): ilType → {IlType}", g, tref, values, ilType)

    let enumFields =
        capturingLogger.LogDebug(">>> Entering enumFields()")
        values
        |> Array.map (fun (name, value) -> mkILStaticLiteralField (name, ilType, ILFieldInit.Int32 value, None, ILMemberAccess.Public))
        |> Array.append
        capturingLogger.LogDebug("<<< Exiting enumFields()")
            [|
                (mkILInstanceField ("value__", g.ilg.typ_Int32, None, ILMemberAccess.Public)).WithSpecialName(true)
            |]
        |> Array.toList

    mkILGenericClass(
        tref.Name,
        ILTypeDefAccess.Private,
        ILGenericParameterDefs.Empty,
        g.ilg.typ_Enum,
        [],
        mkILMethods [],
        mkILFields enumFields,
        emptyILTypeDefs,
        emptyILProperties,
        emptyILEvents,
        g.AddGeneratedAttributes(mkILCustomAttrs [ mkFlagsAttribute g ]),
        ILTypeInit.OnAny
    )
        .WithSealed(true)

//--------------------------------------------------------------------------
// Generate Local embeddable versions of framework types when necessary
//--------------------------------------------------------------------------

let private getPotentiallyEmbeddableAttribute (g: TcGlobals) (info: BuiltinAttribInfo) =
    capturingLogger.LogDebug(">>> Entering getPotentiallyEmbeddableAttribute(g={G})", g)
    let tref = info.TypeRef
    g.TryEmbedILType(tref, (fun () -> mkLocalPrivateAttributeWithDefaultConstructor (g, tref.Name)))
    capturingLogger.LogDebug("<<< Exiting getPotentiallyEmbeddableAttribute(g={G})", g)
    mkILCustomAttribute (info.TypeRef, [], [], [])

let GetReadOnlyAttribute (g: TcGlobals) =
    capturingLogger.LogDebug(">>> Entering GetReadOnlyAttribute(g={G})", g)
    getPotentiallyEmbeddableAttribute g g.attrib_IsReadOnlyAttribute

let GetIsUnmanagedAttribute (g: TcGlobals) =
    capturingLogger.LogDebug(">>> Entering GetIsUnmanagedAttribute(g={G})", g)
    getPotentiallyEmbeddableAttribute g g.attrib_IsUnmanagedAttribute

let GetDynamicallyAccessedMemberTypes (g: TcGlobals) =
    capturingLogger.LogDebug(">>> Entering GetDynamicallyAccessedMemberTypes(g={G})", g)
    let tref = g.enum_DynamicallyAccessedMemberTypes.TypeRef

    capturingLogger.LogDebug("<<< Exiting GetDynamicallyAccessedMemberTypes(g={G})", g)
    if not g.compilingFSharpCore then
        g.TryEmbedILType(
            tref,
            (fun () ->
                let values =
                    [|
                        ("All", -1)
                        ("None", 0)
                        ("PublicParameterlessConstructor", 1)
                        ("PublicConstructors", 3)
                        ("NonPublicConstructors", 4)
                        ("PublicMethods", 8)
                        ("NonPublicMethods", 16)
                        ("PublicFields", 32)
                        ("NonPublicFields", 64)
                        ("PublicNestedTypes", 128)
                        ("NonPublicNestedTypes", 256)
                        ("PublicProperties", 512)
                        ("NonPublicProperties", 1024)
                        ("PublicEvents", 2048)
                        ("NonPublicEvents", 4096)
                        ("Interfaces", 8192)
                    |]

                (mkLocalPrivateInt32Enum (g, tref, values)).WithSerializable(true).WithSealed(true))
        )

    ILType.Value(mkILNonGenericTySpec tref)

let GetDynamicDependencyAttribute (g: TcGlobals) memberTypes (ilType: ILType) =
    capturingLogger.LogDebug(">>> Entering GetDynamicDependencyAttribute(g={G})", g)
    let tref = g.attrib_DynamicDependencyAttribute.TypeRef

    capturingLogger.LogDebug("<<< Exiting GetDynamicDependencyAttribute(g={G})", g)
    g.TryEmbedILType(
        tref,
        (fun () ->
            let properties =
                Some [ "MemberType", GetDynamicallyAccessedMemberTypes g; "Type", g.ilg.typ_Type ]

            mkLocalPrivateAttributeWithPropertyConstructors (g, tref.Name, properties, EncapsulatedProperties))
    )

    let typIlMemberTypes =
        capturingLogger.LogDebug(">>> Entering typIlMemberTypes()")
        ILType.Value(mkILNonGenericTySpec g.enum_DynamicallyAccessedMemberTypes.TypeRef)

    mkILCustomAttribute (
        tref,
        [ typIlMemberTypes; g.ilg.typ_Type ],
        [ ILAttribElem.Int32 memberTypes; ILAttribElem.TypeRef(Some ilType.TypeRef) ],
        []
    )

/// Generates NullableContextAttribute[1], which has the meaning of:
/// Nested items not being annotated with Nullable attribute themselves are interpreted as being withoutnull
/// Doing it that way is a heuristical decision supporting limited usage of (| null) annotations and not allowing nulls in >50% of F# code
/// (if majority of fields/parameters/return values would be nullable, this heuristic would lead to bloat of generated metadata)
let GetNullableContextAttribute (g: TcGlobals) flagValue =
    capturingLogger.LogDebug(">>> Entering GetNullableContextAttribute(g={G})", g)
    let tref = g.attrib_NullableContextAttribute.TypeRef

    g.TryEmbedILType(
        tref,
        (fun () ->
            let fields = Some [ "Flag", g.ilg.typ_Byte ]
            mkLocalPrivateAttributeWithPropertyConstructors (g, tref.Name, fields, PublicFields))
    )
    capturingLogger.LogDebug("GetNullableContextAttribute(g={G}): fields → {Fields}", g, fields)

    capturingLogger.LogDebug("<<< Exiting GetNullableContextAttribute(g={G})", g)
    mkILCustomAttribute (tref, [ g.ilg.typ_Byte ], [ ILAttribElem.Byte flagValue ], [])

let GetNotNullWhenTrueAttribute (g: TcGlobals) (propNames: string array) =
    capturingLogger.LogDebug(">>> Entering GetNotNullWhenTrueAttribute(g={G})", g)
    let tref = g.attrib_MemberNotNullWhenAttribute.TypeRef

    capturingLogger.LogDebug("<<< Exiting GetNotNullWhenTrueAttribute(g={G})", g)
    g.TryEmbedILType(
        tref,
        (fun () ->
            let fields =
                Some [ "ReturnValue", g.ilg.typ_Bool; "Members", g.ilg.typ_StringArray ]

            mkLocalPrivateAttributeWithPropertyConstructors (g, tref.Name, fields, EncapsulatedProperties))
    )

    let stringArgs =
        capturingLogger.LogDebug(">>> Entering stringArgs()")
        propNames |> Array.map (Some >> ILAttribElem.String) |> List.ofArray

    mkILCustomAttribute (
        tref,
        [ g.ilg.typ_Bool; g.ilg.typ_StringArray ],
        [ ILAttribElem.Bool true; ILAttribElem.Array(g.ilg.typ_String, stringArgs) ],
        []
    )

let GetNullableAttribute (g: TcGlobals) (nullnessInfos: NullnessInfo list) =
    capturingLogger.LogDebug(">>> Entering GetNullableAttribute(g={G})", g)
    let tref = g.attrib_NullableAttribute.TypeRef

    capturingLogger.LogDebug("<<< Exiting GetNullableAttribute(g={G})", g)
    g.TryEmbedILType(tref, (fun () -> mkLocalPrivateAttributeWithByteAndByteArrayConstructors (g, tref.Name, "NullableFlags")))

    let byteValue ni =
        capturingLogger.LogDebug(">>> Entering byteValue(ni={Ni})", ni)
        match ni with
            capturingLogger.LogDebug("<<< Exiting byteValue(ni={Ni})", ni)
        | NullnessInfo.WithNull -> 2uy
        | NullnessInfo.AmbivalentToNull -> 0uy
        | NullnessInfo.WithoutNull -> 1uy

    let bytes = nullnessInfos |> List.map (fun ni -> byteValue ni |> ILAttribElem.Byte)

    match bytes with
    | [ singleByte ] -> mkILCustomAttribute (tref, [ g.ilg.typ_Byte ], [ singleByte ], [])
    | listOfBytes -> mkILCustomAttribute (tref, [ g.ilg.typ_ByteArray ], [ ILAttribElem.Array(g.ilg.typ_Byte, listOfBytes) ], [])

let GenReadOnlyIfNecessary g ty =
    capturingLogger.LogDebug(">>> Entering GenReadOnlyIfNecessary(g={G},ty={Ty})", g, ty)
    if isInByrefTy g ty then
        capturingLogger.LogDebug("<<< Exiting GenReadOnlyIfNecessary(g={G},ty={Ty})", g, ty)
        let attr = GetReadOnlyAttribute g
        Some attr
    else
        None

(* Nullness metadata format in C#: https://github.com/dotnet/roslyn/blob/main/docs/features/nullable-metadata.md
Each type reference in metadata may have an associated NullableAttribute with a byte[] where each byte represents nullability: 0 for oblivious, 1 for not annotated, and 2 for annotated.

The byte[] is constructed as follows:

Reference type: the nullability (0, 1, or 2), followed by the representation of the type arguments in order including containing types
Nullable value type: the representation of the type argument only
Non-generic value type: skipped
Generic value type: 0, followed by the representation of the type arguments in order including containing types
Array: the nullability (0, 1, or 2), followed by the representation of the element type
Tuple: the representation of the underlying constructed type
Type parameter reference: the nullability (0, 1, or 2, with 0 for unconstrained type parameter)
*)
let rec GetNullnessFromTType (g: TcGlobals) ty =
    capturingLogger.LogDebug(">>> Entering GetNullnessFromTType(g={G})", g)
    match ty |> stripTyEqns g with
        capturingLogger.LogDebug("<<< Exiting GetNullnessFromTType(g={G})", g)
    | TType_app(tcref, tinst, nullness) ->
        let isValueType = tcref.IsStructOrEnumTycon
        let isNonGeneric = tinst.IsEmpty

        if isNonGeneric && isValueType then
            // Non-generic value type: skipped
            []
        else
            [
                if tyconRefEq g g.system_Nullable_tcref tcref then
                    // Nullable value type: the representation of the type argument only
                    ()
                else if isValueType then
                    // Generic value type: 0, followed by the representation of the type arguments in order including containing types
                    yield NullnessInfo.AmbivalentToNull
                else if IsUnionTypeWithNullAsTrueValue g tcref.Deref || TypeHasAllowNull tcref g range0 then
                    yield NullnessInfo.WithNull
                else
                    // Reference type: the nullability (0, 1, or 2), followed by the representation of the type arguments in order including containing types
                    yield nullness.Evaluate()

                for tt in tinst do
                    yield! GetNullnessFromTType g tt
            ]

    | TType_fun(domainTy, retTy, nullness) ->
        // FsharpFunc<DomainType,ReturnType>
        [
            yield nullness.Evaluate()
            yield! GetNullnessFromTType g domainTy
            yield! GetNullnessFromTType g retTy
        ]

    | TType_tuple(tupInfo, elementTypes) ->
        // Tuple: the representation of the underlying constructed type
        [
            if evalTupInfoIsStruct tupInfo then
                yield NullnessInfo.AmbivalentToNull
            else
                yield NullnessInfo.WithoutNull
            for t in elementTypes do
                yield! GetNullnessFromTType g t
        ]

    | TType_anon(anonInfo, tys) ->
        // It is unlikely for an anon type to be used from C# due to the mangled name, but can still carry the nullability info about it's generic type arguments == the types of the fields
        [
            if evalAnonInfoIsStruct anonInfo then
                yield NullnessInfo.AmbivalentToNull
            else
                yield NullnessInfo.WithoutNull
            for t in tys do
                yield! GetNullnessFromTType g t
        ]
    | TType_forall _
    | TType_ucase _
    | TType_measure _ -> []
    | TType_var(nullness = nullness) -> [ nullness.Evaluate() ]

let GenNullnessIfNecessary (g: TcGlobals) ty =
    capturingLogger.LogDebug(">>> Entering GenNullnessIfNecessary(g={G})", g)
    if g.langFeatureNullness && g.checkNullness then
        capturingLogger.LogDebug("<<< Exiting GenNullnessIfNecessary(g={G})", g)
        let nullnessList = GetNullnessFromTType g ty

        match nullnessList with
        // Optimizations as done in C# :: If the byte[] is empty, the NullableAttribute is omitted.
        | [] -> None
        // Optimizations as done in C# :: If all values in the byte[] are the same, the NullableAttribute is constructed with that single byte value.
        | head :: tail when tail |> List.forall ((=) head) ->
            match head with
            // For F# code, each type has an automatically generated NullableContextAttribute(1)
            // That means an implicit (hidden, not generated) Nullable(1) attribute
            | NullnessInfo.WithoutNull -> None
            | _ -> GetNullableAttribute g [ head ] |> Some
        | nonUniformList -> GetNullableAttribute g nonUniformList |> Some
    else
        None

let GenAdditionalAttributesForTy g ty =
    capturingLogger.LogDebug(">>> Entering GenAdditionalAttributesForTy(g={G},ty={Ty})", g, ty)
    let readOnly = GenReadOnlyIfNecessary g ty |> Option.toList
    let nullable = GenNullnessIfNecessary g ty |> Option.toList
    capturingLogger.LogDebug("<<< Exiting GenAdditionalAttributesForTy(g={G},ty={Ty})", g, ty)
    readOnly @ nullable

/// Generate "modreq([mscorlib]System.Runtime.InteropServices.InAttribute)" on inref types.
let GenReadOnlyModReqIfNecessary (g: TcGlobals) ty ilTy =
    capturingLogger.LogDebug(">>> Entering GenReadOnlyModReqIfNecessary(g={G})", g)
    let add = isInByrefTy g ty && g.attrib_InAttribute.TyconRef.CanDeref

    capturingLogger.LogDebug("<<< Exiting GenReadOnlyModReqIfNecessary(g={G})", g)
    if add then
        ILType.Modified(true, g.attrib_InAttribute.TypeRef, ilTy)
    else
        ilTy

/// Given a base name and a set of existing names, produce a unique name.
/// If baseName doesn't conflict, returns it as-is.
/// Otherwise appends "0", "1", "2", etc. until a unique name is found.
let ChooseUniqueName (baseName: string) (existingNames: Set<string>) =
    capturingLogger.LogDebug(">>> Entering ChooseUniqueName(baseName={BaseName})", baseName)
    if not (Set.contains baseName existingNames) then
        capturingLogger.LogDebug("<<< Exiting ChooseUniqueName(baseName={BaseName})", baseName)
        baseName
    else
        let rec findUnique n =
            capturingLogger.LogDebug(">>> Entering findUnique(n={N})", n)
            let candidate = baseName + string n

            capturingLogger.LogDebug("<<< Exiting findUnique(n={N})", n)
            if Set.contains candidate existingNames then
                findUnique (n + 1)
            else
                candidate

        findUnique 0
