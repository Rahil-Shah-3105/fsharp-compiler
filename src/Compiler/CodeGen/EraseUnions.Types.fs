// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

/// Erase discriminated unions - types, classification, and active patterns.
[<AutoOpen>]
module internal FSharp.Compiler.AbstractIL.ILX.EraseUnionsTypes

open FSharp.Compiler.IlxGenSupport

open System.Collections.Generic
open System.Reflection
open Internal.Utilities.Library
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeOps
open FSharp.Compiler.TcGlobals
open FSharp.Compiler.AbstractIL.IL
open FSharp.Compiler.AbstractIL.ILX.Types

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
// ============================================================================
// Architecture: Two-axis classification model
//
// Every decision in this module is driven by two independent classifications:
//
// 1. UnionLayout (9 cases) — how the union TYPE is structured in IL
//    Computed once per union via classifyFromSpec / classifyFromDef.
//
// 2. CaseStorage (4 cases) — how each individual CASE is stored
//    Computed per case via classifyCaseStorage. Answers: is this case null?
//    A singleton field? Fields on root? In a nested subtype? Struct tag-only?
//
// Orthogonal concerns read from these:
//   - DataAccess (3 cases) — how callers access data (raw fields vs helpers)
//   - DiscriminationMethod (AP) — how to distinguish cases (tag/isinst/tail-null)
//
// The emit functions match on CaseStorage first (WHERE is it?), then on
// DiscriminationMethod (HOW to tell it apart?). This two-axis pattern
// ensures each function reads as a simple decision table, not a re-derivation.
// ============================================================================

/// How to access union data at a given call site.
/// Combines the per-call-site 'avoidHelpers' flag with the per-union 'HasHelpers' setting
/// into a single value computed once at the entry point.
[<RequireQualifiedAccess>]
type DataAccess =
    /// Use raw field loads/stores (intra-assembly access, or union has no helpers)
    | RawFields
    /// Use helper methods (get_Tag, get_IsXxx, NewXxx) — inter-assembly with AllHelpers
    | ViaHelpers
    /// Use list-specific helper methods (HeadOrDefault, TailOrNull naming) — inter-assembly with SpecialFSharpListHelpers
    | ViaListHelpers
    /// Use helper methods for field access, but raw discrimination for tag access — SpecialFSharpOptionHelpers
    | ViaOptionHelpers

/// Compute the access strategy from the per-call-site flag and per-union helpers setting.
let computeDataAccess (avoidHelpers: bool) (cuspec: IlxUnionSpec) =
    capturingLogger.LogDebug(">>> Entering computeDataAccess(avoidHelpers={AvoidHelpers})", avoidHelpers)
    if avoidHelpers then
        capturingLogger.LogDebug("<<< Exiting computeDataAccess(avoidHelpers={AvoidHelpers})", avoidHelpers)
        DataAccess.RawFields
    else
        match cuspec.HasHelpers with
        | IlxUnionHasHelpers.NoHelpers -> DataAccess.RawFields
        | IlxUnionHasHelpers.AllHelpers -> DataAccess.ViaHelpers
        | IlxUnionHasHelpers.SpecialFSharpOptionHelpers -> DataAccess.ViaOptionHelpers
        | IlxUnionHasHelpers.SpecialFSharpListHelpers -> DataAccess.ViaListHelpers

[<Literal>]
let TagNil = 0

[<Literal>]
let TagCons = 1

[<Literal>]
let ALT_NAME_CONS = "Cons"

[<RequireQualifiedAccess; NoComparison; NoEquality>]
type UnionLayout =
    /// F# list<'a> only. Discrimination via tail field == null.
    | FSharpList of baseTy: ILType
    /// Single case, reference type. No discrimination needed.
    | SingleCaseRef of baseTy: ILType
    /// Single case, struct. No discrimination needed.
    | SingleCaseStruct of baseTy: ILType
    /// 2-3 cases, reference, not all-nullary, no null-as-true-value. Discrimination via isinst.
    | SmallRef of baseTy: ILType
    /// 2-3 cases, reference, not all-nullary, one case represented as null. Discrimination via isinst.
    | SmallRefWithNullAsTrueValue of baseTy: ILType * nullAsTrueValueIdx: int
    /// ≥4 cases (or 2-3 all-nullary), reference, not all nullary. Discrimination via integer _tag field.
    | TaggedRef of baseTy: ILType
    /// ≥4 cases (or 2-3 all-nullary), reference, all nullary. Discrimination via integer _tag field.
    | TaggedRefAllNullary of baseTy: ILType
    /// Struct DU with >1 case, not all nullary. Discrimination via integer _tag field.
    | TaggedStruct of baseTy: ILType
    /// Struct DU with >1 case, all nullary. Discrimination via integer _tag field.
    | TaggedStructAllNullary of baseTy: ILType

