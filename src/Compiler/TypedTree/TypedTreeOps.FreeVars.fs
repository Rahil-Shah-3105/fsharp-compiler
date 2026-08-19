// Copyright (c) Microsoft Corporation. All Rights Reserved. See License.txt in the project root for license information.

/// Defines derived expression manipulation and construction functions.
namespace FSharp.Compiler.TypedTreeOps

open System
open System.CodeDom.Compiler
open System.Collections.Generic
open System.Collections.Immutable
open Internal.Utilities
open Internal.Utilities.Collections
open Internal.Utilities.Library
open Internal.Utilities.Library.Extras
open Internal.Utilities.Rational

open FSharp.Compiler.IO
open FSharp.Compiler.AbstractIL.IL
open FSharp.Compiler.CompilerGlobalState
open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.Features
open FSharp.Compiler.Syntax
open FSharp.Compiler.Syntax.PrettyNaming
open FSharp.Compiler.SyntaxTreeOps
open FSharp.Compiler.TcGlobals
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Range
open FSharp.Compiler.Text.Layout
open FSharp.Compiler.Text.LayoutRender
open FSharp.Compiler.Text.TaggedText
open FSharp.Compiler.Xml
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeBasics
#if !NO_TYPEPROVIDERS
open FSharp.Compiler.TypeProviders
#endif
let capturingLogger = CapturingDiagnosticsLogger(loggerName)