let baseTyOfUnionSpec (cuspec: IlxUnionSpec) =
    capturingLogger.LogDebug(">>> Entering baseTyOfUnionSpec(cuspec={Cuspec})", cuspec)
    mkILNamedTy cuspec.Boxity cuspec.TypeRef cuspec.GenericArgs

let mkMakerName (cuspec: IlxUnionSpec) nm =
    capturingLogger.LogDebug(">>> Entering mkMakerName(cuspec={Cuspec})", cuspec)
    match cuspec.HasHelpers with
        capturingLogger.LogDebug("<<< Exiting mkMakerName(cuspec={Cuspec})", cuspec)
    | SpecialFSharpListHelpers
    | SpecialFSharpOptionHelpers -> nm // Leave 'Some', 'None', 'Cons', 'Empty' as is
    | AllHelpers
    | NoHelpers -> "New" + nm

let mkCasesTypeRef (cuspec: IlxUnionSpec) = cuspec.TypeRef

/// Core classification logic. Computes the UnionLayout for any union.
let private classifyUnion baseTy (alts: IlxUnionCase[]) nullPermitted isList isStruct =
    let allNullary = alts |> Array.forall (fun alt -> alt.IsNullary)

    match isList, alts.Length, isStruct with
    | true, _, _ -> UnionLayout.FSharpList baseTy
    | _, 1, true -> UnionLayout.SingleCaseStruct baseTy
    | _, 1, false -> UnionLayout.SingleCaseRef baseTy
    | _, n, false when n < 4 && not allNullary ->
        // Small ref union (2-3 cases, not all nullary): discriminate by isinst
        let nullAsTrueValueIdx =
            capturingLogger.LogDebug(">>> Entering nullAsTrueValueIdx()")
            if
            capturingLogger.LogDebug("<<< Exiting nullAsTrueValueIdx()")
                nullPermitted
                && alts |> Array.existsOne (fun alt -> alt.IsNullary)
                && alts |> Array.exists (fun alt -> not alt.IsNullary)
            then
                alts |> Array.tryFindIndex (fun alt -> alt.IsNullary)
            else
                None

        match nullAsTrueValueIdx with
        | Some idx -> UnionLayout.SmallRefWithNullAsTrueValue(baseTy, idx)
        | None -> UnionLayout.SmallRef baseTy
    | _ ->
        match isStruct, allNullary with
        | true, true -> UnionLayout.TaggedStructAllNullary baseTy
        | true, false -> UnionLayout.TaggedStruct baseTy
        | false, true ->
          capturingLogger.LogDebug("<<< Exiting classifyUnion(baseTy={BaseTy},alts={Alts})", baseTy, alts)
          UnionLayout.TaggedRefAllNullary baseTy
        | false, false -> UnionLayout.TaggedRef baseTy

/// Classify from an IlxUnionSpec (used in IL instruction generation).
let classifyFromSpec (cuspec: IlxUnionSpec) =
    capturingLogger.LogDebug(">>> Entering classifyFromSpec(cuspec={Cuspec})", cuspec)
    let baseTy = baseTyOfUnionSpec cuspec
    let alts = cuspec.AlternativesArray
    let nullPermitted = cuspec.IsNullPermitted
    let isList = (cuspec.HasHelpers = IlxUnionHasHelpers.SpecialFSharpListHelpers)
    capturingLogger.LogDebug("classifyFromSpec(cuspec={Cuspec}): isList → {IsList}", cuspec, isList)
    let isStruct = (cuspec.Boxity = ILBoxity.AsValue)
    capturingLogger.LogDebug("<<< Exiting classifyFromSpec(cuspec={Cuspec})", cuspec)
    capturingLogger.LogDebug("classifyFromSpec(cuspec={Cuspec}): isStruct → {IsStruct}", cuspec, isStruct)
    classifyUnion baseTy alts nullPermitted isList isStruct

/// Classify from an ILTypeDef + IlxUnionInfo (used in type definition generation).
let classifyFromDef (td: ILTypeDef) (cud: IlxUnionInfo) (baseTy: ILType) =
    capturingLogger.LogDebug(">>> Entering classifyFromDef(td={Td})", td)
    let alts = cud.UnionCases
    let nullPermitted = cud.IsNullPermitted
    let isList = (cud.HasHelpers = IlxUnionHasHelpers.SpecialFSharpListHelpers)
    capturingLogger.LogDebug("classifyFromDef(td={Td}): isList → {IsList}", td, isList)
    let isStruct = td.IsStruct
    capturingLogger.LogDebug("<<< Exiting classifyFromDef(td={Td})", td)
    classifyUnion baseTy alts nullPermitted isList isStruct

// ---- Exhaustive Active Patterns for UnionLayout ----

/// How to discriminate between cases at runtime.
let (|DiscriminateByTagField|DiscriminateByRuntimeType|DiscriminateByTailNull|NoDiscrimination|) layout =
    match layout with
    | UnionLayout.TaggedRef baseTy
    | UnionLayout.TaggedRefAllNullary baseTy
    | UnionLayout.TaggedStruct baseTy
    | UnionLayout.TaggedStructAllNullary baseTy -> DiscriminateByTagField baseTy
    | UnionLayout.SmallRef baseTy -> DiscriminateByRuntimeType(baseTy, None)
    | UnionLayout.SmallRefWithNullAsTrueValue(baseTy, nullIdx) -> DiscriminateByRuntimeType(baseTy, Some nullIdx)
    | UnionLayout.FSharpList baseTy -> DiscriminateByTailNull baseTy
    | UnionLayout.SingleCaseRef baseTy -> NoDiscrimination baseTy
    | UnionLayout.SingleCaseStruct baseTy -> NoDiscrimination baseTy

/// Does the root type have a _tag integer field?
let (|HasTagField|NoTagField|) layout =
    match layout with
    | UnionLayout.TaggedRef _
    | UnionLayout.TaggedRefAllNullary _
    | UnionLayout.TaggedStruct _
    | UnionLayout.TaggedStructAllNullary _ -> HasTagField
    | UnionLayout.SmallRef _
    | UnionLayout.SmallRefWithNullAsTrueValue _
    | UnionLayout.FSharpList _
    | UnionLayout.SingleCaseRef _
    | UnionLayout.SingleCaseStruct _ -> NoTagField

/// Is a specific case (by index) represented as null?
let inline (|CaseIsNull|CaseIsAllocated|) (layout, cidx) =
    match layout with
    | UnionLayout.SmallRefWithNullAsTrueValue(_, nullIdx) when nullIdx = cidx -> CaseIsNull
    | UnionLayout.SmallRef _
    | UnionLayout.SmallRefWithNullAsTrueValue _
    | UnionLayout.FSharpList _
    | UnionLayout.SingleCaseRef _
    | UnionLayout.SingleCaseStruct _
    | UnionLayout.TaggedRef _
    | UnionLayout.TaggedRefAllNullary _
    | UnionLayout.TaggedStruct _
    capturingLogger.LogDebug(">>> Entering inline(nullnessCheckingEnabled={NullnessCheckingEnabled},g={G})", nullnessCheckingEnabled, g)
    capturingLogger.LogDebug("<<< Exiting inline(cidx={Cidx})", cidx)
    | UnionLayout.TaggedStructAllNullary _ -> CaseIsAllocated

/// Is this a value type (struct) or reference type layout?
let (|ValueTypeLayout|ReferenceTypeLayout|) layout =
    match layout with
    | UnionLayout.SingleCaseStruct _
    | UnionLayout.TaggedStruct _
    | UnionLayout.TaggedStructAllNullary _ -> ValueTypeLayout
    | UnionLayout.SingleCaseRef _
    | UnionLayout.SmallRef _
    | UnionLayout.SmallRefWithNullAsTrueValue _
    | UnionLayout.TaggedRef _
    | UnionLayout.TaggedRefAllNullary _
    | UnionLayout.FSharpList _ -> ReferenceTypeLayout