[<AutoOpen>]
module internal FreeTypeVars =

    //---------------------------------------------------------------------------
    // Find all type variables in a type, apart from those that have had
    // an equation assigned by type inference.
    //---------------------------------------------------------------------------

    let emptyFreeLocals = Zset.empty valOrder

    let unionFreeLocals s1 s2 =
        capturingLogger.LogDebug(">>> Entering unionFreeLocals(s1={S1},s2={S2})", s1, s2)
        if s1 === emptyFreeLocals then s2
        capturingLogger.LogDebug("<<< Exiting unionFreeLocals(s1={S1},s2={S2})", s1, s2)
        elif s2 === emptyFreeLocals then s1
        else Zset.union s1 s2

    let emptyFreeRecdFields = Zset.empty recdFieldRefOrder

    let unionFreeRecdFields s1 s2 =
        capturingLogger.LogDebug(">>> Entering unionFreeRecdFields(s1={S1},s2={S2})", s1, s2)
        if s1 === emptyFreeRecdFields then s2
        capturingLogger.LogDebug("<<< Exiting unionFreeRecdFields(s1={S1},s2={S2})", s1, s2)
        elif s2 === emptyFreeRecdFields then s1
        else Zset.union s1 s2

    let emptyFreeUnionCases = Zset.empty unionCaseRefOrder

    let unionFreeUnionCases s1 s2 =
        capturingLogger.LogDebug(">>> Entering unionFreeUnionCases(s1={S1},s2={S2})", s1, s2)
        if s1 === emptyFreeUnionCases then s2
        capturingLogger.LogDebug("<<< Exiting unionFreeUnionCases(s1={S1},s2={S2})", s1, s2)
        elif s2 === emptyFreeUnionCases then s1
        else Zset.union s1 s2

    let emptyFreeTycons = Zset.empty tyconOrder

    let unionFreeTycons s1 s2 =
        capturingLogger.LogDebug(">>> Entering unionFreeTycons(s1={S1},s2={S2})", s1, s2)
        if s1 === emptyFreeTycons then s2
        capturingLogger.LogDebug("<<< Exiting unionFreeTycons(s1={S1},s2={S2})", s1, s2)
        elif s2 === emptyFreeTycons then s1
        else Zset.union s1 s2

    let typarOrder =
        capturingLogger.LogDebug(">>> Entering typarOrder()")
        { new IComparer<Typar> with
            capturingLogger.LogDebug("<<< Exiting typarOrder()")
            member x.Compare(v1: Typar, v2: Typar) = compareBy v1 v2 _.Stamp
        }

    let emptyFreeTypars = Zset.empty typarOrder

    let unionFreeTypars s1 s2 =
        capturingLogger.LogDebug(">>> Entering unionFreeTypars(s1={S1},s2={S2})", s1, s2)
        if s1 === emptyFreeTypars then s2
        capturingLogger.LogDebug("<<< Exiting unionFreeTypars(s1={S1},s2={S2})", s1, s2)
        elif s2 === emptyFreeTypars then s1
        else Zset.union s1 s2

    let emptyFreeTyvars =
        capturingLogger.LogDebug(">>> Entering emptyFreeTyvars()")
        {
            FreeTycons = emptyFreeTycons
            // The summary of values used as trait solutions
            FreeTraitSolutions = emptyFreeLocals
            capturingLogger.LogDebug("emptyFreeTyvars(): FreeTraitSolutions → {FreeTraitSolutions}", FreeTraitSolutions)
            capturingLogger.LogDebug("emptyFreeTyvars(): FreeTypars → {FreeTypars}", FreeTypars)
            capturingLogger.LogDebug("emptyFreeTyvars(): FreeTycons → {FreeTycons}", FreeTycons)
            capturingLogger.LogDebug("<<< Exiting emptyFreeTyvars()")
            FreeTypars = emptyFreeTypars
        }

    let isEmptyFreeTyvars ftyvs =
        capturingLogger.LogDebug(">>> Entering isEmptyFreeTyvars(ftyvs={Ftyvs})", ftyvs)
        Zset.isEmpty ftyvs.FreeTypars && Zset.isEmpty ftyvs.FreeTycons

    let unionFreeTyvars fvs1 fvs2 =
        if fvs1 === emptyFreeTyvars then
            fvs2
        else if fvs2 === emptyFreeTyvars then
            fvs1
        else
            {
            capturingLogger.LogDebug(">>> Entering unionFreeTyvars(fvs1={Fvs1},fvs2={Fvs2})", fvs1, fvs2)
            capturingLogger.LogDebug("unionFreeTyvars(fvs1={Fvs1},fvs2={Fvs2}): FreeTycons → {FreeTycons}", fvs1, fvs2, FreeTycons)
            capturingLogger.LogDebug("unionFreeTyvars(fvs1={Fvs1},fvs2={Fvs2}): FreeTraitSolutions → {FreeTraitSolutions}", fvs1, fvs2, FreeTraitSolutions)
            capturingLogger.LogDebug("unionFreeTyvars(fvs1={Fvs1},fvs2={Fvs2}): FreeTypars → {FreeTypars}", fvs1, fvs2, FreeTypars)
                FreeTycons = unionFreeTycons fvs1.FreeTycons fvs2.FreeTycons
                capturingLogger.LogDebug("<<< Exiting unionFreeTyvars(fvs1={Fvs1},fvs2={Fvs2})", fvs1, fvs2)
                FreeTraitSolutions = unionFreeLocals fvs1.FreeTraitSolutions fvs2.FreeTraitSolutions
                FreeTypars = unionFreeTypars fvs1.FreeTypars fvs2.FreeTypars
            }

    type FreeVarOptions =
        {
            canCache: bool
            collectInTypes: bool
            includeLocalTycons: bool
            includeTypars: bool
            includeLocalTyconReprs: bool
            includeRecdFields: bool
            includeUnionCases: bool
            includeLocals: bool
            templateReplacement: ((TyconRef -> bool) * Typars) option
            stackGuard: StackGuard option
        }

        member this.WithTemplateReplacement(f, typars) =
            capturingLogger.LogDebug(">>> Entering WithTemplateReplacement(f={F},typars={Typars})", f, typars)
            { this with
                templateReplacement = Some(f, typars)
            capturingLogger.LogDebug("<<< Exiting WithTemplateReplacement(f={F},typars={Typars})", f, typars)
            capturingLogger.LogDebug("WithTemplateReplacement(f={F},typars={Typars}): templateReplacement → {TemplateReplacement}", f, typars, templateReplacement)
            }

    let CollectAllNoCaching =
        capturingLogger.LogDebug(">>> Entering CollectAllNoCaching()")
        {
            canCache = false
            collectInTypes = true
            includeLocalTycons = true
            includeLocalTyconReprs = true
            includeRecdFields = true
            includeUnionCases = true
            includeTypars = true
            includeLocals = true
            templateReplacement = None
            capturingLogger.LogDebug("CollectAllNoCaching(): canCache → {CanCache}", canCache)
            capturingLogger.LogDebug("CollectAllNoCaching(): templateReplacement → {TemplateReplacement}", templateReplacement)
            capturingLogger.LogDebug("CollectAllNoCaching(): includeTypars → {IncludeTypars}", includeTypars)
            capturingLogger.LogDebug("CollectAllNoCaching(): includeLocals → {IncludeLocals}", includeLocals)
            capturingLogger.LogDebug("CollectAllNoCaching(): includeUnionCases → {IncludeUnionCases}", includeUnionCases)
            capturingLogger.LogDebug("CollectAllNoCaching(): stackGuard → {StackGuard}", stackGuard)
            capturingLogger.LogDebug("CollectAllNoCaching(): includeLocalTycons → {IncludeLocalTycons}", includeLocalTycons)
            capturingLogger.LogDebug("CollectAllNoCaching(): includeRecdFields → {IncludeRecdFields}", includeRecdFields)
            capturingLogger.LogDebug("CollectAllNoCaching(): collectInTypes → {CollectInTypes}", collectInTypes)
            capturingLogger.LogDebug("CollectAllNoCaching(): includeLocalTyconReprs → {IncludeLocalTyconReprs}", includeLocalTyconReprs)
            capturingLogger.LogDebug("<<< Exiting CollectAllNoCaching()")
            stackGuard = None
        }

    let CollectTyparsNoCaching =
        {
            canCache = false
            collectInTypes = true
            includeLocalTycons = false
            includeTypars = true
            includeLocalTyconReprs = false
            includeRecdFields = false
            includeUnionCases = false
            includeLocals = false
            capturingLogger.LogDebug(">>> Entering CollectTyparsNoCaching()")
            templateReplacement = None
            capturingLogger.LogDebug("CollectTyparsNoCaching(): canCache → {CanCache}", canCache)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): collectInTypes → {CollectInTypes}", collectInTypes)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): includeLocals → {IncludeLocals}", includeLocals)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): includeRecdFields → {IncludeRecdFields}", includeRecdFields)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): stackGuard → {StackGuard}", stackGuard)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): includeLocalTycons → {IncludeLocalTycons}", includeLocalTycons)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): includeTypars → {IncludeTypars}", includeTypars)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): templateReplacement → {TemplateReplacement}", templateReplacement)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): includeUnionCases → {IncludeUnionCases}", includeUnionCases)
            capturingLogger.LogDebug("CollectTyparsNoCaching(): includeLocalTyconReprs → {IncludeLocalTyconReprs}", includeLocalTyconReprs)
            capturingLogger.LogDebug("<<< Exiting CollectTyparsNoCaching()")
            stackGuard = None
        }

    let CollectLocalsNoCaching =
        {
            canCache = false
            collectInTypes = false
            includeLocalTycons = false
            includeTypars = false
            includeLocalTyconReprs = false
            includeRecdFields = false
            includeUnionCases = false
            includeLocals = true
            capturingLogger.LogDebug(">>> Entering CollectLocalsNoCaching()")
            templateReplacement = None
            capturingLogger.LogDebug("CollectLocalsNoCaching(): collectInTypes → {CollectInTypes}", collectInTypes)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): includeRecdFields → {IncludeRecdFields}", includeRecdFields)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): templateReplacement → {TemplateReplacement}", templateReplacement)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): includeLocalTyconReprs → {IncludeLocalTyconReprs}", includeLocalTyconReprs)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): canCache → {CanCache}", canCache)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): includeTypars → {IncludeTypars}", includeTypars)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): includeLocalTycons → {IncludeLocalTycons}", includeLocalTycons)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): includeUnionCases → {IncludeUnionCases}", includeUnionCases)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): includeLocals → {IncludeLocals}", includeLocals)
            capturingLogger.LogDebug("CollectLocalsNoCaching(): stackGuard → {StackGuard}", stackGuard)
            capturingLogger.LogDebug("<<< Exiting CollectLocalsNoCaching()")
            stackGuard = None
        }

    let CollectTyparsAndLocalsNoCaching =
        {
            canCache = false
            collectInTypes = true
            includeLocalTycons = false
            includeLocalTyconReprs = false
            includeRecdFields = false
            includeUnionCases = false
            includeTypars = true
            includeLocals = true
            capturingLogger.LogDebug(">>> Entering CollectTyparsAndLocalsNoCaching()")
            templateReplacement = None
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): stackGuard → {StackGuard}", stackGuard)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): includeRecdFields → {IncludeRecdFields}", includeRecdFields)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): templateReplacement → {TemplateReplacement}", templateReplacement)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): canCache → {CanCache}", canCache)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): includeTypars → {IncludeTypars}", includeTypars)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): includeLocals → {IncludeLocals}", includeLocals)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): includeLocalTycons → {IncludeLocalTycons}", includeLocalTycons)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): includeLocalTyconReprs → {IncludeLocalTyconReprs}", includeLocalTyconReprs)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): collectInTypes → {CollectInTypes}", collectInTypes)
            capturingLogger.LogDebug("CollectTyparsAndLocalsNoCaching(): includeUnionCases → {IncludeUnionCases}", includeUnionCases)
            capturingLogger.LogDebug("<<< Exiting CollectTyparsAndLocalsNoCaching()")
            stackGuard = None
        }

    let CollectAll =
        {
            canCache = false
            collectInTypes = true
            includeLocalTycons = true
            includeLocalTyconReprs = true
            includeRecdFields = true
            includeUnionCases = true
            includeTypars = true
            includeLocals = true
            capturingLogger.LogDebug(">>> Entering CollectAll()")
            templateReplacement = None
            capturingLogger.LogDebug("CollectAll(): includeUnionCases → {IncludeUnionCases}", includeUnionCases)
            capturingLogger.LogDebug("CollectAll(): includeLocalTycons → {IncludeLocalTycons}", includeLocalTycons)
            capturingLogger.LogDebug("CollectAll(): canCache → {CanCache}", canCache)
            capturingLogger.LogDebug("CollectAll(): collectInTypes → {CollectInTypes}", collectInTypes)
            capturingLogger.LogDebug("CollectAll(): stackGuard → {StackGuard}", stackGuard)
            capturingLogger.LogDebug("CollectAll(): includeLocalTyconReprs → {IncludeLocalTyconReprs}", includeLocalTyconReprs)
            capturingLogger.LogDebug("CollectAll(): includeTypars → {IncludeTypars}", includeTypars)
            capturingLogger.LogDebug("CollectAll(): includeRecdFields → {IncludeRecdFields}", includeRecdFields)
            capturingLogger.LogDebug("CollectAll(): templateReplacement → {TemplateReplacement}", templateReplacement)
            capturingLogger.LogDebug("CollectAll(): includeLocals → {IncludeLocals}", includeLocals)
            capturingLogger.LogDebug("<<< Exiting CollectAll()")
            stackGuard = None
        }

    let CollectTyparsAndLocalsImpl stackGuardOpt = // CollectAll
        {
            canCache = true // only cache for this one
            collectInTypes = true
            includeTypars = true
            includeLocals = true
            includeLocalTycons = false
            includeLocalTyconReprs = false
            includeRecdFields = false
            includeUnionCases = false
            templateReplacement = None
            stackGuard = stackGuardOpt
        }

    let CollectTyparsAndLocals = CollectTyparsAndLocalsImpl None

    let CollectTypars = CollectTyparsAndLocals

    let CollectLocals = CollectTyparsAndLocals

    let CollectTyparsAndLocalsWithStackGuard () =
        capturingLogger.LogDebug(">>> Entering CollectTyparsAndLocalsWithStackGuard()")
        let stackGuard = StackGuard("AccFreeVarsStackGuardDepth")
        capturingLogger.LogDebug("<<< Exiting CollectTyparsAndLocalsWithStackGuard()")
        capturingLogger.LogDebug("CollectTyparsAndLocalsWithStackGuard(): stackGuard → {StackGuard}", stackGuard)
        CollectTyparsAndLocalsImpl(Some stackGuard)

    let CollectLocalsWithStackGuard () = CollectTyparsAndLocalsWithStackGuard()

    let accFreeLocalTycon opts x acc =
        if not opts.includeLocalTycons then
            acc
        else if Zset.contains x acc.FreeTycons then
            acc
        else
            { acc with
                capturingLogger.LogDebug(">>> Entering accFreeLocalTycon(opts={Opts},x={X},acc={Acc})", opts, x, acc)
                capturingLogger.LogDebug("accFreeLocalTycon(opts={Opts},x={X},acc={Acc}): FreeTycons → {FreeTycons}", opts, x, acc, FreeTycons)
                capturingLogger.LogDebug("<<< Exiting accFreeLocalTycon(opts={Opts},x={X},acc={Acc})", opts, x, acc)
                FreeTycons = Zset.add x acc.FreeTycons
            }

    let rec accFreeTycon opts (tcref: TyconRef) acc =
        capturingLogger.LogDebug(">>> Entering accFreeTycon(opts={Opts},tcref={Tcref})", opts, tcref)
        let acc =
            capturingLogger.LogDebug(">>> Entering acc()")
            match opts.templateReplacement with
                capturingLogger.LogDebug("<<< Exiting acc()")
            | Some(isTemplateTyconRef, cloFreeTyvars) when isTemplateTyconRef tcref ->
                let cloInst = List.map mkTyparTy cloFreeTyvars
                accFreeInTypes opts cloInst acc
            | _ -> acc

        if not opts.includeLocalTycons then
            acc
        elif tcref.IsLocalRef then
            accFreeLocalTycon opts tcref.ResolvedTarget acc
        else
            acc

    and boundTypars opts tps acc =
        // Bound type vars form a recursively-referential set due to constraints, e.g. A: I<B>, B: I<A>
        // So collect up free vars in all constraints first, then bind all variables
        let acc =
            List.foldBack (fun (tp: Typar) acc -> accFreeInTyparConstraints opts tp.Constraints acc) tps acc

        List.foldBack
            (fun tp acc ->
                { acc with
                    FreeTypars = Zset.remove tp acc.FreeTypars
                })
            tps
            acc

    and accFreeInTyparConstraints opts cxs acc =
        List.foldBack (accFreeInTyparConstraint opts) cxs acc

    and accFreeInTyparConstraint opts tpc acc =
        match tpc with
        | TyparConstraint.CoercesTo(ty, _) -> accFreeInType opts ty acc
        | TyparConstraint.MayResolveMember(traitInfo, _) -> accFreeInTrait opts traitInfo acc
        | TyparConstraint.DefaultsTo(_, defaultTy, _) -> accFreeInType opts defaultTy acc
        | TyparConstraint.SimpleChoice(tys, _) -> accFreeInTypes opts tys acc
        | TyparConstraint.IsEnum(underlyingTy, _) -> accFreeInType opts underlyingTy acc
        | TyparConstraint.IsDelegate(argTys, retTy, _) -> accFreeInType opts argTys (accFreeInType opts retTy acc)
        | TyparConstraint.SupportsComparison _
        | TyparConstraint.SupportsEquality _
        | TyparConstraint.SupportsNull _
        | TyparConstraint.NotSupportsNull _
        | TyparConstraint.IsNonNullableStruct _
        | TyparConstraint.IsReferenceType _
        | TyparConstraint.IsUnmanaged _
        | TyparConstraint.AllowsRefStruct _
        | TyparConstraint.RequiresDefaultConstructor _ -> acc

    and accFreeInTrait opts (TTrait(tys, _, _, argTys, retTy, _, sln)) acc =
        Option.foldBack
            (accFreeInTraitSln opts)
            sln.Value
            (accFreeInTypes opts tys (accFreeInTypes opts argTys (Option.foldBack (accFreeInType opts) retTy acc)))

    and accFreeInTraitSln opts sln acc =
        match sln with
        | ILMethSln(ty, _, _, minst, staticTyOpt) ->
            Option.foldBack (accFreeInType opts) staticTyOpt (accFreeInType opts ty (accFreeInTypes opts minst acc))
        | FSMethSln(ty, vref, minst, staticTyOpt) ->
            Option.foldBack
                (accFreeInType opts)
                staticTyOpt
                (accFreeInType opts ty (accFreeValRefInTraitSln opts vref (accFreeInTypes opts minst acc)))
        | FSAnonRecdFieldSln(_anonInfo, tinst, _n) -> accFreeInTypes opts tinst acc
        | FSRecdFieldSln(tinst, _rfref, _isSet) -> accFreeInTypes opts tinst acc
        | BuiltInSln -> acc
        | ClosedExprSln _ -> acc // nothing to accumulate because it's a closed expression referring only to erasure of provided method calls

    and accFreeLocalValInTraitSln _opts v fvs =
        if Zset.contains v fvs.FreeTraitSolutions then
            fvs
        else
            { fvs with
                FreeTraitSolutions = Zset.add v fvs.FreeTraitSolutions
            }

    and accFreeValRefInTraitSln opts (vref: ValRef) fvs =
        if vref.IsLocalRef then
            accFreeLocalValInTraitSln opts vref.ResolvedTarget fvs
        else
            // non-local values do not contain free variables
            fvs

    and accFreeTyparRef opts (tp: Typar) acc =
        if not opts.includeTypars then
            acc
        else if Zset.contains tp acc.FreeTypars then
            acc
        else
            accFreeInTyparConstraints
                opts
                tp.Constraints
                { acc with
                    FreeTypars = Zset.add tp acc.FreeTypars
                }

    and accFreeInType opts ty acc =
        match stripTyparEqns ty with
        | TType_tuple(tupInfo, l) -> accFreeInTypes opts l (accFreeInTupInfo opts tupInfo acc)

        | TType_anon(anonInfo, l) -> accFreeInTypes opts l (accFreeInTupInfo opts anonInfo.TupInfo acc)

        | TType_app(tcref, tinst, _) ->
            let acc = accFreeTycon opts tcref acc

            match tinst with
            | [] -> acc // optimization to avoid unneeded call
            | [ h ] -> accFreeInType opts h acc // optimization to avoid unneeded call
            | _ -> accFreeInTypes opts tinst acc

        | TType_ucase(UnionCaseRef(tcref, _), tinst) -> accFreeInTypes opts tinst (accFreeTycon opts tcref acc)

        | TType_fun(domainTy, rangeTy, _) -> accFreeInType opts domainTy (accFreeInType opts rangeTy acc)

        | TType_var(r, _) -> accFreeTyparRef opts r acc

        | TType_forall(tps, r) -> unionFreeTyvars (boundTypars opts tps (freeInType opts r)) acc

        | TType_measure unt -> accFreeInMeasure opts unt acc

    and accFreeInTupInfo _opts unt acc =
        match unt with
        | TupInfo.Const _ -> acc

    and accFreeInMeasure opts unt acc =
        List.foldBack (fun (tp, _) acc -> accFreeTyparRef opts tp acc) (ListMeasureVarOccsWithNonZeroExponents unt) acc

    and accFreeInTypes opts tys acc =
        match tys with
        | [] -> acc
        | h :: t -> accFreeInTypes opts t (accFreeInType opts h acc)

    and freeInType opts ty = accFreeInType opts ty emptyFreeTyvars

    and accFreeInVal opts (v: Val) acc = accFreeInType opts v.val_type acc

    let freeInTypes opts tys = accFreeInTypes opts tys emptyFreeTyvars
    let freeInVal opts v = accFreeInVal opts v emptyFreeTyvars

    let freeInTyparConstraints opts v =
        capturingLogger.LogDebug(">>> Entering freeInTyparConstraints(opts={Opts},v={V})", opts, v)
        accFreeInTyparConstraints opts v emptyFreeTyvars

    let accFreeInTypars opts tps acc =
        capturingLogger.LogDebug(">>> Entering accFreeInTypars(opts={Opts},tps={Tps},acc={Acc})", opts, tps, acc)
        List.foldBack (accFreeTyparRef opts) tps acc

    let rec addFreeInModuleTy (mtyp: ModuleOrNamespaceType) acc =
        capturingLogger.LogDebug(">>> Entering addFreeInModuleTy(mtyp={Mtyp})", mtyp)
        QueueList.foldBack
        capturingLogger.LogDebug("<<< Exiting addFreeInModuleTy(mtyp={Mtyp})", mtyp)
            (typeOfVal >> accFreeInType CollectAllNoCaching)
            mtyp.AllValsAndMembers
            (QueueList.foldBack
                (fun (mspec: ModuleOrNamespace) acc -> addFreeInModuleTy mspec.ModuleOrNamespaceType acc)
                mtyp.AllEntities
                acc)

    let freeInModuleTy mtyp = addFreeInModuleTy mtyp emptyFreeTyvars

    //--------------------------------------------------------------------------
    // Free in type, left-to-right order preserved. This is used to determine the
    // order of type variables for top-level definitions based on their signature,
    // so be careful not to change the order. We accumulate in reverse
    // order.
    //--------------------------------------------------------------------------

    let emptyFreeTyparsLeftToRight = []

    let unionFreeTyparsLeftToRight fvs1 fvs2 =
        capturingLogger.LogDebug(">>> Entering unionFreeTyparsLeftToRight(fvs1={Fvs1},fvs2={Fvs2})", fvs1, fvs2)
        ListSet.unionFavourRight typarEq fvs1 fvs2

    let rec boundTyparsLeftToRight g cxFlag thruFlag acc tps =
        capturingLogger.LogDebug(">>> Entering boundTyparsLeftToRight(g={G},cxFlag={CxFlag},thruFlag={ThruFlag},acc={Acc},tps={Tps})", g, cxFlag, thruFlag, acc, tps)
        // Bound type vars form a recursively-referential set due to constraints, e.g. A: I<B>, B: I<A>
        // So collect up free vars in all constraints first, then bind all variables
        capturingLogger.LogDebug("<<< Exiting boundTyparsLeftToRight(g={G},cxFlag={CxFlag},thruFlag={ThruFlag},acc={Acc},tps={Tps})", g, cxFlag, thruFlag, acc, tps)
        List.fold (fun acc (tp: Typar) -> accFreeInTyparConstraintsLeftToRight g cxFlag thruFlag acc tp.Constraints) tps acc

    and accFreeInTyparConstraintsLeftToRight g cxFlag thruFlag acc cxs =
        List.fold (accFreeInTyparConstraintLeftToRight g cxFlag thruFlag) acc cxs

    and accFreeInTyparConstraintLeftToRight g cxFlag thruFlag acc tpc =
        match tpc with
        | TyparConstraint.CoercesTo(ty, _) -> accFreeInTypeLeftToRight g cxFlag thruFlag acc ty
        | TyparConstraint.MayResolveMember(traitInfo, _) -> accFreeInTraitLeftToRight g cxFlag thruFlag acc traitInfo
        | TyparConstraint.DefaultsTo(_, defaultTy, _) -> accFreeInTypeLeftToRight g cxFlag thruFlag acc defaultTy
        | TyparConstraint.SimpleChoice(tys, _) -> accFreeInTypesLeftToRight g cxFlag thruFlag acc tys
        | TyparConstraint.IsEnum(underlyingTy, _) -> accFreeInTypeLeftToRight g cxFlag thruFlag acc underlyingTy
        | TyparConstraint.IsDelegate(argTys, retTy, _) ->
            accFreeInTypeLeftToRight g cxFlag thruFlag (accFreeInTypeLeftToRight g cxFlag thruFlag acc argTys) retTy
        | TyparConstraint.SupportsComparison _
        | TyparConstraint.SupportsEquality _
        | TyparConstraint.SupportsNull _
        | TyparConstraint.NotSupportsNull _
        | TyparConstraint.IsNonNullableStruct _
        | TyparConstraint.IsUnmanaged _
        | TyparConstraint.AllowsRefStruct _
        | TyparConstraint.IsReferenceType _
        | TyparConstraint.RequiresDefaultConstructor _ -> acc

    and accFreeInTraitLeftToRight g cxFlag thruFlag acc (TTrait(tys, _, _, argTys, retTy, _, _)) =
        let acc = accFreeInTypesLeftToRight g cxFlag thruFlag acc tys
        let acc = accFreeInTypesLeftToRight g cxFlag thruFlag acc argTys
        let acc = Option.fold (accFreeInTypeLeftToRight g cxFlag thruFlag) acc retTy
        acc

    and accFreeTyparRefLeftToRight g cxFlag thruFlag acc (tp: Typar) =
        if ListSet.contains typarEq tp acc then
            acc
        else
            let acc = ListSet.insert typarEq tp acc

            if cxFlag then
                accFreeInTyparConstraintsLeftToRight g cxFlag thruFlag acc tp.Constraints
            else
                acc

    and accFreeInTypeLeftToRight g cxFlag thruFlag acc ty =
        match (if thruFlag then stripTyEqns g ty else stripTyparEqns ty) with
        | TType_anon(anonInfo, anonTys) ->
            let acc = accFreeInTupInfoLeftToRight g cxFlag thruFlag acc anonInfo.TupInfo
            accFreeInTypesLeftToRight g cxFlag thruFlag acc anonTys

        | TType_tuple(tupInfo, tupTys) ->
            let acc = accFreeInTupInfoLeftToRight g cxFlag thruFlag acc tupInfo
            accFreeInTypesLeftToRight g cxFlag thruFlag acc tupTys

        | TType_app(_, tinst, _) -> accFreeInTypesLeftToRight g cxFlag thruFlag acc tinst

        | TType_ucase(_, tinst) -> accFreeInTypesLeftToRight g cxFlag thruFlag acc tinst

        | TType_fun(domainTy, rangeTy, _) ->
            let dacc = accFreeInTypeLeftToRight g cxFlag thruFlag acc domainTy
            accFreeInTypeLeftToRight g cxFlag thruFlag dacc rangeTy

        | TType_var(r, _) -> accFreeTyparRefLeftToRight g cxFlag thruFlag acc r

        | TType_forall(tps, r) ->
            let racc = accFreeInTypeLeftToRight g cxFlag thruFlag emptyFreeTyparsLeftToRight r
            unionFreeTyparsLeftToRight (boundTyparsLeftToRight g cxFlag thruFlag tps racc) acc

        | TType_measure unt ->
            let mvars = ListMeasureVarOccsWithNonZeroExponents unt
            List.foldBack (fun (tp, _) acc -> accFreeTyparRefLeftToRight g cxFlag thruFlag acc tp) mvars acc

    and accFreeInTupInfoLeftToRight _g _cxFlag _thruFlag acc unt =
        match unt with
        | TupInfo.Const _ -> acc

    and accFreeInTypesLeftToRight g cxFlag thruFlag acc tys =
        match tys with
        | [] -> acc
        | h :: t -> accFreeInTypesLeftToRight g cxFlag thruFlag (accFreeInTypeLeftToRight g cxFlag thruFlag acc h) t

    let freeInTypeLeftToRight g thruFlag ty =
        capturingLogger.LogDebug(">>> Entering freeInTypeLeftToRight(g={G},thruFlag={ThruFlag},ty={Ty})", g, thruFlag, ty)
        accFreeInTypeLeftToRight g true thruFlag emptyFreeTyparsLeftToRight ty
        capturingLogger.LogDebug("<<< Exiting freeInTypeLeftToRight(g={G},thruFlag={ThruFlag},ty={Ty})", g, thruFlag, ty)
        |> List.rev

    let freeInTypesLeftToRight g thruFlag ty =
        capturingLogger.LogDebug(">>> Entering freeInTypesLeftToRight(g={G},thruFlag={ThruFlag},ty={Ty})", g, thruFlag, ty)
        accFreeInTypesLeftToRight g true thruFlag emptyFreeTyparsLeftToRight ty
        capturingLogger.LogDebug("<<< Exiting freeInTypesLeftToRight(g={G},thruFlag={ThruFlag},ty={Ty})", g, thruFlag, ty)
        |> List.rev

    let freeInTypesLeftToRightSkippingConstraints g ty =
        capturingLogger.LogDebug(">>> Entering freeInTypesLeftToRightSkippingConstraints(g={G},ty={Ty})", g, ty)
        accFreeInTypesLeftToRight g false true emptyFreeTyparsLeftToRight ty |> List.rev

[<AutoOpen>]
module internal MemberRepresentation =

    //--------------------------------------------------------------------------
    // Values representing member functions on F# types
    //--------------------------------------------------------------------------

    // Pull apart the type for an F# value that represents an object model method. Do not strip off a 'unit' argument.
    // Review: Should GetMemberTypeInFSharpForm have any other direct callers?
    let GetMemberTypeInFSharpForm g (memberFlags: SynMemberFlags) arities ty m =
        capturingLogger.LogDebug(">>> Entering GetMemberTypeInFSharpForm(g={G},memberFlags={MemberFlags})", g, memberFlags)
        let tps, argInfos, retTy, retInfo = GetValReprTypeInFSharpForm g arities ty m
        capturingLogger.LogDebug("<<< Exiting GetMemberTypeInFSharpForm(g={G},memberFlags={MemberFlags})", g, memberFlags)

        let argInfos =
            capturingLogger.LogDebug(">>> Entering argInfos()")
            if memberFlags.IsInstance then
                capturingLogger.LogDebug("<<< Exiting argInfos()")
                match argInfos with
                | [] ->
                    errorR (InternalError("value does not have a valid member type", m))
                    argInfos
                | _ :: t -> t
            else
                argInfos

        tps, argInfos, retTy, retInfo

    // Check that an F# value represents an object model method.
    // It will also always have an arity (inferred from syntax).
    let checkMemberVal membInfo arity m =
        capturingLogger.LogDebug(">>> Entering checkMemberVal(membInfo={MembInfo},arity={Arity},m={M})", membInfo, arity, m)
        match membInfo, arity with
            capturingLogger.LogDebug("<<< Exiting checkMemberVal(membInfo={MembInfo},arity={Arity},m={M})", membInfo, arity, m)
        | None, _ -> error (InternalError("checkMemberVal - no membInfo", m))
        | _, None -> error (InternalError("checkMemberVal - no arity", m))
        | Some membInfo, Some arity -> (membInfo, arity)

    let checkMemberValRef (vref: ValRef) =
        capturingLogger.LogDebug(">>> Entering checkMemberValRef(vref={Vref})", vref)
        checkMemberVal vref.MemberInfo vref.ValReprInfo vref.Range

    let GetFSharpViewOfReturnType (g: TcGlobals) retTy =
        capturingLogger.LogDebug(">>> Entering GetFSharpViewOfReturnType(g={G})", g)
        match retTy with
            capturingLogger.LogDebug("<<< Exiting GetFSharpViewOfReturnType(g={G})", g)
        | None -> g.unit_ty
        | Some retTy -> retTy

    type TraitConstraintInfo with
        member traitInfo.GetReturnType(g: TcGlobals) =
            capturingLogger.LogDebug(">>> Entering GetReturnType(g={G})", g)
            GetFSharpViewOfReturnType g traitInfo.CompiledReturnType

        member traitInfo.GetObjectType() =
            capturingLogger.LogDebug(">>> Entering GetObjectType()")
            match traitInfo.MemberFlags.IsInstance, traitInfo.CompiledObjectAndArgumentTypes with
                capturingLogger.LogDebug("<<< Exiting GetObjectType()")
            | true, objTy :: _ -> Some objTy
            | _ -> None

        // For static property traits:
        //      ^T: (static member Zero: ^T)
        // The inner representation is
        //      TraitConstraintInfo([^T], get_Zero, Property, Static, [], ^T)
        // and this returns
        //      []
        //
        // For the logically equivalent static get_property traits (i.e. the property as a get_ method)
        //      ^T: (static member get_Zero: unit -> ^T)
        // The inner representation is
        //      TraitConstraintInfo([^T], get_Zero, Member, Static, [], ^T)
        // and this returns
        //      []
        //
        // For instance property traits
        //      ^T: (member Length: int)
        // The inner TraitConstraintInfo representation is
        //      TraitConstraintInfo([^T], get_Length, Property, Instance, [], int)
        // and this returns
        //      []
        //
        // For the logically equivalent instance get_property traits (i.e. the property as a get_ method)
        //      ^T: (member get_Length: unit -> int)
        // The inner TraitConstraintInfo representation is
        //      TraitConstraintInfo([^T], get_Length, Method, Instance, [^T], int)
        // and this returns
        //      []
        //
        // For index property traits
        //      ^T: (member Item: int -> int with get)
        // The inner TraitConstraintInfo representation is
        //      TraitConstraintInfo([^T], get_Item, Property, Instance, [^T; int], int)
        // and this returns
        //      [int]
        member traitInfo.GetCompiledArgumentTypes() =
            capturingLogger.LogDebug(">>> Entering GetCompiledArgumentTypes()")
            match traitInfo.MemberFlags.IsInstance, traitInfo.CompiledObjectAndArgumentTypes with
                capturingLogger.LogDebug("<<< Exiting GetCompiledArgumentTypes()")
            | true, _ :: argTys -> argTys
            | _, argTys -> argTys

        // For static property traits:
        //      ^T: (static member Zero: ^T)
        // The inner representation is
        //      TraitConstraintInfo([^T], get_Zero, PropertyGet, Static, [], ^T)
        // and this returns
        //      []
        //
        // For the logically equivalent static get_property traits (i.e. the property as a get_ method)
        //      ^T: (static member get_Zero: unit -> ^T)
        // The inner representation is
        //      TraitConstraintInfo([^T], get_Zero, Member, Static, [], ^T)
        // and this returns
        //      [unit]
        //
        // For instance property traits
        //      ^T: (member Length: int)
        // The inner TraitConstraintInfo representation is
        //      TraitConstraintInfo([^T], get_Length, PropertyGet, Instance, [^T], int)
        // and this views the constraint as if it were
        //      []
        //
        // For the logically equivalent instance get_property traits (i.e. the property as a get_ method)
        //      ^T: (member get_Length: unit -> int)
        // The inner TraitConstraintInfo representation is
        //      TraitConstraintInfo([^T], get_Length, Member, Instance, [^T], int)
        // and this returns
        //      [unit]
        //
        // For index property traits
        //      (member Item: int -> int with get)
        // The inner TraitConstraintInfo representation is
        //      TraitConstraintInfo([^T], get_Item, PropertyGet, [^T; int], int)
        // and this returns
        //      [int]
        member traitInfo.GetLogicalArgumentTypes(g: TcGlobals) =
            capturingLogger.LogDebug(">>> Entering GetLogicalArgumentTypes(g={G})", g)
            match traitInfo.GetCompiledArgumentTypes(), traitInfo.MemberFlags.MemberKind with
                capturingLogger.LogDebug("<<< Exiting GetLogicalArgumentTypes(g={G})", g)
            | [], SynMemberKind.Member -> [ g.unit_ty ]
            | argTys, _ -> argTys

        member traitInfo.MemberDisplayNameCore =
            capturingLogger.LogDebug(">>> Entering MemberDisplayNameCore()")
            let traitName0 = traitInfo.MemberLogicalName

            capturingLogger.LogDebug("<<< Exiting MemberDisplayNameCore()")
            match traitInfo.MemberFlags.MemberKind with
            | SynMemberKind.PropertyGet
            | SynMemberKind.PropertySet ->
                match TryChopPropertyName traitName0 with
                | Some nm -> nm
                | None -> traitName0
            | _ -> traitName0

        /// Get the key associated with the member constraint.
        member traitInfo.GetWitnessInfo() =
            capturingLogger.LogDebug(">>> Entering GetWitnessInfo()")
            let (TTrait(tys, nm, memFlags, objAndArgTys, rty, _, _)) = traitInfo
            capturingLogger.LogDebug("<<< Exiting GetWitnessInfo()")
            TraitWitnessInfo(tys, nm, memFlags, objAndArgTys, rty)

    /// Get information about the trait constraints for a set of typars.
    /// Put these in canonical order.
    let GetTraitConstraintInfosOfTypars g (tps: Typars) =
        capturingLogger.LogDebug(">>> Entering GetTraitConstraintInfosOfTypars(g={G},tps={Tps})", g, tps)
        [
            for tp in tps do
                for cx in tp.Constraints do
                    match cx with
                    | TyparConstraint.MayResolveMember(traitInfo, _) -> traitInfo
                    | _ -> ()
        ]
        |> ListSet.setify (traitsAEquiv g TypeEquivEnv.EmptyIgnoreNulls)
        capturingLogger.LogDebug("<<< Exiting GetTraitConstraintInfosOfTypars(g={G},tps={Tps})", g, tps)
        |> List.sortBy (fun traitInfo -> traitInfo.MemberLogicalName, traitInfo.GetCompiledArgumentTypes().Length)

    /// Get information about the runtime witnesses needed for a set of generalized typars
    let GetTraitWitnessInfosOfTypars g numParentTypars typars =
        capturingLogger.LogDebug(">>> Entering GetTraitWitnessInfosOfTypars(g={G},numParentTypars={NumParentTypars},typars={Typars})", g, numParentTypars, typars)
        let typs = typars |> List.skip numParentTypars
        let cxs = GetTraitConstraintInfosOfTypars g typs
        capturingLogger.LogDebug("<<< Exiting GetTraitWitnessInfosOfTypars(g={G},numParentTypars={NumParentTypars},typars={Typars})", g, numParentTypars, typars)
        cxs |> List.map (fun cx -> cx.GetWitnessInfo())

    /// Count the number of type parameters on the enclosing type
    let CountEnclosingTyparsOfActualParentOfVal (v: Val) =
        capturingLogger.LogDebug(">>> Entering CountEnclosingTyparsOfActualParentOfVal(v={V})", v)
        match v.ValReprInfo with
            capturingLogger.LogDebug("<<< Exiting CountEnclosingTyparsOfActualParentOfVal(v={V})", v)
        | None -> 0
        | Some _ ->
            if v.IsExtensionMember then 0
            elif not v.IsMember then 0
            else v.MemberApparentEntity.Typars.Length

    let GetValReprTypeInCompiledForm g valReprInfo numEnclosingTypars ty m =
        let tps, paramArgInfos, retTy, retInfo =
            capturingLogger.LogDebug(">>> Entering tps(retInfo={RetInfo})", retInfo)
            GetValReprTypeInFSharpForm g valReprInfo ty m

        let witnessInfos = GetTraitWitnessInfosOfTypars g numEnclosingTypars tps
        // Eliminate lone single unit arguments
        let paramArgInfos =
            capturingLogger.LogDebug(">>> Entering paramArgInfos()")
            match paramArgInfos, valReprInfo.ArgInfos with
            // static member and module value unit argument elimination
            | [ [ (_argType, _) ] ], [ [] ] ->
                //assert isUnitTy g argType
                capturingLogger.LogDebug("<<< Exiting paramArgInfos()")
                [ [] ]
            // instance member unit argument elimination
            | [ objInfo; [ (_argType, _) ] ], [ [ _objArg ]; [] ] ->
                //assert isUnitTy g argType
                [ objInfo; [] ]
            | _ -> paramArgInfos

        let retTy = if isUnitTy g retTy then None else Some retTy
        (tps, witnessInfos, paramArgInfos, retTy, retInfo)

    // Pull apart the type for an F# value that represents an object model method
    // and see the "member" form for the type, i.e.
    // detect methods with no arguments by (effectively) looking for single argument type of 'unit'.
    // The analysis is driven of the inferred arity information for the value.
    //
    // This is used not only for the compiled form - it's also used for all type checking and object model
    // logic such as determining if abstract methods have been implemented or not, and how
    // many arguments the method takes etc.
    let GetMemberTypeInMemberForm g memberFlags valReprInfo numEnclosingTypars ty m =
        let tps, paramArgInfos, retTy, retInfo =
            GetMemberTypeInFSharpForm g memberFlags valReprInfo ty m

        let witnessInfos = GetTraitWitnessInfosOfTypars g numEnclosingTypars tps
        // Eliminate lone single unit arguments
        let paramArgInfos =
            match paramArgInfos, valReprInfo.ArgInfos with
            // static member and module value unit argument elimination
            | [ [ (argTy, _) ] ], [ [] ] ->
                assert isUnitTy g argTy
                [ [] ]
            // instance member unit argument elimination
            | [ [ (argTy, _) ] ], [ [ _objArg ]; [] ] ->
                assert isUnitTy g argTy
                [ [] ]
            | _ -> paramArgInfos

        let retTy = if isUnitTy g retTy then None else Some retTy
        (tps, witnessInfos, paramArgInfos, retTy, retInfo)

    let GetTypeOfMemberInMemberForm g (vref: ValRef) =
        capturingLogger.LogDebug(">>> Entering GetTypeOfMemberInMemberForm(g={G},vref={Vref})", g, vref)
        //assert (not vref.IsExtensionMember)
        let membInfo, valReprInfo = checkMemberValRef vref
        let numEnclosingTypars = CountEnclosingTyparsOfActualParentOfVal vref.Deref
        capturingLogger.LogDebug("<<< Exiting GetTypeOfMemberInMemberForm(g={G},vref={Vref})", g, vref)
        GetMemberTypeInMemberForm g membInfo.MemberFlags valReprInfo numEnclosingTypars vref.Type vref.Range

    let GetTypeOfMemberInFSharpForm g (vref: ValRef) =
        capturingLogger.LogDebug(">>> Entering GetTypeOfMemberInFSharpForm(g={G},vref={Vref})", g, vref)
        let membInfo, valReprInfo = checkMemberValRef vref
        capturingLogger.LogDebug("<<< Exiting GetTypeOfMemberInFSharpForm(g={G},vref={Vref})", g, vref)
        GetMemberTypeInFSharpForm g membInfo.MemberFlags valReprInfo vref.Type vref.Range

    let PartitionValTyparsForApparentEnclosingType g (v: Val) =
        capturingLogger.LogDebug(">>> Entering PartitionValTyparsForApparentEnclosingType(g={G},v={V})", g, v)
        match v.ValReprInfo with
            capturingLogger.LogDebug("<<< Exiting PartitionValTyparsForApparentEnclosingType(g={G},v={V})", g, v)
        | None -> error (InternalError("PartitionValTypars: not a top value", v.Range))
        | Some arities ->
            let fullTypars, _ = destTopForallTy g arities v.Type
            let parent = v.MemberApparentEntity
            let parentTypars = parent.Typars
            let nparentTypars = parentTypars.Length

            if nparentTypars <= fullTypars.Length then
                let memberParentTypars, memberMethodTypars = List.splitAt nparentTypars fullTypars

                let memberToParentInst, tinst =
                    capturingLogger.LogDebug(">>> Entering memberToParentInst(tinst={Tinst})", tinst)
                    mkTyparToTyparRenaming memberParentTypars parentTypars

                Some(parentTypars, memberParentTypars, memberMethodTypars, memberToParentInst, tinst)
            else
                None

    /// Match up the type variables on an member value with the type
    /// variables on the apparent enclosing type
    let PartitionValTypars g (v: Val) =
        capturingLogger.LogDebug(">>> Entering PartitionValTypars(g={G},v={V})", g, v)
        match v.ValReprInfo with
            capturingLogger.LogDebug("<<< Exiting PartitionValTypars(g={G},v={V})", g, v)
        | None -> error (InternalError("PartitionValTypars: not a top value", v.Range))
        | Some arities ->
            if v.IsExtensionMember then
                let fullTypars, _ = destTopForallTy g arities v.Type
                Some([], [], fullTypars, emptyTyparInst, [])
            else
                PartitionValTyparsForApparentEnclosingType g v

    let PartitionValRefTypars g (vref: ValRef) = PartitionValTypars g vref.Deref

    /// Get the arguments for an F# value that represents an object model method
    let ArgInfosOfMemberVal g (v: Val) =
        capturingLogger.LogDebug(">>> Entering ArgInfosOfMemberVal(g={G},v={V})", g, v)
        let membInfo, valReprInfo = checkMemberVal v.MemberInfo v.ValReprInfo v.Range
        capturingLogger.LogDebug("<<< Exiting ArgInfosOfMemberVal(g={G},v={V})", g, v)
        let numEnclosingTypars = CountEnclosingTyparsOfActualParentOfVal v

        let _, _, arginfos, _, _ =
            capturingLogger.LogDebug(">>> Entering _()")
            GetMemberTypeInMemberForm g membInfo.MemberFlags valReprInfo numEnclosingTypars v.Type v.Range

        arginfos

    let ArgInfosOfMember g (vref: ValRef) = ArgInfosOfMemberVal g vref.Deref

    /// Get the property "type" (getter return type) for an F# value that represents a getter or setter
    /// of an object model property.
    let ReturnTypeOfPropertyVal g (v: Val) =
        capturingLogger.LogDebug(">>> Entering ReturnTypeOfPropertyVal(g={G},v={V})", g, v)
        let membInfo, valReprInfo = checkMemberVal v.MemberInfo v.ValReprInfo v.Range

        capturingLogger.LogDebug("<<< Exiting ReturnTypeOfPropertyVal(g={G},v={V})", g, v)
        match membInfo.MemberFlags.MemberKind with
        | SynMemberKind.PropertySet ->
            let numEnclosingTypars = CountEnclosingTyparsOfActualParentOfVal v

            let _, _, arginfos, _, _ =
                capturingLogger.LogDebug(">>> Entering _()")
                GetMemberTypeInMemberForm g membInfo.MemberFlags valReprInfo numEnclosingTypars v.Type v.Range

            if not arginfos.IsEmpty && not arginfos.Head.IsEmpty then
                arginfos.Head |> List.last |> fst
            else
                error (Error(FSComp.SR.tastValueDoesNotHaveSetterType (), v.Range))
        | SynMemberKind.PropertyGet ->
            let numEnclosingTypars = CountEnclosingTyparsOfActualParentOfVal v

            let _, _, _, retTy, _ =
                GetMemberTypeInMemberForm g membInfo.MemberFlags valReprInfo numEnclosingTypars v.Type v.Range

            GetFSharpViewOfReturnType g retTy
        | _ -> error (InternalError("ReturnTypeOfPropertyVal", v.Range))

    /// Get the property arguments for an F# value that represents a getter or setter
    /// of an object model property.
    let ArgInfosOfPropertyVal g (v: Val) =
        capturingLogger.LogDebug(">>> Entering ArgInfosOfPropertyVal(g={G},v={V})", g, v)
        let membInfo, valReprInfo = checkMemberVal v.MemberInfo v.ValReprInfo v.Range

        capturingLogger.LogDebug("<<< Exiting ArgInfosOfPropertyVal(g={G},v={V})", g, v)
        match membInfo.MemberFlags.MemberKind with
        | SynMemberKind.PropertyGet -> ArgInfosOfMemberVal g v |> List.concat
        | SynMemberKind.PropertySet ->
            let numEnclosingTypars = CountEnclosingTyparsOfActualParentOfVal v

            let _, _, arginfos, _, _ =
                GetMemberTypeInMemberForm g membInfo.MemberFlags valReprInfo numEnclosingTypars v.Type v.Range

            if not arginfos.IsEmpty && not arginfos.Head.IsEmpty then
                arginfos.Head |> List.frontAndBack |> fst
            else
                error (Error(FSComp.SR.tastValueDoesNotHaveSetterType (), v.Range))
        | _ -> error (InternalError("ArgInfosOfPropertyVal", v.Range))

    //---------------------------------------------------------------------------
    // Generalize type constructors to types
    //---------------------------------------------------------------------------

    let generalTyconRefInst (tcref: TyconRef) = generalizeTypars tcref.Typars

    let generalizeTyconRef (g: TcGlobals) tcref =
        capturingLogger.LogDebug(">>> Entering generalizeTyconRef(g={G})", g)
        let tinst = generalTyconRefInst tcref
        capturingLogger.LogDebug("<<< Exiting generalizeTyconRef(g={G})", g)
        tinst, TType_app(tcref, tinst, g.knownWithoutNull)

    let generalizedTyconRef (g: TcGlobals) tcref =
        capturingLogger.LogDebug(">>> Entering generalizedTyconRef(g={G})", g)
        let tinst = generalTyconRefInst tcref
        capturingLogger.LogDebug("<<< Exiting generalizedTyconRef(g={G})", g)
        TType_app(tcref, tinst, g.knownWithoutNull)

    let isTTyparCoercesToType tpc =
        capturingLogger.LogDebug(">>> Entering isTTyparCoercesToType(tpc={Tpc})", tpc)
        match tpc with
            capturingLogger.LogDebug("<<< Exiting isTTyparCoercesToType(tpc={Tpc})", tpc)
        | TyparConstraint.CoercesTo _ -> true
        | _ -> false

    //--------------------------------------------------------------------------
    // Print Signatures/Types - prelude
    //--------------------------------------------------------------------------

    let prefixOfStaticReq s =
        capturingLogger.LogDebug(">>> Entering prefixOfStaticReq(s={S})", s)
        match s with
            capturingLogger.LogDebug("<<< Exiting prefixOfStaticReq(s={S})", s)
        | TyparStaticReq.None -> "'"
        | TyparStaticReq.HeadType -> "^"

    let prefixOfInferenceTypar (typar: Typar) =
        capturingLogger.LogDebug(">>> Entering prefixOfInferenceTypar(typar={Typar})", typar)
        if typar.Rigidity <> TyparRigidity.Rigid then "_" else ""

    let isTyparOrderMismatch (tps: Typars) (argInfos: CurriedArgInfos) =
        capturingLogger.LogDebug(">>> Entering isTyparOrderMismatch(tps={Tps})", tps)
        let rec getTyparName (ty: TType) : string list =
            capturingLogger.LogDebug(">>> Entering getTyparName(ty={Ty})", ty)
            match ty with
                capturingLogger.LogDebug("<<< Exiting getTyparName(ty={Ty})", ty)
            | TType_var(typar = tp) ->
                if tp.Id.idText <> unassignedTyparName then
                    [ tp.Id.idText ]
                else
                    match tp.Solution with
                    | None -> []
                    | Some solutionType -> getTyparName solutionType
            | TType_fun(domainType, rangeType, _) -> [ yield! getTyparName domainType; yield! getTyparName rangeType ]
            | TType_anon(tys = ti)
            | TType_app(typeInstantiation = ti)
            | TType_tuple(elementTypes = ti) -> List.collect getTyparName ti
            | _ -> []

        let typarNamesInArguments =
            capturingLogger.LogDebug(">>> Entering typarNamesInArguments()")
            argInfos
            |> List.collect (fun argInfos ->
              capturingLogger.LogDebug("<<< Exiting typarNamesInArguments()")
              argInfos |> List.collect (fun (ty, _) -> getTyparName ty))
            |> List.distinct

        let typarNamesInDefinition =
            capturingLogger.LogDebug(">>> Entering typarNamesInDefinition()")
            tps |> List.map (fun (tp: Typar) -> tp.Id.idText) |> List.distinct

        typarNamesInArguments.Length = typarNamesInDefinition.Length
        && typarNamesInArguments <> typarNamesInDefinition

    //---------------------------------------------------------------------------
    // Prettify: PrettyTyparNames/PrettifyTypes - make typar names human friendly
    //---------------------------------------------------------------------------

    type TyparConstraintsWithTypars = (Typar * TyparConstraint) list

    module PrettyTypes =
        let newPrettyTypar (tp: Typar) nm =
            capturingLogger.LogDebug(">>> Entering newPrettyTypar(tp={Tp})", tp)
            Construct.NewTypar(
                tp.Kind,
                tp.Rigidity,
                SynTypar(ident (nm, tp.Range), tp.StaticReq, false),
                false,
                TyparDynamicReq.Yes,
                [],
                false,
                capturingLogger.LogDebug("<<< Exiting newPrettyTypar(tp={Tp})", tp)
                false
            )

        let NewPrettyTypars renaming tps names =
            let niceTypars = List.map2 newPrettyTypar tps names
            let tl, _tt = mkTyparToTyparRenaming tps niceTypars in
            let renaming = renaming @ tl

            (tps, niceTypars)
            ||> List.iter2 (fun tp tpnice -> tpnice.SetConstraints(instTyparConstraints renaming tp.Constraints))

            capturingLogger.LogDebug("<<< Exiting NewPrettyTypars(renaming={Renaming},tps={Tps},names={Names})", renaming, tps, names)
            niceTypars, renaming

        // We choose names for type parameters from 'a'..'t'
        // We choose names for unit-of-measure from 'u'..'z'
        // If we run off the end of these ranges, we use 'aX' for positive integer X or 'uX' for positive integer X
        // Finally, we skip any names already in use
        let NeedsPrettyTyparName (tp: Typar) =
            capturingLogger.LogDebug(">>> Entering NeedsPrettyTyparName(tp={Tp})", tp)
            tp.IsCompilerGenerated
            && tp.ILName.IsNone
            capturingLogger.LogDebug("<<< Exiting NeedsPrettyTyparName(tp={Tp})", tp)
            && (tp.typar_id.idText = unassignedTyparName)

        let PrettyTyparNames pred alreadyInUse tps =
            let rec choose (tps: Typar list) (typeIndex, measureIndex) acc =
                capturingLogger.LogDebug(">>> Entering choose(tps={Tps},measureIndex={MeasureIndex})", tps, measureIndex)
                match tps with
                    capturingLogger.LogDebug("<<< Exiting choose(tps={Tps},measureIndex={MeasureIndex})", tps, measureIndex)
                | [] -> List.rev acc
                | tp :: tps ->

                    // Use a particular name, possibly after incrementing indexes
                    let useThisName (nm, typeIndex, measureIndex) =
                        capturingLogger.LogDebug(">>> Entering useThisName(nm={Nm},typeIndex={TypeIndex},measureIndex={MeasureIndex})", nm, typeIndex, measureIndex)
                        choose tps (typeIndex, measureIndex) (nm :: acc)

                    // Give up, try again with incremented indexes
                    let tryAgain (typeIndex, measureIndex) =
                        capturingLogger.LogDebug(">>> Entering tryAgain(typeIndex={TypeIndex},measureIndex={MeasureIndex})", typeIndex, measureIndex)
                        choose (tp :: tps) (typeIndex, measureIndex) acc

                    let tryName (nm, typeIndex, measureIndex) f =
                        capturingLogger.LogDebug(">>> Entering tryName(nm={Nm},typeIndex={TypeIndex},measureIndex={MeasureIndex})", nm, typeIndex, measureIndex)
                        if List.contains nm alreadyInUse then
                            capturingLogger.LogDebug("<<< Exiting tryName(nm={Nm},typeIndex={TypeIndex},measureIndex={MeasureIndex})", nm, typeIndex, measureIndex)
                            f ()
                        else
                            useThisName (nm, typeIndex, measureIndex)

                    if pred tp then
                        if NeedsPrettyTyparName tp then
                            let typeIndex, measureIndex, baseName, letters, i =
                                capturingLogger.LogDebug(">>> Entering typeIndex(i={I})", i)
                                match tp.Kind with
                                    capturingLogger.LogDebug("<<< Exiting typeIndex(i={I})", i)
                                | TyparKind.Type -> (typeIndex + 1, measureIndex, 'a', 20, typeIndex)
                                | TyparKind.Measure -> (typeIndex, measureIndex + 1, 'u', 6, measureIndex)

                            let nm =
                                capturingLogger.LogDebug(">>> Entering nm()")
                                if i < letters then
                                    capturingLogger.LogDebug("<<< Exiting nm()")
                                    String.make 1 (char (int baseName + i))
                                else
                                    String.make 1 baseName + string (i - letters + 1)

                            tryName (nm, typeIndex, measureIndex) (fun () -> tryAgain (typeIndex, measureIndex))

                        else
                            tryName (tp.Name, typeIndex, measureIndex) (fun () ->
                                // Use the next index and append it to the natural name
                                let typeIndex, measureIndex, nm =
                                    match tp.Kind with
                                    | TyparKind.Type -> (typeIndex + 1, measureIndex, tp.Name + string typeIndex)
                                    | TyparKind.Measure -> (typeIndex, measureIndex + 1, tp.Name + string measureIndex)

                                tryName (nm, typeIndex, measureIndex) (fun () -> tryAgain (typeIndex, measureIndex)))
                    else
                        useThisName (tp.Name, typeIndex, measureIndex)

            choose tps (0, 0) []

        let AssignPrettyTyparNames typars prettyNames =
            capturingLogger.LogDebug(">>> Entering AssignPrettyTyparNames(typars={Typars},prettyNames={PrettyNames})", typars, prettyNames)
            (typars, prettyNames)
            ||> List.iter2 (fun tp nm ->
                if NeedsPrettyTyparName tp then
                    capturingLogger.LogDebug("<<< Exiting AssignPrettyTyparNames(typars={Typars},prettyNames={PrettyNames})", typars, prettyNames)
                    tp.typar_id <- ident (nm, tp.Range))

        let PrettifyThings g foldTys mapTys things =
            capturingLogger.LogDebug(">>> Entering PrettifyThings(g={G},foldTys={FoldTys},mapTys={MapTys},things={Things})", g, foldTys, mapTys, things)
            let ftps =
                capturingLogger.LogDebug(">>> Entering ftps()")
                foldTys (accFreeInTypeLeftToRight g true false) emptyFreeTyparsLeftToRight things

            let ftps = List.rev ftps

            let rec computeKeep (keep: Typars) change (tps: Typars) =
                capturingLogger.LogDebug(">>> Entering computeKeep(keep={Keep})", keep)
                match tps with
                    capturingLogger.LogDebug("<<< Exiting computeKeep(keep={Keep})", keep)
                | [] -> List.rev keep, List.rev change
                | tp :: rest ->
                    if
                        not (NeedsPrettyTyparName tp)
                        && (not (keep |> List.exists (fun tp2 -> tp.Name = tp2.Name)))
                    then
                        computeKeep (tp :: keep) change rest
                    else
                        computeKeep keep (tp :: change) rest

            let keep, change = computeKeep [] [] ftps

            let alreadyInUse = keep |> List.map (fun x -> x.Name)
            let names = PrettyTyparNames (fun x -> List.memq x change) alreadyInUse ftps

            let niceTypars, renaming = NewPrettyTypars [] ftps names

            // strip universal types for printing
            let getTauStayTau ty =
                capturingLogger.LogDebug(">>> Entering getTauStayTau(ty={Ty})", ty)
                match ty with
                    capturingLogger.LogDebug("<<< Exiting getTauStayTau(ty={Ty})", ty)
                | TType_forall(_, tau) -> tau
                | _ -> ty

            let tauThings = mapTys getTauStayTau things

            let prettyThings = mapTys (instType renaming) tauThings

            let tpconstraints =
                capturingLogger.LogDebug(">>> Entering tpconstraints()")
                niceTypars
                capturingLogger.LogDebug("<<< Exiting tpconstraints()")
                |> List.collect (fun tpnice -> List.map (fun tpc -> tpnice, tpc) tpnice.Constraints)

            prettyThings, tpconstraints

        let PrettifyType g x = PrettifyThings g id id x

        let PrettifyTypePair g x =
            capturingLogger.LogDebug(">>> Entering PrettifyTypePair(g={G},x={X})", g, x)
            PrettifyThings g (fun f -> foldPair (f, f)) (fun f -> mapPair (f, f)) x

        let PrettifyTypes g x = PrettifyThings g List.fold List.map x

        let PrettifyDiscriminantAndTypePairs g x =
            capturingLogger.LogDebug(">>> Entering PrettifyDiscriminantAndTypePairs(g={G},x={X})", g, x)
            let tys, cxs = (PrettifyThings g List.fold List.map (x |> List.map snd))
            capturingLogger.LogDebug("<<< Exiting PrettifyDiscriminantAndTypePairs(g={G},x={X})", g, x)
            List.zip (List.map fst x) tys, cxs

        let PrettifyCurriedTypes g x =
            capturingLogger.LogDebug(">>> Entering PrettifyCurriedTypes(g={G},x={X})", g, x)
            PrettifyThings g (List.fold >> List.fold) List.mapSquared x

        let PrettifyCurriedSigTypes g x =
            capturingLogger.LogDebug(">>> Entering PrettifyCurriedSigTypes(g={G},x={X})", g, x)
            PrettifyThings g (fun f -> foldPair (List.fold (List.fold f), f)) (fun f -> mapPair (List.mapSquared f, f)) x

        // Badly formed code may instantiate rigid declared typars to types.
        // Hence we double check here that the thing is really a type variable
        let safeDestAnyParTy orig g ty =
            capturingLogger.LogDebug(">>> Entering safeDestAnyParTy(orig={Orig},g={G},ty={Ty})", orig, g, ty)
            match tryAnyParTy g ty with
                capturingLogger.LogDebug("<<< Exiting safeDestAnyParTy(orig={Orig},g={G},ty={Ty})", orig, g, ty)
            | ValueNone -> orig
            | ValueSome x -> x

        let foldUncurriedArgInfos f z (x: UncurriedArgInfos) = List.fold (fold1Of2 f) z x
        let foldTypar f z (x: Typar) = foldOn mkTyparTy f z x

        let mapTypar g f (x: Typar) : Typar =
            capturingLogger.LogDebug(">>> Entering mapTypar(g={G},f={F},x={X})", g, f, x)
            (mkTyparTy >> f >> safeDestAnyParTy x g) x

        let foldTypars f z (x: Typars) = List.fold (foldTypar f) z x
        let mapTypars g f (x: Typars) : Typars = List.map (mapTypar g f) x

        let foldTyparInst f z (x: TyparInstantiation) =
            List.fold (foldPair (foldTypar f, f)) z x

        let mapTyparInst g f (x: TyparInstantiation) : TyparInstantiation = List.map (mapPair (mapTypar g f, f)) x

        let PrettifyInstAndTyparsAndType g x =
            capturingLogger.LogDebug(">>> Entering PrettifyInstAndTyparsAndType(g={G},x={X})", g, x)
            PrettifyThings
            capturingLogger.LogDebug("<<< Exiting PrettifyInstAndTyparsAndType(g={G},x={X})", g, x)
                g
                (fun f -> foldTriple (foldTyparInst f, foldTypars f, f))
                (fun f -> mapTriple (mapTyparInst g f, mapTypars g f, f))
                x

        let PrettifyInstAndUncurriedSig g (x: TyparInstantiation * UncurriedArgInfos * TType) =
            capturingLogger.LogDebug(">>> Entering PrettifyInstAndUncurriedSig(g={G},x={X})", g, x)
            PrettifyThings
            capturingLogger.LogDebug("<<< Exiting PrettifyInstAndUncurriedSig(g={G},x={X})", g, x)
                g
                (fun f -> foldTriple (foldTyparInst f, foldUncurriedArgInfos f, f))
                (fun f -> mapTriple (mapTyparInst g f, List.map (map1Of2 f), f))
                x

        let PrettifyInstAndCurriedSig g (x: TyparInstantiation * TTypes * CurriedArgInfos * TType) =
            capturingLogger.LogDebug(">>> Entering PrettifyInstAndCurriedSig(g={G},x={X})", g, x)
            PrettifyThings
            capturingLogger.LogDebug("<<< Exiting PrettifyInstAndCurriedSig(g={G},x={X})", g, x)
                g
                (fun f -> foldQuadruple (foldTyparInst f, List.fold f, List.fold (List.fold (fold1Of2 f)), f))
                (fun f -> mapQuadruple (mapTyparInst g f, List.map f, List.mapSquared (map1Of2 f), f))
                x

        let PrettifyInstAndSig g x =
            capturingLogger.LogDebug(">>> Entering PrettifyInstAndSig(g={G},x={X})", g, x)
            PrettifyThings
            capturingLogger.LogDebug("<<< Exiting PrettifyInstAndSig(g={G},x={X})", g, x)
                g
                (fun f -> foldTriple (foldTyparInst f, List.fold f, f))
                (fun f -> mapTriple (mapTyparInst g f, List.map f, f))
                x

        let PrettifyInstAndTypes g x =
            capturingLogger.LogDebug(">>> Entering PrettifyInstAndTypes(g={G},x={X})", g, x)
            PrettifyThings g (fun f -> foldPair (foldTyparInst f, List.fold f)) (fun f -> mapPair (mapTyparInst g f, List.map f)) x

        let PrettifyInstAndType g x =
            capturingLogger.LogDebug(">>> Entering PrettifyInstAndType(g={G},x={X})", g, x)
            PrettifyThings g (fun f -> foldPair (foldTyparInst f, f)) (fun f -> mapPair (mapTyparInst g f, f)) x

        let PrettifyInst g x =
            capturingLogger.LogDebug(">>> Entering PrettifyInst(g={G},x={X})", g, x)
            PrettifyThings g foldTyparInst (fun f -> mapTyparInst g f) x

    module SimplifyTypes =

        // CAREFUL! This function does NOT walk constraints
        let rec foldTypeButNotConstraints f z ty =
            capturingLogger.LogDebug(">>> Entering foldTypeButNotConstraints(f={F},z={Z},ty={Ty})", f, z, ty)
            let ty = stripTyparEqns ty
            let z = f z ty

            capturingLogger.LogDebug("<<< Exiting foldTypeButNotConstraints(f={F},z={Z},ty={Ty})", f, z, ty)
            match ty with
            | TType_forall(_, bodyTy) -> foldTypeButNotConstraints f z bodyTy

            | TType_app(_, tys, _)
            | TType_ucase(_, tys)
            | TType_anon(_, tys)
            | TType_tuple(_, tys) -> List.fold (foldTypeButNotConstraints f) z tys

            | TType_fun(domainTy, rangeTy, _) -> foldTypeButNotConstraints f (foldTypeButNotConstraints f z domainTy) rangeTy

            | TType_var _ -> z

            | TType_measure _ -> z

        let incM x m =
            capturingLogger.LogDebug(">>> Entering incM(x={X},m={M})", x, m)
            if Zmap.mem x m then
                capturingLogger.LogDebug("<<< Exiting incM(x={X},m={M})", x, m)
                Zmap.add x (1 + Zmap.find x m) m
            else
                Zmap.add x 1 m

        let accTyparCounts z ty =
            capturingLogger.LogDebug(">>> Entering accTyparCounts(z={Z},ty={Ty})", z, ty)
            // Walk type to determine typars and their counts (for pprinting decisions)
            capturingLogger.LogDebug("<<< Exiting accTyparCounts(z={Z},ty={Ty})", z, ty)
            (z, ty)
            ||> foldTypeButNotConstraints (fun z ty ->
                match ty with
                | TType_var(tp, _) when tp.Rigidity = TyparRigidity.Rigid -> incM tp z
                | _ -> z)

        let emptyTyparCounts = Zmap.empty typarOrder

        // print multiple fragments of the same type using consistent naming and formatting
        let accTyparCountsMulti acc l = List.fold accTyparCounts acc l

        type TypeSimplificationInfo =
            {
                singletons: Typar Zset
                inplaceConstraints: Zmap<Typar, TType>
                postfixConstraints: (Typar * TyparConstraint) list
            }

        let typeSimplificationInfo0 =
            capturingLogger.LogDebug(">>> Entering typeSimplificationInfo0()")
            {
                singletons = Zset.empty typarOrder
                inplaceConstraints = Zmap.empty typarOrder
                capturingLogger.LogDebug("typeSimplificationInfo0(): inplaceConstraints → {InplaceConstraints}", inplaceConstraints)
                capturingLogger.LogDebug("typeSimplificationInfo0(): singletons → {Singletons}", singletons)
                capturingLogger.LogDebug("typeSimplificationInfo0(): postfixConstraints → {PostfixConstraints}", postfixConstraints)
                capturingLogger.LogDebug("<<< Exiting typeSimplificationInfo0()")
                postfixConstraints = []
            }

        let categorizeConstraints simplify m cxs =
            let singletons =
                if simplify then
                    capturingLogger.LogDebug(">>> Entering categorizeConstraints(simplify={Simplify},m={M},cxs={Cxs})", simplify, m, cxs)
                    capturingLogger.LogDebug(">>> Entering singletons()")
                    capturingLogger.LogDebug("<<< Exiting singletons()")
                    Zmap.chooseL (fun tp n -> if n = 1 then Some tp else None) m
                else
                    []

            let singletons = Zset.addList singletons (Zset.empty typarOrder)
            // Here, singletons are typars that occur once in the type.
            // However, they may also occur in a type constraint.
            // If they do, they are really multiple occurrence - so we should remove them.
            let constraintTypars =
                capturingLogger.LogDebug(">>> Entering constraintTypars()")
                (freeInTyparConstraints CollectTyparsNoCaching (List.map snd cxs)).FreeTypars

            let usedInTypeConstraint typar = Zset.contains typar constraintTypars
            let singletons = singletons |> Zset.filter (usedInTypeConstraint >> not)
            // Here, singletons should really be used once
            let inplace, postfix =
                capturingLogger.LogDebug(">>> Entering inplace(postfix={Postfix})", postfix)
                cxs
                |> List.partition (fun (tp, tpc) ->
                    simplify
                    && isTTyparCoercesToType tpc
                    && Zset.contains tp singletons
                    capturingLogger.LogDebug("<<< Exiting inplace(postfix={Postfix})", postfix)
                    && List.isSingleton tp.Constraints)

            let inplace =
                inplace
                |> List.map (function
                    | tp, TyparConstraint.CoercesTo(ty, _) ->
                      capturingLogger.LogDebug(">>> Entering inplace()")
                      capturingLogger.LogDebug("<<< Exiting inplace()")
                      tp, ty
                    | _ -> failwith "not isTTyparCoercesToType")

            {
                singletons = singletons
                inplaceConstraints = Zmap.ofList typarOrder inplace
                postfixConstraints = postfix
            }

        let CollectInfo simplify tys cxs =
            capturingLogger.LogDebug(">>> Entering CollectInfo(simplify={Simplify},tys={Tys},cxs={Cxs})", simplify, tys, cxs)
            categorizeConstraints simplify (accTyparCountsMulti emptyTyparCounts tys) cxs

    //--------------------------------------------------------------------------
    // Print Signatures/Types
    //--------------------------------------------------------------------------

    type GenericParameterStyle =
        | Implicit
        | Prefix
        | Suffix
        | TopLevelPrefix of nested: GenericParameterStyle

    [<NoEquality; NoComparison>]
    type DisplayEnv =
        {
            includeStaticParametersInTypeNames: bool
            openTopPathsSorted: InterruptibleLazy<string list list>
            openTopPathsRaw: string list list
            shortTypeNames: bool
            suppressNestedTypes: bool
            maxMembers: int option
            showObsoleteMembers: bool
            showHiddenMembers: bool
            showTyparBinding: bool
            showInferenceTyparAnnotations: bool
            suppressInlineKeyword: bool
            suppressMutableKeyword: bool
            showMemberContainers: bool
            shortConstraints: bool
            useColonForReturnType: bool
            showAttributes: bool
            showCsharpCodeAnalysisAttributes: bool
            showOverrides: bool
            showStaticallyResolvedTyparAnnotations: bool
            showNullnessAnnotations: bool option
            abbreviateAdditionalConstraints: bool
            showTyparDefaultConstraints: bool
            showDocumentation: bool
            shrinkOverloads: bool
            printVerboseSignatures: bool
            escapeKeywordNames: bool
            g: TcGlobals
            contextAccessibility: Accessibility
            generatedValueLayout: Val -> Layout option
            genericParameterStyle: GenericParameterStyle
        }

        member x.SetOpenPaths paths =
            capturingLogger.LogDebug(">>> Entering SetOpenPaths(paths={Paths})", paths)
            { x with
                openTopPathsSorted = InterruptibleLazy(fun _ -> paths |> List.sortWith (fun p1 p2 -> -(compare p1 p2)))
                openTopPathsRaw = paths
            capturingLogger.LogDebug("SetOpenPaths(paths={Paths}): openTopPathsSorted → {OpenTopPathsSorted}", paths, openTopPathsSorted)
            capturingLogger.LogDebug("SetOpenPaths(paths={Paths}): openTopPathsRaw → {OpenTopPathsRaw}", paths, openTopPathsRaw)
            capturingLogger.LogDebug("<<< Exiting SetOpenPaths(paths={Paths})", paths)
            }

        static member Empty tcGlobals =
            {
                includeStaticParametersInTypeNames = false
                openTopPathsRaw = []
                openTopPathsSorted = notlazy []
                shortTypeNames = false
                suppressNestedTypes = false
                maxMembers = None
                showObsoleteMembers = false
                showHiddenMembers = false
                showTyparBinding = false
                showInferenceTyparAnnotations = false
                suppressInlineKeyword = true
                suppressMutableKeyword = false
                showMemberContainers = false
                showAttributes = false
                showCsharpCodeAnalysisAttributes = false
                showOverrides = true
                showStaticallyResolvedTyparAnnotations = true
                showNullnessAnnotations = None
                showDocumentation = false
                abbreviateAdditionalConstraints = false
                showTyparDefaultConstraints = false
                shortConstraints = false
                useColonForReturnType = false
                shrinkOverloads = true
                printVerboseSignatures = false
                escapeKeywordNames = false
                g = tcGlobals
                contextAccessibility = taccessPublic
                generatedValueLayout = (fun _ -> None)
                genericParameterStyle = GenericParameterStyle.Implicit
            }

        member denv.AddOpenPath path =
            capturingLogger.LogDebug(">>> Entering AddOpenPath(path={Path})", path)
            denv.SetOpenPaths(path :: denv.openTopPathsRaw)

        member denv.AddOpenModuleOrNamespace(modref: ModuleOrNamespaceRef) =
            capturingLogger.LogDebug(">>> Entering AddOpenModuleOrNamespace(modref={Modref})", modref)
            denv.AddOpenPath (fullCompPathOfModuleOrNamespace modref.Deref).DemangledPath

        member denv.AddAccessibility access =
            capturingLogger.LogDebug(">>> Entering AddAccessibility(access={Access})", access)
            { denv with
                contextAccessibility = combineAccess denv.contextAccessibility access
            capturingLogger.LogDebug("<<< Exiting AddAccessibility(access={Access})", access)
            capturingLogger.LogDebug("AddAccessibility(access={Access}): contextAccessibility → {ContextAccessibility}", access, contextAccessibility)
            }

        member denv.UseGenericParameterStyle style =
            capturingLogger.LogDebug(">>> Entering UseGenericParameterStyle(style={Style})", style)
            { denv with
                genericParameterStyle = style
            capturingLogger.LogDebug("<<< Exiting UseGenericParameterStyle(style={Style})", style)
            capturingLogger.LogDebug("UseGenericParameterStyle(style={Style}): genericParameterStyle → {GenericParameterStyle}", style, genericParameterStyle)
            }

        member denv.UseTopLevelPrefixGenericParameterStyle() =
            let nestedStyle =
                match denv.genericParameterStyle with
                | TopLevelPrefix(nested) -> nested
                | style -> style

            { denv with
                capturingLogger.LogDebug(">>> Entering nestedStyle()")
                capturingLogger.LogDebug(">>> Entering UseTopLevelPrefixGenericParameterStyle()")
                capturingLogger.LogDebug("<<< Exiting nestedStyle()")
                genericParameterStyle = TopLevelPrefix(nestedStyle)
            }

        static member InitialForSigFileGeneration g =
            let denv =
                capturingLogger.LogDebug(">>> Entering denv()")
                { DisplayEnv.Empty g with
                    showInferenceTyparAnnotations = true
                    showHiddenMembers = true
                    showObsoleteMembers = true
                    showAttributes = true
                    suppressInlineKeyword = false
                    showDocumentation = true
                    shrinkOverloads = false
                    escapeKeywordNames = true
                    capturingLogger.LogDebug("denv(): escapeKeywordNames → {EscapeKeywordNames}", escapeKeywordNames)
                    capturingLogger.LogDebug("denv(): shrinkOverloads → {ShrinkOverloads}", shrinkOverloads)
                    capturingLogger.LogDebug("denv(): showObsoleteMembers → {ShowObsoleteMembers}", showObsoleteMembers)
                    capturingLogger.LogDebug("denv(): showInferenceTyparAnnotations → {ShowInferenceTyparAnnotations}", showInferenceTyparAnnotations)
                    capturingLogger.LogDebug("denv(): includeStaticParametersInTypeNames → {IncludeStaticParametersInTypeNames}", includeStaticParametersInTypeNames)
                    capturingLogger.LogDebug("denv(): showAttributes → {ShowAttributes}", showAttributes)
                    capturingLogger.LogDebug("denv(): showDocumentation → {ShowDocumentation}", showDocumentation)
                    capturingLogger.LogDebug("denv(): suppressInlineKeyword → {SuppressInlineKeyword}", suppressInlineKeyword)
                    capturingLogger.LogDebug("denv(): showHiddenMembers → {ShowHiddenMembers}", showHiddenMembers)
                    capturingLogger.LogDebug("<<< Exiting denv()")
                    includeStaticParametersInTypeNames = true
                }

            denv.SetOpenPaths
                [
                    RootPath
                    CorePath
                    CollectionsPath
                    ControlPath
                    (splitNamespace ExtraTopLevelOperatorsName)
                ]

    let (+.+) s1 s2 =
        if String.IsNullOrEmpty(s1) then s2 else !!s1 + "." + s2

    let layoutOfPath p =
        capturingLogger.LogDebug(">>> Entering layoutOfPath(p={P})", p)
        sepListL SepL.dot (List.map (tagNamespace >> wordL) p)

    let fullNameOfParentOfPubPath pp =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfPubPath(pp={Pp})", pp)
        match pp with
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfPubPath(pp={Pp})", pp)
        | PubPath([| _ |]) -> ValueNone
        | pp -> ValueSome(textOfPath pp.EnclosingPath)

    let fullNameOfParentOfPubPathAsLayout pp =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfPubPathAsLayout(pp={Pp})", pp)
        match pp with
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfPubPathAsLayout(pp={Pp})", pp)
        | PubPath([| _ |]) -> ValueNone
        | pp -> ValueSome(layoutOfPath (Array.toList pp.EnclosingPath))

    let fullNameOfPubPath (PubPath p) = textOfPath p
    let fullNameOfPubPathAsLayout (PubPath p) = layoutOfPath (Array.toList p)

    let fullNameOfParentOfNonLocalEntityRef (nlr: NonLocalEntityRef) =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfNonLocalEntityRef(nlr={Nlr})", nlr)
        if nlr.Path.Length < 2 then
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfNonLocalEntityRef(nlr={Nlr})", nlr)
            ValueNone
        else
            ValueSome(textOfPath nlr.EnclosingMangledPath)

    let fullNameOfParentOfNonLocalEntityRefAsLayout (nlr: NonLocalEntityRef) =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfNonLocalEntityRefAsLayout(nlr={Nlr})", nlr)
        if nlr.Path.Length < 2 then
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfNonLocalEntityRefAsLayout(nlr={Nlr})", nlr)
            ValueNone
        else
            ValueSome(layoutOfPath (List.ofArray nlr.EnclosingMangledPath))

    let fullNameOfParentOfEntityRef eref =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfEntityRef(eref={Eref})", eref)
        match eref with
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfEntityRef(eref={Eref})", eref)
        | ERefLocal x ->
            match x.PublicPath with
            | None -> ValueNone
            | Some ppath -> fullNameOfParentOfPubPath ppath
        | ERefNonLocal nlr -> fullNameOfParentOfNonLocalEntityRef nlr

    let fullNameOfParentOfEntityRefAsLayout eref =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfEntityRefAsLayout(eref={Eref})", eref)
        match eref with
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfEntityRefAsLayout(eref={Eref})", eref)
        | ERefLocal x ->
            match x.PublicPath with
            | None -> ValueNone
            | Some ppath -> fullNameOfParentOfPubPathAsLayout ppath
        | ERefNonLocal nlr -> fullNameOfParentOfNonLocalEntityRefAsLayout nlr

    let fullNameOfEntityRef nmF xref =
        capturingLogger.LogDebug(">>> Entering fullNameOfEntityRef(nmF={NmF},xref={Xref})", nmF, xref)
        match fullNameOfParentOfEntityRef xref with
            capturingLogger.LogDebug("<<< Exiting fullNameOfEntityRef(nmF={NmF},xref={Xref})", nmF, xref)
        | ValueNone -> nmF xref
        | ValueSome pathText -> pathText +.+ nmF xref

    let tagEntityRefName (xref: EntityRef) name =
        capturingLogger.LogDebug(">>> Entering tagEntityRefName(xref={Xref})", xref)
        if xref.IsNamespace then
            capturingLogger.LogDebug("<<< Exiting tagEntityRefName(xref={Xref})", xref)
            tagNamespace name
        elif xref.IsModule then
            tagModule name
        elif xref.IsTypeAbbrev then
            tagAlias name
        elif xref.IsFSharpDelegateTycon then
            tagDelegate name
        elif xref.IsILEnumTycon || xref.IsFSharpEnumTycon then
            tagEnum name
        elif xref.IsStructOrEnumTycon then
            tagStruct name
        elif isInterfaceTyconRef xref then
            tagInterface name
        elif xref.IsUnionTycon then
            tagUnion name
        elif xref.IsRecordTycon then
            tagRecord name
        else
            tagClass name

    let richTextOfEntityRefName xref name =
        capturingLogger.LogDebug(">>> Entering richTextOfEntityRefName(xref={Xref},name={Name})", xref, name)
        RichText.ofTaggedText (tagEntityRefName xref name)

    let richTextOfEntityName (entity: Entity) name =
        capturingLogger.LogDebug(">>> Entering richTextOfEntityName(entity={Entity})", entity)
        richTextOfEntityRefName (mkLocalEntityRef entity) name

    let richTextOfEntityRef (xref: EntityRef) =
        capturingLogger.LogDebug(">>> Entering richTextOfEntityRef(xref={Xref})", xref)
        richTextOfEntityRefName xref xref.DisplayName

    let richTextOfEntity (entity: Entity) =
        capturingLogger.LogDebug(">>> Entering richTextOfEntity(entity={Entity})", entity)
        richTextOfEntityName entity entity.DisplayName

    let tagValName g (v: Val) name =
        capturingLogger.LogDebug(">>> Entering tagValName(g={G},v={V})", g, v)
        let isDiscard (name: string) = name.StartsWithOrdinal "_"

        capturingLogger.LogDebug("<<< Exiting tagValName(g={G},v={V})", g, v)
        if v.IsMember then
            if (arityOfVal v).HasNoArgs then
                tagMember name
            else
                tagMethod name
        elif isForallFunctionTy g v.Type && not (isDiscard v.DisplayNameCore) then
            if IsOperatorDisplayName v.DisplayName then
                tagOperator name
            else
                tagFunction name
        elif not v.IsCompiledAsTopLevel && not (isDiscard v.DisplayNameCore) then
            tagLocal name
        elif v.IsModuleBinding then
            tagModuleBinding name
        else
            tagUnknownEntity name

    let richTextOfValName g (v: Val) =
        capturingLogger.LogDebug(">>> Entering richTextOfValName(g={G},v={V})", g, v)
        RichText.ofTaggedText (tagValName g v v.DisplayName)

    let fullDisplayTextOfTyconRef (tcref: TyconRef) =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfTyconRef(tcref={Tcref})", tcref)
        fullNameOfEntityRef (fun tcref -> tcref.DisplayNameWithStaticParametersAndUnderscoreTypars) tcref

    let fullNameOfEntityRefAsLayout nmF (xref: EntityRef) =
        capturingLogger.LogDebug(">>> Entering fullNameOfEntityRefAsLayout(nmF={NmF},xref={Xref})", nmF, xref)
        let navigableText =
            capturingLogger.LogDebug(">>> Entering navigableText()")
            tagEntityRefName xref (nmF xref) |> mkNav xref.DefinitionRange |> wordL

        match fullNameOfParentOfEntityRefAsLayout xref with
        | ValueNone -> navigableText
        | ValueSome pathText -> pathText ^^ SepL.dot ^^ navigableText

    let fullNameOfParentOfValRef vref =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfValRef(vref={Vref})", vref)
        match vref with
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfValRef(vref={Vref})", vref)
        | VRefLocal x ->
            match x.PublicPath, x.TryDeclaringEntity with
            | None, _ -> ValueNone
            | Some _, Parent eref -> ValueSome(fullNameOfEntityRef (fun (e: EntityRef) -> e.DemangledModuleOrNamespaceName) eref)
            | Some(ValPubPath(pp, _)), ParentNone -> ValueSome(fullNameOfPubPath pp)
        | VRefNonLocal nlr -> ValueSome(fullNameOfEntityRef (fun (x: EntityRef) -> x.DemangledModuleOrNamespaceName) nlr.EnclosingEntity)

    let fullNameOfParentOfValRefAsLayout vref =
        capturingLogger.LogDebug(">>> Entering fullNameOfParentOfValRefAsLayout(vref={Vref})", vref)
        match vref with
            capturingLogger.LogDebug("<<< Exiting fullNameOfParentOfValRefAsLayout(vref={Vref})", vref)
        | VRefLocal x ->
            match x.PublicPath, x.TryDeclaringEntity with
            | None, _ -> ValueNone
            | Some _, Parent eref -> ValueSome(fullNameOfEntityRefAsLayout (fun (e: EntityRef) -> e.DemangledModuleOrNamespaceName) eref)
            | Some(ValPubPath(pp, _)), ParentNone -> ValueSome(fullNameOfPubPathAsLayout pp)
        | VRefNonLocal nlr ->
            ValueSome(fullNameOfEntityRefAsLayout (fun (x: EntityRef) -> x.DemangledModuleOrNamespaceName) nlr.EnclosingEntity)

    let fullDisplayTextOfParentOfModRef eref = fullNameOfParentOfEntityRef eref

    let fullDisplayTextOfModRef r =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfModRef(r={R})", r)
        fullNameOfEntityRef (fun eref -> eref.DemangledModuleOrNamespaceName) r

    let fullDisplayTextOfModRefAsLayout r =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfModRefAsLayout(r={R})", r)
        fullNameOfEntityRefAsLayout (fun eref -> eref.DemangledModuleOrNamespaceName) r

    let fullDisplayTextOfTyconRefAsLayout tcref =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfTyconRefAsLayout(tcref={Tcref})", tcref)
        fullNameOfEntityRefAsLayout (fun tcref -> tcref.DisplayNameWithStaticParametersAndUnderscoreTypars) tcref

    let fullDisplayTextOfExnRef tcref =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfExnRef(tcref={Tcref})", tcref)
        fullNameOfEntityRef (fun tcref -> tcref.DisplayNameWithStaticParametersAndUnderscoreTypars) tcref

    let fullDisplayTextOfExnRefAsLayout tcref =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfExnRefAsLayout(tcref={Tcref})", tcref)
        fullNameOfEntityRefAsLayout (fun tcref -> tcref.DisplayNameWithStaticParametersAndUnderscoreTypars) tcref

    let fullDisplayTextOfUnionCaseRef (ucref: UnionCaseRef) =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfUnionCaseRef(ucref={Ucref})", ucref)
        fullDisplayTextOfTyconRef ucref.TyconRef +.+ ucref.CaseName

    let fullDisplayTextOfRecdFieldRef (rfref: RecdFieldRef) =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfRecdFieldRef(rfref={Rfref})", rfref)
        fullDisplayTextOfTyconRef rfref.TyconRef +.+ rfref.FieldName

    let fullDisplayTextOfValRef (vref: ValRef) =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfValRef(vref={Vref})", vref)
        match fullNameOfParentOfValRef vref with
            capturingLogger.LogDebug("<<< Exiting fullDisplayTextOfValRef(vref={Vref})", vref)
        | ValueNone -> vref.DisplayName
        | ValueSome pathText -> pathText +.+ vref.DisplayName

    let fullDisplayTextOfValRefAsLayout (vref: ValRef) =
        capturingLogger.LogDebug(">>> Entering fullDisplayTextOfValRefAsLayout(vref={Vref})", vref)
        let n =
            capturingLogger.LogDebug(">>> Entering n()")
            match vref.MemberInfo with
                capturingLogger.LogDebug("<<< Exiting n()")
            | None ->
                if vref.IsModuleBinding then
                    tagModuleBinding vref.DisplayName
                else
                    tagUnknownEntity vref.DisplayName
            | Some memberInfo ->
                match memberInfo.MemberFlags.MemberKind with
                | SynMemberKind.PropertyGet
                | SynMemberKind.PropertySet
                | SynMemberKind.PropertyGetSet -> tagProperty vref.DisplayName
                | SynMemberKind.ClassConstructor
                | SynMemberKind.Constructor -> tagMethod vref.DisplayName
                | SynMemberKind.Member ->
                    match vref.ValReprInfo with
                    | Some valReprInfo ->
                        let numArgGroups = valReprInfo.ArgInfos.Length

                        let isMethod =
                            capturingLogger.LogDebug(">>> Entering isMethod()")
                            if memberInfo.MemberFlags.IsInstance then
                                capturingLogger.LogDebug("<<< Exiting isMethod()")
                                numArgGroups > 1
                            else
                                numArgGroups > 0

                        if isMethod then
                            tagMethod vref.DisplayName
                        else
                            tagMember vref.DisplayName
                    | None -> tagMember vref.DisplayName

        match fullNameOfParentOfValRefAsLayout vref with
        | ValueNone -> wordL n
        | ValueSome pathText -> pathText ^^ SepL.dot ^^ wordL n
    //pathText +.+ vref.DisplayName

    // A qualified name is classified one component at a time: each name by what it names and each dot
    // as punctuation. Splicing the flattened text into a message instead would classify the dots, and
    // every component, as whatever the last component happens to be.
    let richTextOfPath p = toRichText (layoutOfPath p)

    let richTextOfQualifiedModRef r =
        capturingLogger.LogDebug(">>> Entering richTextOfQualifiedModRef(r={R})", r)
        toRichText (fullDisplayTextOfModRefAsLayout r)

    let richTextOfQualifiedTyconRef tcref =
        capturingLogger.LogDebug(">>> Entering richTextOfQualifiedTyconRef(tcref={Tcref})", tcref)
        toRichText (fullDisplayTextOfTyconRefAsLayout tcref)

    let richTextOfQualifiedValRef vref =
        capturingLogger.LogDebug(">>> Entering richTextOfQualifiedValRef(vref={Vref})", vref)
        toRichText (fullDisplayTextOfValRefAsLayout vref)

    let fullMangledPathToTyconRef (tcref: TyconRef) =
        capturingLogger.LogDebug(">>> Entering fullMangledPathToTyconRef(tcref={Tcref})", tcref)
        match tcref with
            capturingLogger.LogDebug("<<< Exiting fullMangledPathToTyconRef(tcref={Tcref})", tcref)
        | ERefLocal _ ->
            (match tcref.PublicPath with
             | None -> [||]
             | Some pp -> pp.EnclosingPath)
        | ERefNonLocal nlr -> nlr.EnclosingMangledPath

    /// generates a name like 'System.IComparable<System.Int32>.Get'
    let tyconRefToFullName (tcref: TyconRef) =
        capturingLogger.LogDebug(">>> Entering tyconRefToFullName(tcref={Tcref})", tcref)
        let namespaceParts =
            capturingLogger.LogDebug(">>> Entering namespaceParts()")
            // we need to ensure there are no collisions between (for example)
            // - ``IB<GlobalType>`` (non-generic)
            // - IB<'T> instantiated with 'T = GlobalType
            // This is only an issue for types inside the global namespace, because '.' is invalid even in a quoted identifier.
            // So if the type is in the global namespace, prepend 'global`', because '`' is also illegal -> there can be no quoted identifer with that name.
            capturingLogger.LogDebug("<<< Exiting namespaceParts()")
            match fullMangledPathToTyconRef tcref with
            | [||] -> [| "global`" |]
            | ns -> ns

        seq {
            yield! namespaceParts
            yield tcref.DisplayName
        }
        |> String.concat "."

    let rec qualifiedInterfaceImplementationNameAux g (x: TType) : string =
        match stripMeasuresFromTy g (stripTyEqnsAndErase true g x) with
        | TType_app(a, [], _) -> tyconRefToFullName a

        | TType_anon(a, b) ->
            let genericParameters =
                b |> Seq.map (qualifiedInterfaceImplementationNameAux g) |> String.concat ", "

            sprintf "%s<%s>" a.ILTypeRef.FullName genericParameters

        | TType_app(a, b, _) ->
            let genericParameters =
                b |> Seq.map (qualifiedInterfaceImplementationNameAux g) |> String.concat ", "

            sprintf "%s<%s>" (tyconRefToFullName a) genericParameters

        | TType_var(v, _) -> "'" + v.Name

        | _ -> failwithf "unexpected: expected TType_app but got %O" (x.GetType())

    /// for types in the global namespace, `global is prepended (note the backtick)
    let qualifiedInterfaceImplementationName g (ty: TType) memberName =
        capturingLogger.LogDebug(">>> Entering qualifiedInterfaceImplementationName(g={G},ty={Ty})", g, ty)
        let interfaceName = ty |> qualifiedInterfaceImplementationNameAux g
        capturingLogger.LogDebug("<<< Exiting qualifiedInterfaceImplementationName(g={G},ty={Ty})", g, ty)
        sprintf "%s.%s" interfaceName memberName

    let qualifiedMangledNameOfTyconRef tcref nm =
        capturingLogger.LogDebug(">>> Entering qualifiedMangledNameOfTyconRef(tcref={Tcref},nm={Nm})", tcref, nm)
        String.concat
        capturingLogger.LogDebug("<<< Exiting qualifiedMangledNameOfTyconRef(tcref={Tcref},nm={Nm})", tcref, nm)
            "-"
            (Array.toList (fullMangledPathToTyconRef tcref)
             @ [ tcref.LogicalName + "-" + nm ])

    let rec firstEq p1 p2 =
        capturingLogger.LogDebug(">>> Entering firstEq(p1={P1},p2={P2})", p1, p2)
        match p1 with
            capturingLogger.LogDebug("<<< Exiting firstEq(p1={P1},p2={P2})", p1, p2)
        | [] -> true
        | h1 :: t1 ->
            match p2 with
            | h2 :: t2 -> h1 = h2 && firstEq t1 t2
            | _ -> false

    let rec firstRem p1 p2 =
        capturingLogger.LogDebug(">>> Entering firstRem(p1={P1},p2={P2})", p1, p2)
        match p1 with
            capturingLogger.LogDebug("<<< Exiting firstRem(p1={P1},p2={P2})", p1, p2)
        | [] -> p2
        | _ :: t1 -> firstRem t1 (List.tail p2)

    let trimPathByDisplayEnv denv path =
        capturingLogger.LogDebug(">>> Entering trimPathByDisplayEnv(denv={Denv},path={Path})", denv, path)
        let findOpenedNamespace openedPath =
            capturingLogger.LogDebug(">>> Entering findOpenedNamespace(openedPath={OpenedPath})", openedPath)
            if firstEq openedPath path then
                capturingLogger.LogDebug("<<< Exiting findOpenedNamespace(openedPath={OpenedPath})", openedPath)
                let t2 = firstRem openedPath path
                if t2 <> [] then Some(textOfPath t2 + ".") else Some("")
            else
                None

        match List.tryPick findOpenedNamespace (denv.openTopPathsSorted.Force()) with
        | Some s -> s
        | None -> if isNil path then "" else textOfPath path + "."

    let superOfTycon (g: TcGlobals) (tycon: Tycon) =
        capturingLogger.LogDebug(">>> Entering superOfTycon(g={G})", g)
        match tycon.TypeContents.tcaug_super with
            capturingLogger.LogDebug("<<< Exiting superOfTycon(g={G})", g)
        | None -> g.obj_ty_noNulls
        | Some ty -> ty