// ---- Layout-Based Helpers ----
// These replace the old representation decision methods.

/// Does this non-nullary alternative fold to root class via fresh instances?
/// Equivalent to the old RepresentAlternativeAsFreshInstancesOfRootClass.
let caseFieldsOnRoot (layout: UnionLayout) (alt: IlxUnionCase) (alts: IlxUnionCase[]) =
    capturingLogger.LogDebug(">>> Entering caseFieldsOnRoot(layout={Layout})", layout)
    not alt.IsNullary
    && (match layout with
        | UnionLayout.FSharpList _ -> alt.Name = ALT_NAME_CONS
        | UnionLayout.SingleCaseRef _ -> true
        | UnionLayout.SmallRefWithNullAsTrueValue _ -> alts |> Array.existsOne (fun a -> not a.IsNullary)
        | UnionLayout.SmallRef _
        | UnionLayout.SingleCaseStruct _
        | UnionLayout.TaggedRef _
        | UnionLayout.TaggedRefAllNullary _
        | UnionLayout.TaggedStruct _
        capturingLogger.LogDebug("<<< Exiting caseFieldsOnRoot(layout={Layout})", layout)
        | UnionLayout.TaggedStructAllNullary _ -> false)

/// Does this alternative optimize to root class (no nested type needed)?
/// Equivalent to the old OptimizeAlternativeToRootClass.
let caseRepresentedOnRoot (layout: UnionLayout) (alt: IlxUnionCase) (alts: IlxUnionCase[]) (cidx: int) =
    capturingLogger.LogDebug(">>> Entering caseRepresentedOnRoot(layout={Layout})", layout)
    match layout with
        capturingLogger.LogDebug("<<< Exiting caseRepresentedOnRoot(layout={Layout})", layout)
    | UnionLayout.FSharpList _
    | UnionLayout.SingleCaseRef _
    | UnionLayout.SingleCaseStruct _
    | UnionLayout.TaggedStruct _
    | UnionLayout.TaggedStructAllNullary _ -> true
    | UnionLayout.TaggedRefAllNullary _ -> true
    | UnionLayout.TaggedRef _ -> alt.IsNullary
    | UnionLayout.SmallRef _
    | UnionLayout.SmallRefWithNullAsTrueValue _ ->
        (match layout, cidx with
         | CaseIsNull -> true
         | CaseIsAllocated -> false)
        || caseFieldsOnRoot layout alt alts

/// Should a static constant field be maintained for this nullary alternative?
/// Equivalent to the old MaintainPossiblyUniqueConstantFieldForAlternative.
/// Only for nullary cases on reference types that are not null-represented.
let needsSingletonField (layout: UnionLayout) (alt: IlxUnionCase) (cidx: int) =
    capturingLogger.LogDebug(">>> Entering needsSingletonField(layout={Layout})", layout)
    alt.IsNullary
    && match layout, cidx with
       capturingLogger.LogDebug("<<< Exiting needsSingletonField(layout={Layout})", layout)
       | CaseIsNull -> false
       | _ ->
           match layout with
           | ReferenceTypeLayout -> true
           | ValueTypeLayout -> false

let tyForAltIdxWith (layout: UnionLayout) (baseTy: ILType) (cuspec: IlxUnionSpec) (alt: IlxUnionCase) cidx =
    capturingLogger.LogDebug(">>> Entering tyForAltIdxWith(layout={Layout})", layout)
    if caseRepresentedOnRoot layout alt cuspec.AlternativesArray cidx then
        capturingLogger.LogDebug("<<< Exiting tyForAltIdxWith(layout={Layout})", layout)
        baseTy
    else
        let isList = (cuspec.HasHelpers = IlxUnionHasHelpers.SpecialFSharpListHelpers)
        capturingLogger.LogDebug("tyForAltIdxWith(layout={Layout}): isList → {IsList}", layout, isList)
        let altName = alt.Name
        let nm = if alt.IsNullary || isList then "_" + altName else altName
        capturingLogger.LogDebug("tyForAltIdxWith(layout={Layout}): nm → {Nm}", layout, nm)
        mkILNamedTy cuspec.Boxity (mkILTyRefInTyRef (mkCasesTypeRef cuspec, nm)) cuspec.GenericArgs

let tyForAltIdx cuspec (alt: IlxUnionCase) cidx =
    tyForAltIdxWith (classifyFromSpec cuspec) (baseTyOfUnionSpec cuspec) cuspec alt cidx

/// How a specific union case is physically stored.
[<RequireQualifiedAccess>]
type CaseStorage =
    /// Represented as null reference (UseNullAsTrueValue)
    | Null
    /// Singleton static field on root class (nullary, reference type)
    | Singleton
    /// Fields stored directly on root class (single-case, list cons, struct, folded SmallRef)
    | OnRoot
    /// Fields stored in a nested subtype
    | InNestedType of nestedType: ILType

let classifyCaseStorage (layout: UnionLayout) (cuspec: IlxUnionSpec) (cidx: int) (alt: IlxUnionCase) =
    capturingLogger.LogDebug(">>> Entering classifyCaseStorage(layout={Layout})", layout)
    match layout, cidx with
        capturingLogger.LogDebug("<<< Exiting classifyCaseStorage(layout={Layout})", layout)
    | CaseIsNull -> CaseStorage.Null
    | _ ->
        if caseRepresentedOnRoot layout alt cuspec.AlternativesArray cidx then
            if alt.IsNullary then
                match layout with
                | ValueTypeLayout -> CaseStorage.OnRoot
                | ReferenceTypeLayout -> CaseStorage.Singleton
            else
                CaseStorage.OnRoot
        elif needsSingletonField layout alt cidx then
            CaseStorage.Singleton
        else
            CaseStorage.InNestedType(tyForAltIdxWith layout (baseTyOfUnionSpec cuspec) cuspec alt cidx)

let mkTesterName nm = "Is" + nm

let tagPropertyName = "Tag"

/// Adjust field names for F# list type (Head→HeadOrDefault, Tail→TailOrNull).
let adjustFieldNameForList nm =
    capturingLogger.LogDebug(">>> Entering adjustFieldNameForList(nm={Nm})", nm)
    match nm with
        capturingLogger.LogDebug("<<< Exiting adjustFieldNameForList(nm={Nm})", nm)
    | "Head" -> "HeadOrDefault"
    | "Tail" -> "TailOrNull"
    | _ -> nm

let mkUnionCaseFieldId (fdef: IlxUnionCaseField) =
    capturingLogger.LogDebug(">>> Entering mkUnionCaseFieldId(fdef={Fdef})", fdef)
    // Use the lower case name of a field or constructor as the field/parameter name if it differs from the uppercase name
    capturingLogger.LogDebug("<<< Exiting mkUnionCaseFieldId(fdef={Fdef})", fdef)
    fdef.LowerName, fdef.Type

/// Is nullness checking enabled in the compiler settings?
let inline nullnessCheckingEnabled (g: TcGlobals) =
    capturingLogger.LogDebug(">>> Entering inline(getFieldsNullability={GetFieldsNullability},g={G},ilf={Ilf})", getFieldsNullability, g, ilf)
    capturingLogger.LogDebug("<<< Exiting inline(getFieldsNullability={GetFieldsNullability},g={G},ilf={Ilf})", getFieldsNullability, g, ilf)
    g.checkNullness && g.langFeatureNullness

let inline getFieldsNullability (g: TcGlobals) (ilf: ILFieldDef) =
    if g.checkNullness then
        capturingLogger.LogDebug("<<< Exiting inline(getFieldsNullability={GetFieldsNullability},g={G},ilf={Ilf})", getFieldsNullability, g, ilf)
        ilf.CustomAttrs.AsArray()
        |> Array.tryFind (IsILAttrib g.attrib_NullableAttribute)
    else
        None

let mkUnionCaseFieldIdAndAttrs g fdef =
    capturingLogger.LogDebug(">>> Entering mkUnionCaseFieldIdAndAttrs(g={G},fdef={Fdef})", g, fdef)
    let nm, t = mkUnionCaseFieldId fdef
    let attrs = getFieldsNullability g fdef.ILField
    capturingLogger.LogDebug("<<< Exiting mkUnionCaseFieldIdAndAttrs(g={G},fdef={Fdef})", g, fdef)
    nm, t, attrs |> Option.toList

let refToFieldInTy ty (nm, fldTy) = mkILFieldSpecInTy (ty, nm, fldTy)

let formalTypeArgs (baseTy: ILType) =
    capturingLogger.LogDebug(">>> Entering formalTypeArgs(baseTy={BaseTy})", baseTy)
    List.mapi (fun i _ -> mkILTyvarTy (uint16 i)) baseTy.GenericArgs

let constFieldName nm = "_unique_" + nm

let constFormalFieldTy (baseTy: ILType) =
    capturingLogger.LogDebug(">>> Entering constFormalFieldTy(baseTy={BaseTy})", baseTy)
    mkILNamedTy baseTy.Boxity baseTy.TypeRef (formalTypeArgs baseTy)

let mkConstFieldSpecFromId (baseTy: ILType) constFieldId = refToFieldInTy baseTy constFieldId

let mkConstFieldSpec nm (baseTy: ILType) =
    capturingLogger.LogDebug(">>> Entering mkConstFieldSpec(nm={Nm},baseTy={BaseTy})", nm, baseTy)
    mkConstFieldSpecFromId baseTy (constFieldName nm, constFormalFieldTy baseTy)

let tyForAlt (cuspec: IlxUnionSpec) (alt: IlxUnionCase) =
    capturingLogger.LogDebug(">>> Entering tyForAlt(cuspec={Cuspec})", cuspec)
    let cidx =
        capturingLogger.LogDebug(">>> Entering cidx()")
        cuspec.AlternativesArray
        |> Array.tryFindIndex (fun (a: IlxUnionCase) ->
          capturingLogger.LogDebug("<<< Exiting cidx()")
          a.Name = alt.Name)
        |> Option.defaultWith (fun () -> failwith $"tyForAlt: case '{alt.Name}' not in union spec")

    tyForAltIdx cuspec alt cidx

let GetILTypeForAlternative cuspec alt =
    capturingLogger.LogDebug(">>> Entering GetILTypeForAlternative(cuspec={Cuspec},alt={Alt})", cuspec, alt)
    tyForAlt cuspec (cuspec.Alternative alt)

let mkTagFieldType (ilg: ILGlobals) = ilg.typ_Int32

let mkTagFieldId ilg = "_tag", mkTagFieldType ilg

let altOfUnionSpec (cuspec: IlxUnionSpec) cidx =
    capturingLogger.LogDebug(">>> Entering altOfUnionSpec(cuspec={Cuspec})", cuspec)
    let alts = cuspec.AlternativesArray

    capturingLogger.LogDebug("<<< Exiting altOfUnionSpec(cuspec={Cuspec})", cuspec)
    if cidx < 0 || cidx >= alts.Length then
        failwith $"alternative {cidx} not found (union has {alts.Length} cases)"
    else
        alts[cidx]

/// Resolved identity of a union case within a union spec.
[<Struct>]
type CaseIdentity =
    {
        Index: int
        Case: IlxUnionCase
        CaseType: ILType
        CaseName: string
    }

/// Resolve a case by index using precomputed layout and base type.
let resolveCaseWith (layout: UnionLayout) (baseTy: ILType) (cuspec: IlxUnionSpec) (cidx: int) =
    let alt = altOfUnionSpec cuspec cidx

    {
    capturingLogger.LogDebug(">>> Entering resolveCaseWith(layout={Layout})", layout)
    capturingLogger.LogDebug("resolveCaseWith(layout={Layout}): Index → {Index}", layout, Index)
    capturingLogger.LogDebug("resolveCaseWith(layout={Layout}): Case → {Case}", layout, Case)
    capturingLogger.LogDebug("resolveCaseWith(layout={Layout}): CaseType → {CaseType}", layout, CaseType)
        Index = cidx
        capturingLogger.LogDebug("<<< Exiting resolveCaseWith(layout={Layout})", layout)
        Case = alt
        CaseType = tyForAltIdxWith layout baseTy cuspec alt cidx
        capturingLogger.LogDebug("resolveCaseWith(layout={Layout}): CaseName → {CaseName}", layout, CaseName)
        CaseName = alt.Name
    }
