// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module FSharp.Compiler.ParseHelpers

open FSharp.Compiler.AbstractIL
open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.Features
open FSharp.Compiler.Syntax
open FSharp.Compiler.SyntaxTrivia
open FSharp.Compiler.SyntaxTreeOps
open FSharp.Compiler.UnicodeLexing
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Position
open FSharp.Compiler.Text.Range
open FSharp.Compiler.Xml
open Internal.Utilities.Library
open Internal.Utilities.Text.Lexing
open Internal.Utilities.Text.Parsing
open FSharp.Compiler.LexerStore

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
//------------------------------------------------------------------------
// Parsing: Error recovery exception for fsyacc
//------------------------------------------------------------------------

/// The error raised by the parse_error_rich function, which is called by the parser engine
/// when a syntax error occurs. The first object is the ParseErrorContext which contains a dump of
/// information about the grammar at the point where the error occurred, e.g. what tokens
/// are valid to shift next at that point in the grammar. This information is processed in CompileOps.fs.
[<NoEquality; NoComparison>]
exception SyntaxError of obj (* ParseErrorContext<_> *) * range: range

exception IndentationProblem of string * range

let warningStringOfCoords line column = sprintf "(%d:%d)" line (column + 1)

let warningStringOfPos (p: pos) = warningStringOfCoords p.Line p.Column

//------------------------------------------------------------------------
// Parsing: getting positions from the lexer
//------------------------------------------------------------------------

/// Get an F# compiler position from a lexer position
let posOfLexPosition (p: Position) = mkPos p.Line p.Column

/// Get an F# compiler range from a lexer range
let mkSynRange (p1: Position) (p2: Position) =
    capturingLogger.LogDebug(">>> Entering mkSynRange(p1={P1})", p1)
    if p1.FileIndex = p2.FileIndex then
        capturingLogger.LogDebug("<<< Exiting mkSynRange(p1={P1})", p1)
        mkFileIndexRange p1.FileIndex (posOfLexPosition p1) (posOfLexPosition p2)
    else
        // This means we had a #line directive in the middle of this syntax element.
        mkFileIndexRange p1.FileIndex (posOfLexPosition p1) (posOfLexPosition (p1.ShiftColumnBy 1))

type LexBuffer<'Char> with

    member lexbuf.LexemeRange = mkSynRange lexbuf.StartPos lexbuf.EndPos

/// Get the range corresponding to the result of a grammar rule while it is being reduced
let lhs (parseState: IParseState) =
    capturingLogger.LogDebug(">>> Entering lhs(parseState={ParseState})", parseState)
    let p1 = parseState.ResultStartPosition
    let p2 = parseState.ResultEndPosition
    capturingLogger.LogDebug("<<< Exiting lhs(parseState={ParseState})", parseState)
    mkSynRange p1 p2

/// Get the range covering two of the r.h.s. symbols of a grammar rule while it is being reduced
let rhs2 (parseState: IParseState) i j =
    capturingLogger.LogDebug(">>> Entering rhs2(parseState={ParseState})", parseState)
    let p1 = parseState.InputStartPosition i
    let p2 = parseState.InputEndPosition j
    capturingLogger.LogDebug("<<< Exiting rhs2(parseState={ParseState})", parseState)
    mkSynRange p1 p2

/// Get the range corresponding to one of the r.h.s. symbols of a grammar rule while it is being reduced
let rhs parseState i = rhs2 parseState i i

/// Split a trailing printf specifier (e.g. "%d") off an interpolated-string literal that precedes a
/// hole. '%%' is a literal escape, not a specifier.
let peelTrailingPrintfSpecifier (litText: string) : string * string option =
    capturingLogger.LogDebug(">>> Entering peelTrailingPrintfSpecifier(litText={LitText})", litText)
    let n = litText.Length
    let mutable i = 0
    let mutable specStart = -1

    while i < n && specStart < 0 do
        if litText[i] = '%' then
            if i + 1 < n && litText[i + 1] = '%' then
                i <- i + 2 // '%%' escape, keep scanning
            else
                specStart <- i // start of a real specifier
        else
            i <- i + 1

    // A real printf specifier ends, immediately before the hole, with a type character. Anything else
    // (for example the explicit '%P(' placeholder syntax) is left in the literal untouched.
    capturingLogger.LogDebug("<<< Exiting peelTrailingPrintfSpecifier(litText={LitText})", litText)
    if specStart < 0 || "bscdiuxXoBeEfFgGMOAat".IndexOf litText[n - 1] < 0 then
        litText, None
    else
        litText[.. specStart - 1], Some litText[specStart..]

/// Build the [String literal; FillExpr hole] pair for one interpolation hole, splitting the '{x,n}'
/// alignment out of its tuple encoding and peeling a trailing printf specifier onto the hole.
let mkInterpolatedStringFillParts (litText: string, litRange: range, fill: SynExpr * Ident option) =
    capturingLogger.LogDebug(">>> Entering mkInterpolatedStringFillParts(litText={LitText},litRange={LitRange},fill={Fill})", litText, litRange, fill)
    let fillExpr, qualifier = fill
    capturingLogger.LogDebug("<<< Exiting mkInterpolatedStringFillParts(litText={LitText},litRange={LitRange},fill={Fill})", litText, litRange, fill)

    let holeExpr, alignment =
        capturingLogger.LogDebug(">>> Entering holeExpr(alignment={Alignment})", alignment)
        match fillExpr with
            capturingLogger.LogDebug("<<< Exiting holeExpr(alignment={Alignment})", alignment)
        | SynExpr.Tuple(false, [ e; (SynExpr.Const(SynConst.Int32 _, _) as n) ], _, _) -> e, Some n
        | _ -> fillExpr, None

    let litValue, formatting =
        capturingLogger.LogDebug(">>> Entering litValue(formatting={Formatting})", formatting)
        match qualifier, alignment with
            capturingLogger.LogDebug("<<< Exiting litValue(formatting={Formatting})", formatting)
        | None, None ->
            match peelTrailingPrintfSpecifier litText with
            | lit, Some spec -> lit, SynInterpolationFormatting.Printf(spec, litRange)
            | _, None -> litText, SynInterpolationFormatting.DotNet(None, None)
        | _ -> litText, SynInterpolationFormatting.DotNet(alignment, qualifier)

    [
        SynInterpolatedStringPart.String(litValue, litRange)
        SynInterpolatedStringPart.FillExpr(holeExpr, formatting)
    ]

//------------------------------------------------------------------------
// Parsing/lexing: status of #if/#endif processing in lexing, used for continuations
// for whitespace tokens in parser specification.
//------------------------------------------------------------------------

type LexerIfdefStackEntry =
    | IfDefIf
    | IfDefElse
    | IfDefElif

/// Represents the active #if/#else blocks
type LexerIfdefStackEntries = (LexerIfdefStackEntry * range) list

type LexerIfdefStack = LexerIfdefStackEntries

/// Specifies how the 'endline' function in the lexer should continue after
/// it reaches end of line or eof. The options are to continue with 'token' function
/// or to continue with 'ifdefSkip' function.
[<RequireQualifiedAccess>]
type LexerEndlineContinuation =
    | Token
    | IfdefSkip of int * range: range

//------------------------------------------------------------------------
// Parsing: continuations for whitespace tokens
//------------------------------------------------------------------------

[<RequireQualifiedAccess>]
type LexerStringStyle =
    | Verbatim
    | TripleQuote
    | SingleQuote
    | ExtendedInterpolated

[<RequireQualifiedAccess; Struct>]
type LexerStringKind =
    {
        IsByteString: bool
        IsInterpolated: bool
        IsInterpolatedFirst: bool
    }

    static member String =
        {
            IsByteString = false
            IsInterpolated = false
            IsInterpolatedFirst = false
        }

    static member ByteString =
        {
            IsByteString = true
            IsInterpolated = false
            IsInterpolatedFirst = false
        }

    static member InterpolatedStringFirst =
        {
            IsByteString = false
            IsInterpolated = true
            IsInterpolatedFirst = true
        }

    static member InterpolatedStringPart =
        {
            IsByteString = false
            IsInterpolated = true
            IsInterpolatedFirst = false
        }

/// Represents the degree of nesting of '{..}' and the style of the string to continue afterwards, in an interpolation fill.
/// Nesting counters and styles of outer interpolating strings are pushed on this stack.
type LexerInterpolatedStringNesting = (int * LexerStringStyle * int * range option * range) list

/// The parser defines a number of tokens for whitespace and
/// comments eliminated by the lexer.  These carry a specification of
/// a continuation for the lexer for continued processing after we've dealt with
/// the whitespace.
[<RequireQualifiedAccess>]
[<NoComparison; NoEquality>]
type LexerContinuation =
    | Token of ifdef: LexerIfdefStackEntries * nesting: LexerInterpolatedStringNesting
    | IfDefSkip of ifdef: LexerIfdefStackEntries * nesting: LexerInterpolatedStringNesting * int * range: range
    | String of
        ifdef: LexerIfdefStackEntries *
        nesting: LexerInterpolatedStringNesting *
        style: LexerStringStyle *
        kind: LexerStringKind *
        delimLen: int *
        range: range
    | Comment of ifdef: LexerIfdefStackEntries * nesting: LexerInterpolatedStringNesting * int * range: range
    | SingleLineComment of ifdef: LexerIfdefStackEntries * nesting: LexerInterpolatedStringNesting * int * range: range
    | StringInComment of
        ifdef: LexerIfdefStackEntries *
        nesting: LexerInterpolatedStringNesting *
        style: LexerStringStyle *
        int *
        range: range
    | EndLine of ifdef: LexerIfdefStackEntries * nesting: LexerInterpolatedStringNesting * LexerEndlineContinuation

    static member Default = LexCont.Token([], [])

    member x.LexerIfdefStack =
        capturingLogger.LogDebug(">>> Entering LexerIfdefStack()")
        match x with
            capturingLogger.LogDebug("<<< Exiting LexerIfdefStack()")
        | LexCont.Token(ifdef = ifd)
        | LexCont.IfDefSkip(ifdef = ifd)
        | LexCont.String(ifdef = ifd)
        | LexCont.Comment(ifdef = ifd)
        | LexCont.SingleLineComment(ifdef = ifd)
        | LexCont.StringInComment(ifdef = ifd)
        | LexCont.EndLine(ifdef = ifd) -> ifd

    member x.LexerInterpStringNesting =
        capturingLogger.LogDebug(">>> Entering LexerInterpStringNesting()")
        match x with
            capturingLogger.LogDebug("<<< Exiting LexerInterpStringNesting()")
        | LexCont.Token(nesting = nesting)
        | LexCont.IfDefSkip(nesting = nesting)
        | LexCont.String(nesting = nesting)
        | LexCont.Comment(nesting = nesting)
        | LexCont.SingleLineComment(nesting = nesting)
        | LexCont.StringInComment(nesting = nesting)
        | LexCont.EndLine(nesting = nesting) -> nesting

and LexCont = LexerContinuation

//------------------------------------------------------------------------
// Parse IL assembly code
//------------------------------------------------------------------------

let ParseAssemblyCodeInstructions s reportLibraryOnlyFeatures langVersion m : IL.ILInstr[] =
#if NO_INLINE_IL_PARSER
    ignore s
    ignore isFeatureSupported

    errorR (Error((193, "Inline IL not valid in a hosted environment"), m))
    [||]
#else
    try
        AsciiParser.ilInstrs AsciiLexer.token (StringAsLexbuf(reportLibraryOnlyFeatures, langVersion, s))
    with _ ->
        errorR (Error(FSComp.SR.astParseEmbeddedILError (), m))
        [||]
#endif

let ParseAssemblyCodeType s reportLibraryOnlyFeatures langVersion m =
    capturingLogger.LogDebug(">>> Entering ParseAssemblyCodeType(s={S},reportLibraryOnlyFeatures={ReportLibraryOnlyFeatures},langVersion={LangVersion},m={M})", s, reportLibraryOnlyFeatures, langVersion, m)
    ignore s

#if NO_INLINE_IL_PARSER
    errorR (Error((193, "Inline IL not valid in a hosted environment"), m))
    IL.PrimaryAssemblyILGlobals.typ_Object
#else
    try
        AsciiParser.ilType AsciiLexer.token (StringAsLexbuf(reportLibraryOnlyFeatures, langVersion, s))
    with RecoverableParseError ->
        errorR (Error(FSComp.SR.astParseEmbeddedILTypeError (), m))
        IL.PrimaryAssemblyILGlobals.typ_Object
#endif

let grabXmlDocAtRangeStart (parseState: IParseState, optAttributes: SynAttributeList list, range: range) =
    capturingLogger.LogDebug(">>> Entering grabXmlDocAtRangeStart(parseState={ParseState},optAttributes={OptAttributes},range={Range})", parseState, optAttributes, range)
    let grabPoint =
        capturingLogger.LogDebug(">>> Entering grabPoint()")
        match optAttributes with
            capturingLogger.LogDebug("<<< Exiting grabPoint()")
        | [] -> range
        | h :: _ -> h.Range

    XmlDocStore.GrabXmlDocBeforeMarker(parseState.LexBuffer, grabPoint)

let grabXmlDoc (parseState: IParseState, optAttributes: SynAttributeList list, elemIdx) =
    capturingLogger.LogDebug(">>> Entering grabXmlDoc(parseState={ParseState},optAttributes={OptAttributes},elemIdx={ElemIdx})", parseState, optAttributes, elemIdx)
    grabXmlDocAtRangeStart (parseState, optAttributes, rhs parseState elemIdx)

let reportParseErrorAt m s = errorR (Error(s, m))

let raiseParseErrorAt m s =
    capturingLogger.LogDebug(">>> Entering raiseParseErrorAt(m={M},s={S})", m, s)
    reportParseErrorAt m s
    // This initiates error recovery
    capturingLogger.LogDebug("<<< Exiting raiseParseErrorAt(m={M},s={S})", m, s)
    raise RecoverableParseError

let (|GetIdent|SetIdent|OtherIdent|) (ident: Ident option) =
    match ident with
    | Some ident when ident.idText = "get" -> GetIdent ident.idRange
    | Some ident when ident.idText = "set" -> SetIdent ident.idRange
    | _ -> OtherIdent

let mkSynMemberDefnGetSet
    (parseState: IParseState)
    (opt_inline: range option)
    (mWith: range)
    (classDefnMemberGetSetElements:
        (range option * SynAttributeList list * (SynPat * range) * (range option * SynReturnInfo) option * range option * SynExpr * range) list)
    (mAnd: range option)
    (mWhole: range)
    (propertyNameBindingPat: SynPat)
    (optPropertyType: (range option * SynReturnInfo) option)
    (visNoLongerUsed: SynAccess option)
    flagsBuilderAndLeadingKeyword
    (attrs: SynAttributeList list)
    (rangeStart: range)
    : SynMemberDefn list =
    let isMutable = false
    let mutable hasGet = false
    let mutable hasSet = false

    let memFlagsBuilder, leadingKeyword = flagsBuilderAndLeadingKeyword
    let xmlDoc = grabXmlDocAtRangeStart (parseState, attrs, rangeStart)

    let tryMkSynMemberDefnMember
        (mOptInline: range option, optAttrs: SynAttributeList list, (bindingPat, mBindLhs), optReturnType, mEquals, expr, mExpr)
        : (SynMemberDefn * Ident option) option =
        let optInline = Option.isSome opt_inline || Option.isSome mOptInline
        // optional attributes are only applied to getters and setters
        // the "top level" attrs will be applied to both
        let optAttrs =
            optAttrs
            |> List.map (fun attrList ->
                { attrList with
                    capturingLogger.LogDebug(">>> Entering optAttrs()")
                    Attributes =
                        capturingLogger.LogDebug("<<< Exiting optAttrs()")
                        attrList.Attributes
                        |> List.map (fun a ->
                            { a with
                                AppliesToGetterAndSetter = true
                            capturingLogger.LogDebug("optAttrs(): AppliesToGetterAndSetter → {AppliesToGetterAndSetter}", AppliesToGetterAndSetter)
                            })
                })

        let attrs = attrs @ optAttrs

        let trivia: SynBindingTrivia =
            capturingLogger.LogDebug(">>> Entering trivia(SynBindingTrivia={SynBindingTrivia})", SynBindingTrivia)
            {
                LeadingKeyword = leadingKeyword
                InlineKeyword = mOptInline
                EqualsRange = mEquals
            capturingLogger.LogDebug("trivia(SynBindingTrivia={SynBindingTrivia}): EqualsRange → {EqualsRange}", SynBindingTrivia, EqualsRange)
            capturingLogger.LogDebug("trivia(SynBindingTrivia={SynBindingTrivia}): LeadingKeyword → {LeadingKeyword}", SynBindingTrivia, LeadingKeyword)
            capturingLogger.LogDebug("trivia(SynBindingTrivia={SynBindingTrivia}): InlineKeyword → {InlineKeyword}", SynBindingTrivia, InlineKeyword)
            }

        let binding =
            mkSynBinding
            capturingLogger.LogDebug("<<< Exiting trivia(SynBindingTrivia={SynBindingTrivia})", SynBindingTrivia)
                (xmlDoc, bindingPat)
                (visNoLongerUsed,
                 optInline,
                 isMutable,
                 mBindLhs,
                 DebugPointAtBinding.NoneAtInvisible,
                 optReturnType,
                 expr,
                 mExpr,
                 [],
                 attrs,
                 Some(memFlagsBuilder SynMemberKind.Member),
                 trivia)

        let (SynBinding(accessibility = vis; isInline = isInline; attributes = attrs; headPat = pv; range = mBindLhs)) =
            binding

        let memberKind =
            capturingLogger.LogDebug(">>> Entering memberKind()")
            let getset =
                capturingLogger.LogDebug(">>> Entering getset()")
                let rec go p =
                    match p with
                    | SynPat.LongIdent(longDotId = SynLongIdent([ id ], _, _)) -> id.idText
                    | SynPat.Named(SynIdent(nm, _), _, _, _)
                    | SynPat.As(_, SynPat.Named(SynIdent(nm, _), _, _, _), _) -> nm.idText
                    | SynPat.Typed(p, _, _) -> go p
                    | SynPat.Attrib(p, _, _) ->
                      capturingLogger.LogDebug(">>> Entering go(p={P})", p)
                      capturingLogger.LogDebug("<<< Exiting go(p={P})", p)
                      capturingLogger.LogDebug("go(p={P}): longDotId → {LongDotId}", p, longDotId)
                      capturingLogger.LogDebug("go(p={P}): typarDecls → {TyparDecls}", p, typarDecls)
                      capturingLogger.LogDebug("go(p={P}): accessibility → {Accessibility}", p, accessibility)
                      capturingLogger.LogDebug("go(p={P}): argPats → {ArgPats}", p, argPats)
                      go p
                    | _ -> raiseParseErrorAt mBindLhs (FSComp.SR.parsInvalidDeclarationSyntax ())

                go pv

            if getset = "get" then
                if hasGet then
                    reportParseErrorAt mBindLhs (FSComp.SR.parsGetAndOrSetRequired ())
                    None
                else
                    hasGet <- true
                    Some SynMemberKind.PropertyGet
            else if getset = "set" then
                if hasSet then
                    reportParseErrorAt mBindLhs (FSComp.SR.parsGetAndOrSetRequired ())
                    None
                else
                    hasSet <- true
                    Some SynMemberKind.PropertySet
            else
                raiseParseErrorAt mBindLhs (FSComp.SR.parsGetAndOrSetRequired ())

        match memberKind with
        | None -> None
        | Some memberKind ->

            // REVIEW: It's hard not to ignore the optPropertyType type annotation for 'set' properties. To apply it,
            // we should apply it to the last argument, but at this point we've already pushed the patterns that
            // make up the arguments onto the RHS. So we just always give a warning.

            (match optPropertyType with
             | Some _ -> errorR (Error(FSComp.SR.parsTypeAnnotationsOnGetSet (), mBindLhs))
             | None -> ())

            let optReturnType =
                capturingLogger.LogDebug(">>> Entering optReturnType()")
                match (memberKind, optReturnType) with
                    capturingLogger.LogDebug("<<< Exiting optReturnType()")
                | SynMemberKind.PropertySet, _ -> optReturnType
                | _, None -> optPropertyType
                | _ -> optReturnType

            // REDO with the correct member kind
            let binding =
                mkSynBinding
                    (PreXmlDoc.Empty, bindingPat)
                    (vis,
                     isInline,
                     isMutable,
                     mBindLhs,
                     DebugPointAtBinding.NoneAtInvisible,
                     optReturnType,
                     expr,
                     mExpr,
                     [],
                     attrs,
                     Some(memFlagsBuilder memberKind),
                     trivia)

            let (SynBinding(vis, _, isInline, _, attrs, doc, valSynData, pv, rhsRetInfo, rhsExpr, mBindLhs, spBind, trivia)) =
                binding

            let mWholeBindLhs =
                capturingLogger.LogDebug(">>> Entering mWholeBindLhs()")
                (mBindLhs, attrs)
                capturingLogger.LogDebug("<<< Exiting mWholeBindLhs()")
                ||> unionRangeWithListBy (fun (a: SynAttributeList) -> a.Range)

            let (SynValData(valInfo = valSynInfo)) = valSynData

            // Setters have all arguments tupled in their internal TAST form, though they don't appear to be
            // tupled from the syntax
            let memFlags: SynMemberFlags = memFlagsBuilder memberKind

            let valSynInfo =
                capturingLogger.LogDebug(">>> Entering valSynInfo()")
                let adjustValueArg valueArg =
                    capturingLogger.LogDebug(">>> Entering adjustValueArg(valueArg={ValueArg})", valueArg)
                    match valueArg with
                        capturingLogger.LogDebug("<<< Exiting adjustValueArg(valueArg={ValueArg})", valueArg)
                    | [ _ ] -> valueArg
                    | _ -> SynInfo.unnamedTopArg

                match memberKind, valSynInfo, memFlags.IsInstance with
                | SynMemberKind.PropertyGet, SynValInfo([], _ret), false
                | SynMemberKind.PropertyGet, SynValInfo([ _ ], _ret), true ->
                    raiseParseErrorAt mWholeBindLhs (FSComp.SR.parsGetterMustHaveAtLeastOneArgument ())

                | SynMemberKind.PropertyGet, SynValInfo(thisArg :: indexOrUnitArgs :: rest, ret), true ->
                    if not rest.IsEmpty then
                        reportParseErrorAt mWholeBindLhs (FSComp.SR.parsGetterAtMostOneArgument ())

                    SynValInfo([ thisArg; indexOrUnitArgs ], ret)

                | SynMemberKind.PropertyGet, SynValInfo(indexOrUnitArgs :: rest, ret), false ->
                    if not rest.IsEmpty then
                        reportParseErrorAt mWholeBindLhs (FSComp.SR.parsGetterAtMostOneArgument ())

                    SynValInfo([ indexOrUnitArgs ], ret)

                | SynMemberKind.PropertySet, SynValInfo([ thisArg; valueArg ], ret), true ->
                    SynValInfo([ thisArg; adjustValueArg valueArg ], ret)

                | SynMemberKind.PropertySet, SynValInfo(thisArg :: indexArgs :: valueArg :: rest, ret), true ->
                    if not rest.IsEmpty then
                        reportParseErrorAt mWholeBindLhs (FSComp.SR.parsSetterAtMostTwoArguments ())

                    SynValInfo([ thisArg; indexArgs @ adjustValueArg valueArg ], ret)

                | SynMemberKind.PropertySet, SynValInfo([ valueArg ], ret), false -> SynValInfo([ adjustValueArg valueArg ], ret)

                | SynMemberKind.PropertySet, SynValInfo(indexArgs :: valueArg :: rest, ret), _ ->
                    if not rest.IsEmpty then
                        reportParseErrorAt mWholeBindLhs (FSComp.SR.parsSetterAtMostTwoArguments ())

                    SynValInfo([ indexArgs @ adjustValueArg valueArg ], ret)

                | _ ->
                    // should be unreachable, cover just in case
                    raiseParseErrorAt mWholeBindLhs (FSComp.SR.parsInvalidProperty ())

            let valSynData = SynValData(Some(memFlags), valSynInfo, None)

            // Fold together the information from the first lambda pattern and the get/set binding
            // This uses the 'this' variable from the first and the patterns for the get/set binding,
            // replacing the get/set identifier. A little gross.

            let (bindingPatAdjusted, getOrSetIdentOpt), xmlDocAdjusted =
                let bindingOuter =
                    capturingLogger.LogDebug(">>> Entering bindingOuter()")
                    mkSynBinding
                    capturingLogger.LogDebug("<<< Exiting bindingOuter()")
                        (xmlDoc, propertyNameBindingPat)
                        (vis,
                         optInline,
                         isMutable,
                         mWholeBindLhs,
                         spBind,
                         optReturnType,
                         expr,
                         mExpr,
                         [],
                         attrs,
                         Some(memFlagsBuilder SynMemberKind.Member),
                         trivia)

                let (SynBinding(_, _, _, _, _, doc2, _, bindingPatOuter, _, _, _, _, _)) =
                    bindingOuter

                let lidOuter, lidVisOuter =
                    capturingLogger.LogDebug(">>> Entering lidOuter(lidVisOuter={LidVisOuter})", lidVisOuter)
                    match bindingPatOuter with
                        capturingLogger.LogDebug("<<< Exiting lidOuter(lidVisOuter={LidVisOuter})", lidVisOuter)
                    | SynPat.LongIdent(lid, _, None, SynArgPats.Pats [], lidVisOuter, _m) -> lid, lidVisOuter
                    | SynPat.Named(SynIdent(id, _), _, visOuter, _m)
                    | SynPat.As(_, SynPat.Named(SynIdent(id, _), _, visOuter, _m), _) -> SynLongIdent([ id ], [], [ None ]), visOuter
                    | _ -> raiseParseErrorAt mWholeBindLhs (FSComp.SR.parsInvalidDeclarationSyntax ())

                // Merge the visibility from the outer point with the inner point, e.g.
                //    member <VIS1>  this.Size with <VIS2> get ()      = m_size

                let mergeLidVisOuter lidVisInner =
                    capturingLogger.LogDebug(">>> Entering mergeLidVisOuter(lidVisInner={LidVisInner})", lidVisInner)
                    match lidVisInner, lidVisOuter with
                        capturingLogger.LogDebug("<<< Exiting mergeLidVisOuter(lidVisInner={LidVisInner})", lidVisInner)
                    | None, None -> None
                    | Some lidVisInner, None
                    | None, Some lidVisInner -> Some lidVisInner
                    | Some _, Some _ ->
                        errorR (Error(FSComp.SR.parsMultipleAccessibilitiesForGetSet (), mWholeBindLhs))
                        lidVisInner

                // Replace the "get" or the "set" with the right name
                let rec go p =
                    match p with
                    | SynPat.LongIdent(
                        longDotId = SynLongIdent([ id ], _, _)
                        typarDecls = tyargs
                        argPats = SynArgPats.Pats args
                        accessibility = lidVisInner
                        range = m) ->
                            capturingLogger.LogDebug("go(p={P}): range → {Range}", p, range)
                        // Setters have all arguments tupled in their internal form, though they don't
                        // appear to be tupled from the syntax. Somewhat unfortunate
                        let args =
                            if id.idText = "set" then
                                match args with
                                    capturingLogger.LogDebug(">>> Entering args()")
                                | [ SynPat.Paren(SynPat.Tuple(false, indexPats, commas, _), indexPatRange); valuePat ] when
                                capturingLogger.LogDebug("<<< Exiting args()")
                                    id.idText = "set"
                                    ->
                                        capturingLogger.LogDebug("args(): id.idText → {Arg0}", id.idText)
                                    [
                                        SynPat.Tuple(false, indexPats @ [ valuePat ], commas, unionRanges indexPatRange valuePat.Range)
                                    ]
                                | [ indexPat; valuePat ] -> [ SynPat.Tuple(false, args, [], unionRanges indexPat.Range valuePat.Range) ]
                                | [ valuePat ] -> [ valuePat ]
                                | _ -> raiseParseErrorAt m (FSComp.SR.parsSetSyntax ())
                            else
                                args

                        SynPat.LongIdent(lidOuter, Some id, tyargs, SynArgPats.Pats args, mergeLidVisOuter lidVisInner, m), Some id
                    | SynPat.Named(_, _, lidVisInner, m)
                    | SynPat.As(_, SynPat.Named(_, _, lidVisInner, m), _) ->
                        SynPat.LongIdent(lidOuter, None, None, SynArgPats.Pats [], mergeLidVisOuter lidVisInner, m), None
                    | SynPat.Typed(p, ty, m) ->
                        let p, id = go p
                        SynPat.Typed(p, ty, m), id
                    | SynPat.Attrib(p, attribs, m) ->
                        let p, id = go p
                        SynPat.Attrib(p, attribs, m), id
                    | SynPat.Wild m -> SynPat.Wild(m), None
                    | _ -> raiseParseErrorAt mWholeBindLhs (FSComp.SR.parsInvalidDeclarationSyntax ())

                go pv, PreXmlDoc.Merge doc2 doc

            let binding =
                SynBinding(
                    vis,
                    SynBindingKind.Normal,
                    isInline,
                    isMutable,
                    attrs,
                    xmlDocAdjusted,
                    valSynData,
                    bindingPatAdjusted,
                    rhsRetInfo,
                    rhsExpr,
                    mWholeBindLhs,
                    spBind,
                    trivia
                )

            let memberRange =
                capturingLogger.LogDebug(">>> Entering memberRange()")
                capturingLogger.LogDebug("<<< Exiting memberRange()")
                unionRanges rangeStart mWhole |> unionRangeWithXmlDoc xmlDocAdjusted

            Some(SynMemberDefn.Member(binding, memberRange), getOrSetIdentOpt)

    // Iterate over 1 or 2 'get'/'set' entries
    match classDefnMemberGetSetElements with
    | [ h ] ->
        match tryMkSynMemberDefnMember h with
        | Some(memberDefn, getSetIdentOpt) ->
            match memberDefn, getSetIdentOpt with
            | SynMemberDefn.Member _, None -> [ memberDefn ]
            | SynMemberDefn.Member(binding, m), Some getOrSet ->
                if getOrSet.idText = "get" then
                    let trivia =
                        {
                            InlineKeyword = opt_inline
                            WithKeyword = mWith
                            GetKeyword = Some getOrSet.idRange
                            AndKeyword = None
                            SetKeyword = None
                        }

                    [ SynMemberDefn.GetSetMember(Some binding, None, m, trivia) ]
                else
                    let trivia =
                        {
                            InlineKeyword = opt_inline
                            WithKeyword = mWith
                            GetKeyword = None
                            AndKeyword = None
                            capturingLogger.LogDebug(">>> Entering trivia()")
                            capturingLogger.LogDebug("<<< Exiting trivia()")
                            capturingLogger.LogDebug("trivia(): InlineKeyword → {InlineKeyword}", InlineKeyword)
                            capturingLogger.LogDebug("trivia(): WithKeyword → {WithKeyword}", WithKeyword)
                            capturingLogger.LogDebug("trivia(): GetKeyword → {GetKeyword}", GetKeyword)
                            capturingLogger.LogDebug("trivia(): AndKeyword → {AndKeyword}", AndKeyword)
                            SetKeyword = Some getOrSet.idRange
                        }

                    [ SynMemberDefn.GetSetMember(None, Some binding, m, trivia) ]
            | _ -> []
        | None -> []
    | [ g; s ] ->
        let getter = tryMkSynMemberDefnMember g
        let setter = tryMkSynMemberDefnMember s

        match getter, setter with
        | Some(SynMemberDefn.Member(getBinding, m1), GetIdent mGet), Some(SynMemberDefn.Member(setBinding, m2), SetIdent mSet)
        | Some(SynMemberDefn.Member(setBinding, m1), SetIdent mSet), Some(SynMemberDefn.Member(getBinding, m2), GetIdent mGet) ->
            let range = unionRanges m1 m2

            let trivia =
                {
                    InlineKeyword = opt_inline
                    WithKeyword = mWith
                    GetKeyword = Some mGet
                    AndKeyword = mAnd
                    capturingLogger.LogDebug(">>> Entering range()")
                    capturingLogger.LogDebug("<<< Exiting range()")
                    SetKeyword = Some mSet
                }

            [ SynMemberDefn.GetSetMember(Some getBinding, Some setBinding, range, trivia) ]
        | Some(SynMemberDefn.Member(binding, m), getOrSet), None
        | None, Some(SynMemberDefn.Member(binding, m), getOrSet) ->
            let trivia =
                match getOrSet with
                | GetIdent mGet ->
                    {
                    capturingLogger.LogDebug(">>> Entering trivia()")
                    capturingLogger.LogDebug("trivia(): SetKeyword → {SetKeyword}", SetKeyword)
                        InlineKeyword = opt_inline
                        capturingLogger.LogDebug("<<< Exiting trivia()")
                        WithKeyword = mWith
                        GetKeyword = Some mGet
                        AndKeyword = mAnd
                        SetKeyword = None
                    }
                | SetIdent mSet ->
                    {
                        InlineKeyword = opt_inline
                        WithKeyword = mWith
                        GetKeyword = None
                        AndKeyword = mAnd
                        SetKeyword = Some mSet
                    }
                | OtherIdent ->
                    {
                        InlineKeyword = opt_inline
                        WithKeyword = mWith
                        AndKeyword = mAnd
                        GetKeyword = None
                        SetKeyword = None
                    }

            if trivia.GetKeyword.IsSome then
                [ SynMemberDefn.GetSetMember(Some binding, None, m, trivia) ]
            elif trivia.SetKeyword.IsSome then
                [ SynMemberDefn.GetSetMember(None, Some binding, m, trivia) ]
            else
                []
        | _ -> []
    | _ -> []

//  Input Text               Precedence by Parser        Adjustment
//
//  ^T.Ident                 ^(T.Ident)                  (^T).Ident
//  ^T.Ident[idx]            ^(T.Ident[idx])             (^T).Ident[idx]
//  ^T.Ident.[idx]           ^(T.Ident.[idx])            (^T).Ident.[idx]
//  ^T.Ident.Ident2          ^(T.Ident.Ident2)           (^T).Ident.Ident2
//  ^T.Ident(args).Ident3    ^(T.Ident(args).Ident3)     (^T).Ident(args).Ident3
//  ^T.(+)(args)             ^(T.(+)(args))              (^T).(+)(args).Ident3
let adjustHatPrefixToTyparLookup mFull rightExpr =
    capturingLogger.LogDebug(">>> Entering adjustHatPrefixToTyparLookup(mFull={MFull},rightExpr={RightExpr})", mFull, rightExpr)
    let rec take inp =
        capturingLogger.LogDebug(">>> Entering take(inp={Inp})", inp)
        match inp with
            capturingLogger.LogDebug("<<< Exiting take(inp={Inp})", inp)
        | SynExpr.Ident(typarIdent)
        | SynExpr.LongIdent(false, SynLongIdent([ typarIdent ], _, _), None, _) ->
            let typar = SynTypar(typarIdent, TyparStaticReq.HeadType, false)
            capturingLogger.LogDebug("take(inp={Inp}): typar → {Typar}", inp, typar)
            SynExpr.Typar(typar, mFull)
        | SynExpr.LongIdent(false, SynLongIdent(typarIdent :: items, dotm :: dots, _ :: itemTrivias), None, _) ->
            let typar = SynTypar(typarIdent, TyparStaticReq.HeadType, false)
            let lookup = SynLongIdent(items, dots, itemTrivias)
            capturingLogger.LogDebug("take(inp={Inp}): lookup → {Lookup}", inp, lookup)
            SynExpr.DotGet(SynExpr.Typar(typar, mFull), dotm, lookup, mFull)
        | SynExpr.App(isAtomic, false, funcExpr, argExpr, m) ->
            let funcExpr2 = take funcExpr
            SynExpr.App(isAtomic, false, funcExpr2, argExpr, unionRanges funcExpr2.Range m)
        | SynExpr.DotGet(leftExpr, dotm, lookup, m) ->
            let leftExpr2 = take leftExpr
            SynExpr.DotGet(leftExpr2, dotm, lookup, m)
        | SynExpr.DotIndexedGet(leftExpr, indexArg, dotm, m) ->
            let leftExpr2 = take leftExpr
            SynExpr.DotIndexedGet(leftExpr2, indexArg, dotm, m)
        | _ ->
            reportParseErrorAt mFull (FSComp.SR.parsIncompleteTyparExpr2 ())
            arbExpr ("hatExpr1", mFull)

    take rightExpr

// The last element of elementTypes does not have a star or slash
let mkSynTypeTuple (elementTypes: SynTupleTypeSegment list) : SynType =
    capturingLogger.LogDebug(">>> Entering mkSynTypeTuple(elementTypes={ElementTypes})", elementTypes)
    let range =
        capturingLogger.LogDebug(">>> Entering range()")
        match elementTypes with
            capturingLogger.LogDebug("<<< Exiting range()")
        | [] -> range0
        | head :: tail ->

            (head.Range, tail)
            ||> List.fold (fun acc segment -> unionRanges acc segment.Range)

    SynType.Tuple(false, elementTypes, range)

#if DEBUG
let debugPrint s =
    capturingLogger.LogDebug(">>> Entering debugPrint(s={S})", s)
    if Flags.debug then
        capturingLogger.LogDebug("<<< Exiting debugPrint(s={S})", s)
        printfn "\n%s" s
#else
let debugPrint s = ignore s
#endif

let exprFromParseError (e: SynExpr) = SynExpr.FromParseError(e, e.Range)

let patFromParseError (e: SynPat) = SynPat.FromParseError(e, e.Range)

// record bindings returned by the recdExprBindings rule has shape:
// (binding, separator-before-this-binding)
// this function converts arguments from form
// binding1 (binding2*sep1, binding3*sep2...) sepN
// to form
// binding1*sep1, binding2*sep2
let rebindRanges first fields lastSep =
    capturingLogger.LogDebug(">>> Entering rebindRanges(first={First},fields={Fields},lastSep={LastSep})", first, fields, lastSep)
    let calculateFieldRange (lidwd: SynLongIdent) (mEquals: range option) (value: SynExpr option) =
        capturingLogger.LogDebug(">>> Entering calculateFieldRange(lidwd={Lidwd})", lidwd)
        match lidwd with
            capturingLogger.LogDebug("<<< Exiting calculateFieldRange(lidwd={Lidwd})", lidwd)
        | SynLongIdent([], _, _) ->
            // Special case used in inherit clause
            match mEquals, value with
            | Some mEq, Some expr -> unionRanges mEq expr.Range
            | Some mEq, None -> mEq
            | None, Some expr -> expr.Range
            | None, None -> range0
        | _ ->
            // Normal case
            match value with
            | Some expr -> unionRanges lidwd.Range expr.Range
            | None ->
                match mEquals with
                | Some mEq -> unionRanges lidwd.Range mEq
                | None -> lidwd.Range

    let rec run fieldOrSpread l acc =
        capturingLogger.LogDebug(">>> Entering run(fieldOrSpread={FieldOrSpread},l={L},acc={Acc})", fieldOrSpread, l, acc)
        match fieldOrSpread with
            capturingLogger.LogDebug("<<< Exiting run(fieldOrSpread={FieldOrSpread},l={L},acc={Acc})", fieldOrSpread, l, acc)
        | RecordBinding.Field((lidwd, _ as name), mEquals, value) ->
            let fieldRange = calculateFieldRange lidwd mEquals value

            match l with
            | [] ->
                let field =
                    capturingLogger.LogDebug(">>> Entering field()")
                    SynExprRecordFieldOrSpread.Field(SynExprRecordField(name, mEquals, value, fieldRange), lastSep)

                List.rev (field :: acc)
            | (f, m) :: xs ->
                let field =
                    SynExprRecordFieldOrSpread.Field(SynExprRecordField(name, mEquals, value, fieldRange), m)

                run f xs (field :: acc)

        | RecordBinding.Spread spread ->
            match l with
            | [] -> List.rev (SynExprRecordFieldOrSpread.Spread(spread, lastSep) :: acc)
            | (f, _) :: xs -> run f xs (SynExprRecordFieldOrSpread.Spread(spread, lastSep) :: acc)

    run first fields []

let mkUnderscoreRecdField m =
    capturingLogger.LogDebug(">>> Entering mkUnderscoreRecdField(m={M})", m)
    SynLongIdent([ ident ("_", m) ], [], [ None ]), false

let mkRecdField (lidwd: SynLongIdent) = lidwd, true

// Used for 'do expr' in a class.
let mkSynDoBinding (vis: SynAccess option, mDo, expr, m) =
    capturingLogger.LogDebug(">>> Entering mkSynDoBinding(vis={Vis},mDo={MDo},expr={Expr},m={M})", vis, mDo, expr, m)
    match vis with
    | Some vis -> errorR (Error(FSComp.SR.parsDoCannotHaveVisibilityDeclarations (RichText.mkKeyword (vis |> string)), m))
    | None -> ()

    capturingLogger.LogDebug("<<< Exiting mkSynDoBinding(vis={Vis},mDo={MDo},expr={Expr},m={M})", vis, mDo, expr, m)
    SynBinding(
        None,
        SynBindingKind.Do,
        false,
        false,
        [],
        PreXmlDoc.Empty,
        SynInfo.emptySynValData,
        SynPat.Const(SynConst.Unit, m),
        None,
        expr,
        m,
        DebugPointAtBinding.NoneAtDo,
        {
            LeadingKeyword = SynLeadingKeyword.Do mDo
            InlineKeyword = None
            EqualsRange = None
        capturingLogger.LogDebug("mkSynDoBinding(vis={Vis},mDo={MDo},expr={Expr},m={M}): EqualsRange → {EqualsRange}", vis, mDo, expr, m, EqualsRange)
        capturingLogger.LogDebug("mkSynDoBinding(vis={Vis},mDo={MDo},expr={Expr},m={M}): InlineKeyword → {InlineKeyword}", vis, mDo, expr, m, InlineKeyword)
        capturingLogger.LogDebug("mkSynDoBinding(vis={Vis},mDo={MDo},expr={Expr},m={M}): LeadingKeyword → {LeadingKeyword}", vis, mDo, expr, m, LeadingKeyword)
        }
    )

let mkSynExprDecl (e: SynExpr) = SynModuleDecl.Expr(e, e.Range)

let addAttribs attrs p = SynPat.Attrib(p, attrs, p.Range)

let unionRangeWithPos (r: range) p =
    capturingLogger.LogDebug(">>> Entering unionRangeWithPos(r={R})", r)
    let r2 = withStartEnd p p r
    capturingLogger.LogDebug("<<< Exiting unionRangeWithPos(r={R})", r)
    unionRanges r r2

/// Report a good error at the end of file, e.g. for non-terminated strings
let checkEndOfFileError t =
    capturingLogger.LogDebug(">>> Entering checkEndOfFileError(t={T})", t)
    match t with
        capturingLogger.LogDebug("<<< Exiting checkEndOfFileError(t={T})", t)
    | LexCont.IfDefSkip(_, _, _, m) -> reportParseErrorAt m (FSComp.SR.parsEofInHashIf ())

    | LexCont.String(_, _, LexerStringStyle.SingleQuote, kind, _, m) ->
        if kind.IsInterpolated then
            reportParseErrorAt m (FSComp.SR.parsEofInInterpolatedString ())
        else
            reportParseErrorAt m (FSComp.SR.parsEofInString ())

    | LexCont.String(_, _, LexerStringStyle.ExtendedInterpolated, kind, _, m)
    | LexCont.String(_, _, LexerStringStyle.TripleQuote, kind, _, m) ->
        if kind.IsInterpolated then
            reportParseErrorAt m (FSComp.SR.parsEofInInterpolatedTripleQuoteString ())
        else
            reportParseErrorAt m (FSComp.SR.parsEofInTripleQuoteString ())

    | LexCont.String(_, _, LexerStringStyle.Verbatim, kind, _, m) ->
        if kind.IsInterpolated then
            reportParseErrorAt m (FSComp.SR.parsEofInInterpolatedVerbatimString ())
        else
            reportParseErrorAt m (FSComp.SR.parsEofInVerbatimString ())

    | LexCont.Comment(_, _, _, m) -> reportParseErrorAt m (FSComp.SR.parsEofInComment ())

    | LexCont.SingleLineComment(_, _, _, m) -> reportParseErrorAt m (FSComp.SR.parsEofInComment ())

    | LexCont.StringInComment(_, _, LexerStringStyle.SingleQuote, _, m) -> reportParseErrorAt m (FSComp.SR.parsEofInStringInComment ())

    | LexCont.StringInComment(_, _, LexerStringStyle.Verbatim, _, m) -> reportParseErrorAt m (FSComp.SR.parsEofInVerbatimStringInComment ())

    | LexCont.StringInComment(_, _, LexerStringStyle.ExtendedInterpolated, _, m)
    | LexCont.StringInComment(_, _, LexerStringStyle.TripleQuote, _, m) ->
        reportParseErrorAt m (FSComp.SR.parsEofInTripleQuoteStringInComment ())

    | LexCont.EndLine(_, _, LexerEndlineContinuation.IfdefSkip(_, m)) -> reportParseErrorAt m (FSComp.SR.parsEofInDirective ())

    | LexCont.EndLine(endifs, nesting, LexerEndlineContinuation.Token)
    | LexCont.Token(endifs, nesting) ->
        match endifs with
        | [] -> ()
        | (_, m) :: _ -> reportParseErrorAt m (FSComp.SR.parsNoHashEndIfFound ())

        match nesting with
        | [] -> ()
        | (_, _, _, _, m) :: _ -> reportParseErrorAt m (FSComp.SR.parsEofInInterpolatedStringFill ())

type BindingSet = BindingSetPreAttrs of range * bool * bool * (SynAttributes -> SynAccess option -> SynAttributes * SynBinding list) * range

let mkClassMemberLocalBindings
    (isStatic, initialRangeOpt, attrs, vis, BindingSetPreAttrs(_, isRec, isUse, declsPreAttrs, bindingSetRange), mIn)
    =
    let ignoredFreeAttrs, decls = declsPreAttrs attrs vis

    let mWhole =
        capturingLogger.LogDebug(">>> Entering mWhole()")
        match initialRangeOpt with
        | None -> bindingSetRange
        | Some m ->
          capturingLogger.LogDebug("<<< Exiting mWhole()")
          unionRanges m bindingSetRange
        // decls could have a leading attribute
        |> fun m -> (m, decls) ||> unionRangeWithListBy (fun (SynBinding(range = m)) -> m)
        |> fun m ->
            match mIn with
            | None -> m
            | Some mIn -> unionRanges m mIn

    if not (isNil ignoredFreeAttrs) then
        warning (Error(FSComp.SR.parsAttributesIgnored (), mWhole))

    if isUse then
        errorR (Error(FSComp.SR.parsUseBindingsIllegalInImplicitClassConstructors (), mWhole))

    let decls =
        capturingLogger.LogDebug(">>> Entering decls()")
        match initialRangeOpt, decls with
            capturingLogger.LogDebug("<<< Exiting decls()")
        | _, [] -> []
        | Some mStatic, SynBinding(a0, k, il, im, a, x, v, h, ri, e, m, dp, trivia) :: rest ->
            // prepend static keyword to existing leading keyword.
            let trivia =
                match trivia.LeadingKeyword with
                | SynLeadingKeyword.LetRec(mLet, mRec) ->
                    { trivia with
                        LeadingKeyword = SynLeadingKeyword.StaticLetRec(mStatic, mLet, mRec)
                    }
                | SynLeadingKeyword.Let mLet ->
                    { trivia with
                        LeadingKeyword = SynLeadingKeyword.StaticLet(mStatic, mLet)
                    }
                | SynLeadingKeyword.Do mDo ->
                    { trivia with
                        LeadingKeyword = SynLeadingKeyword.StaticDo(mStatic, mDo)
                    }
                | _ -> trivia

            SynBinding(a0, k, il, im, a, x, v, h, ri, e, m, dp, trivia) :: rest
        | None, decls -> decls

    SynMemberDefn.LetBindings(decls, isStatic, isRec, mWhole, { InKeyword = mIn })

/// Creates a SynExprAndBang node for and! bindings in computation expressions
let mkAndBang (mKeyword: range, pat: SynPat, returnInfo: SynBindingReturnInfo option, rhs: SynExpr, mWhole: range, mEquals: range) =
    capturingLogger.LogDebug(">>> Entering mkAndBang(mKeyword={MKeyword},pat={Pat},returnInfo={ReturnInfo},rhs={Rhs},mWhole={MWhole},mEquals={MEquals})", mKeyword, pat, returnInfo, rhs, mWhole, mEquals)
    let spBind = DebugPointAtBinding.Yes(unionRanges mKeyword rhs.Range)
    capturingLogger.LogDebug("<<< Exiting mkAndBang(mKeyword={MKeyword},pat={Pat},returnInfo={ReturnInfo},rhs={Rhs},mWhole={MWhole},mEquals={MEquals})", mKeyword, pat, returnInfo, rhs, mWhole, mEquals)
    capturingLogger.LogDebug("mkAndBang(mKeyword={MKeyword},pat={Pat},returnInfo={ReturnInfo},rhs={Rhs},mWhole={MWhole},mEquals={MEquals}): spBind → {SpBind}", mKeyword, pat, returnInfo, rhs, mWhole, mEquals, spBind)

    let trivia: SynBindingTrivia =
        {
            LeadingKeyword = SynLeadingKeyword.AndBang mKeyword
            InlineKeyword = None
            EqualsRange = Some mEquals
        }

    SynBinding(
        accessibility = None,
        kind = SynBindingKind.Normal,
        isInline = false,
        isMutable = false,
        attributes = [],
        xmlDoc = PreXmlDoc.Empty,
        valData = SynInfo.emptySynValData,
        headPat = pat,
        returnInfo = returnInfo,
        expr = rhs,
        range = mWhole,
        debugPoint = spBind,
        trivia = trivia
    )

let mkDefnBindings (mWhole, BindingSetPreAttrs(_, isRec, isUse, declsPreAttrs, _bindingSetRange), attrs, vis, attrsm, mIn) =
    capturingLogger.LogDebug(">>> Entering mkDefnBindings(mWhole={MWhole},isRec={IsRec},isUse={IsUse},declsPreAttrs={DeclsPreAttrs},attrs={Attrs},vis={Vis},attrsm={Attrsm},mIn={MIn})", mWhole, isRec, isUse, declsPreAttrs, attrs, vis, attrsm, mIn)
    if isUse then
        warning (Error(FSComp.SR.parsUseBindingsIllegalInModules (), mWhole))

    let freeAttrs, decls = declsPreAttrs attrs vis
    capturingLogger.LogDebug("<<< Exiting mkDefnBindings(mWhole={MWhole},isRec={IsRec},isUse={IsUse},declsPreAttrs={DeclsPreAttrs},attrs={Attrs},vis={Vis},attrsm={Attrsm},mIn={MIn})", mWhole, isRec, isUse, declsPreAttrs, attrs, vis, attrsm, mIn)
    // decls might have an extended range due to leading attributes
    let mWhole =
        (mWhole, decls)
        ||> unionRangeWithListBy (fun (SynBinding(range = m)) -> m)
        |> fun m ->
            match mIn with
            | None -> m
            | Some mIn -> unionRanges m mIn

    let letDecls = [ SynModuleDecl.Let(isRec, decls, mWhole, { InKeyword = mIn }) ]

    let attrDecls =
        capturingLogger.LogDebug(">>> Entering attrDecls()")
        if not (isNil freeAttrs) then
            capturingLogger.LogDebug("<<< Exiting attrDecls()")
            [ SynModuleDecl.Attributes(freeAttrs, attrsm) ]
        else
            []

    attrDecls @ letDecls

let idOfPat m p =
    capturingLogger.LogDebug(">>> Entering idOfPat(m={M},p={P})", m, p)
    match p with
        capturingLogger.LogDebug("<<< Exiting idOfPat(m={M},p={P})", m, p)
    | SynPat.Wild r -> mkSynId r "_"
    | SynPat.Named(SynIdent(id, _), false, _, _) -> id
    | SynPat.LongIdent(longDotId = SynLongIdent([ id ], _, _); typarDecls = None; argPats = SynArgPats.Pats []; accessibility = None) -> id
    | _ -> raiseParseErrorAt m (FSComp.SR.parsIntegerForLoopRequiresSimpleIdentifier ())

let checkForMultipleAugmentations m a1 a2 =
    capturingLogger.LogDebug(">>> Entering checkForMultipleAugmentations(m={M},a1={A1},a2={A2})", m, a1, a2)
    if not (isNil a1) && not (isNil a2) then
        capturingLogger.LogDebug("<<< Exiting checkForMultipleAugmentations(m={M},a1={A1},a2={A2})", m, a1, a2)
        raiseParseErrorAt m (FSComp.SR.parsOnlyOneWithAugmentationAllowed ())

    a1 @ a2

let rangeOfLongIdent (lid: LongIdent) =
    capturingLogger.LogDebug(">>> Entering rangeOfLongIdent(lid={Lid})", lid)
    System.Diagnostics.Debug.Assert(not lid.IsEmpty, "the parser should never produce a long-id that is the empty list")
    capturingLogger.LogDebug("<<< Exiting rangeOfLongIdent(lid={Lid})", lid)
    (lid.Head.idRange, lid) ||> unionRangeWithListBy (fun id -> id.idRange)

let appendValToLeadingKeyword mVal leadingKeyword =
    capturingLogger.LogDebug(">>> Entering appendValToLeadingKeyword(mVal={MVal},leadingKeyword={LeadingKeyword})", mVal, leadingKeyword)
    match leadingKeyword with
        capturingLogger.LogDebug("<<< Exiting appendValToLeadingKeyword(mVal={MVal},leadingKeyword={LeadingKeyword})", mVal, leadingKeyword)
    | SynLeadingKeyword.StaticMember(mStatic, mMember) -> SynLeadingKeyword.StaticMemberVal(mStatic, mMember, mVal)
    | SynLeadingKeyword.Member mMember -> SynLeadingKeyword.MemberVal(mMember, mVal)
    | SynLeadingKeyword.Override mOverride -> SynLeadingKeyword.OverrideVal(mOverride, mVal)
    | SynLeadingKeyword.Default(mDefault) -> SynLeadingKeyword.DefaultVal(mDefault, mVal)
    | _ -> leadingKeyword

let mkSynUnionCase attributes (access: SynAccess option) id kind mDecl (xmlDoc, mBar) =
    match access with
    | Some access -> errorR (Error(FSComp.SR.parsUnionCasesCannotHaveVisibilityDeclarations (), access.Range))
    | _ -> ()

    let trivia: SynUnionCaseTrivia = { BarRange = Some mBar }
    let mDecl = unionRangeWithXmlDoc xmlDoc mDecl
    capturingLogger.LogDebug("<<< Exiting mkSynUnionCase(attributes={Attributes},access={Access},id={Id},kind={Kind},mDecl={MDecl})", attributes, access, id, kind, mDecl)
    SynUnionCase(attributes, id, kind, xmlDoc, None, mDecl, trivia)

let mkAutoPropDefn mVal access ident typ mEquals (expr: SynExpr) accessors xmlDoc attribs flags rangeStart =
    capturingLogger.LogDebug(">>> Entering mkAutoPropDefn(mVal={MVal},access={Access},ident={Ident},typ={Typ},mEquals={MEquals},expr={Expr})", mVal, access, ident, typ, mEquals, expr)
    capturingLogger.LogDebug("mkAutoPropDefn(mVal={MVal},access={Access},ident={Ident},typ={Typ},mEquals={MEquals},expr={Expr}): access → {Access1}", mVal, access, ident, typ, mEquals, expr, access)
    let mWith, (getSet, getSetOpt, getterAccess, setterAccess) = accessors
    capturingLogger.LogDebug("<<< Exiting mkAutoPropDefn(mVal={MVal},access={Access},ident={Ident},typ={Typ},mEquals={MEquals},expr={Expr})", mVal, access, ident, typ, mEquals, expr)
    let access = SynValSigAccess.GetSet(access, getterAccess, setterAccess)

    let memberRange =
        capturingLogger.LogDebug(">>> Entering memberRange()")
        match getSetOpt with
            capturingLogger.LogDebug("<<< Exiting memberRange()")
        | None -> unionRanges rangeStart expr.Range |> unionRangeWithXmlDoc xmlDoc
        | Some(getSet: GetSetKeywords) ->
            unionRanges rangeStart expr.Range
            |> unionRangeWithXmlDoc xmlDoc
            |> unionRanges getSet.Range

    let flags, leadingKeyword = flags
    let leadingKeyword = appendValToLeadingKeyword mVal leadingKeyword
    let memberFlags: SynMemberFlags = flags SynMemberKind.Member
    let memberFlagsForSet = flags SynMemberKind.PropertySet
    let isStatic = not memberFlags.IsInstance

    let trivia =
        {
            LeadingKeyword = leadingKeyword
            WithKeyword = mWith
            EqualsRange = mEquals
            capturingLogger.LogDebug(">>> Entering leadingKeyword()")
            capturingLogger.LogDebug("<<< Exiting leadingKeyword()")
            GetSetKeywords = getSetOpt
        }

    SynMemberDefn.AutoProperty(
        attribs,
        isStatic,
        ident,
        typ,
        getSet,
        memberFlags,
        memberFlagsForSet,
        xmlDoc,
        access,
        expr,
        memberRange,
        trivia
    )

let mkSynField
    parseState
    (idOpt: Ident option)
    (t: SynType option)
    (isMutable: range option)
    (vis: SynAccess option)
    (attributes: SynAttributes)
    (mStatic: range option)
    (rangeStart: range)
    (leadingKeyword: SynLeadingKeyword option)
    =

    let t, mStart =
        capturingLogger.LogDebug(">>> Entering t(mStart={MStart})", mStart)
        match t with
            capturingLogger.LogDebug("<<< Exiting t(mStart={MStart})", mStart)
        | Some value -> value, rangeStart
        | None ->

            let mType, mStart =
                capturingLogger.LogDebug(">>> Entering mType(mStart={MStart})", mStart)
                idOpt
                |> Option.map (fun x -> x.idRange)
                |> Option.orElseWith (fun _ -> vis |> Option.map (fun v -> v.Range))
                |> Option.orElse isMutable
                |> Option.orElseWith (fun _ -> leadingKeyword |> Option.map (fun k -> k.Range))
                |> Option.orElseWith (fun _ -> attributes |> List.tryLast |> Option.map (fun l -> l.Range))
                |> Option.map (fun m ->
                  capturingLogger.LogDebug("<<< Exiting mType(mStart={MStart})", mStart)
                  m, rangeStart)
                |> Option.defaultWith (fun _ -> rangeStart.StartRange, rangeStart.StartRange)

            SynType.FromParseError(mType.EndRange), mStart

    let mWhole = unionRanges mStart t.Range
    let xmlDoc = grabXmlDocAtRangeStart (parseState, attributes, mWhole)
    let mWhole = unionRangeWithXmlDoc xmlDoc mWhole

    SynField(
        attributes,
        Option.isSome mStatic,
        idOpt,
        t,
        Option.isSome isMutable,
        xmlDoc,
        vis,
        mWhole,
        {
            LeadingKeyword = leadingKeyword
            MutableKeyword = isMutable
        }
    )

let mkValField
    parseState
    mVal
    (isMutable: range option)
    access
    (idOpt: Ident option)
    (typ: SynType option)
    (rangeStart: range)
    attribs
    mStaticOpt
    =
    let leadingKeyword =
        match mStaticOpt with
        | None -> SynLeadingKeyword.Val mVal
        | Some mStatic -> SynLeadingKeyword.StaticVal(mStatic, mVal)

    let field =
        mkSynField parseState idOpt typ isMutable access attribs mStaticOpt rangeStart (Some leadingKeyword)

    SynMemberDefn.ValField(field, field.Range)

let leadingKeywordIsAbstract =
    capturingLogger.LogDebug(">>> Entering leadingKeywordIsAbstract()")
    function
        capturingLogger.LogDebug("<<< Exiting leadingKeywordIsAbstract()")
    | SynLeadingKeyword.Abstract _
    | SynLeadingKeyword.AbstractMember _
    | SynLeadingKeyword.StaticAbstract _
    | SynLeadingKeyword.StaticAbstractMember _ -> true
    | _ -> false

let mkLetExpression (mIn: range option, mWhole: range, body: SynExpr, bindingInfo: BindingSet) =
    capturingLogger.LogDebug(">>> Entering mkLetExpression(mIn={MIn},mWhole={MWhole},body={Body},bindingInfo={BindingInfo})", mIn, mWhole, body, bindingInfo)
    let (BindingSetPreAttrs(_, isRec, _isUse, declsPreAttrs, _)) = bindingInfo
    capturingLogger.LogDebug("<<< Exiting mkLetExpression(mIn={MIn},mWhole={MWhole},body={Body},bindingInfo={BindingInfo})", mIn, mWhole, body, bindingInfo)
    let ignoredFreeAttrs, decls = declsPreAttrs [] None

    let mWhole =
        match decls with
        | SynBinding(xmlDoc = xmlDoc) :: _ -> unionRangeWithXmlDoc xmlDoc mWhole
        | _ -> mWhole

    if not (isNil ignoredFreeAttrs) then
        warning (Error(FSComp.SR.parsAttributesIgnored (), mWhole))

    SynExpr.LetOrUse(
        {
            IsRecursive = isRec
            Bindings = decls
            Body = body
            Range = mWhole
            Trivia = { InKeyword = mIn }
            IsFromSource = true // User-written let/use bindings
        }
    )

let mkLetBangExpression
    (
        mIn: range option,
        mWhole: range,
        body: SynExpr,
        bangInfo: (SynPat * SynBindingReturnInfo option * SynExpr * SynBinding list * SynLeadingKeyword * range option * bool)
    ) =
    let (pat, returnInfo, rhs, andBangs, leadingKeyword, mEquals, _isUse) = bangInfo
    let spBind = DebugPointAtBinding.Yes(unionRanges leadingKeyword.Range rhs.Range)

    let trivia: SynBindingTrivia =
        {
            LeadingKeyword = leadingKeyword
            InlineKeyword = None
            EqualsRange = mEquals
        }

    let binding =
        capturingLogger.LogDebug(">>> Entering binding()")
        SynBinding(
            accessibility = None,
            kind = SynBindingKind.Normal,
            isInline = false,
            isMutable = false,
            attributes = [],
            xmlDoc = PreXmlDoc.Empty,
            valData = SynInfo.emptySynValData,
            headPat = pat,
            returnInfo = returnInfo,
            expr = rhs,
            range = unionRanges leadingKeyword.Range rhs.Range,
            debugPoint = spBind,
            trivia = trivia
        capturingLogger.LogDebug("binding(): attributes → {Attributes}", attributes)
        capturingLogger.LogDebug("binding(): debugPoint → {DebugPoint}", debugPoint)
        capturingLogger.LogDebug("binding(): isMutable → {IsMutable}", isMutable)
        capturingLogger.LogDebug("binding(): range → {Range}", range)
        capturingLogger.LogDebug("binding(): xmlDoc → {XmlDoc}", xmlDoc)
        capturingLogger.LogDebug("binding(): kind → {Kind}", kind)
        capturingLogger.LogDebug("binding(): isInline → {IsInline}", isInline)
        capturingLogger.LogDebug("binding(): valData → {ValData}", valData)
        capturingLogger.LogDebug("binding(): returnInfo → {ReturnInfo}", returnInfo)
        capturingLogger.LogDebug("binding(): trivia → {Trivia}", trivia)
        capturingLogger.LogDebug("binding(): headPat → {HeadPat}", headPat)
        capturingLogger.LogDebug("binding(): expr → {Expr}", expr)
        capturingLogger.LogDebug("binding(): accessibility → {Accessibility}", accessibility)
        capturingLogger.LogDebug("<<< Exiting binding()")
        )

    SynExpr.LetOrUse
        {
            IsRecursive = false
            Bindings = binding :: andBangs
            Body = body
            Range = mWhole
            Trivia = { InKeyword = mIn }
            IsFromSource = true // User-written let!/use! bindings
        }

let mkAbstractMember
    parseState
    attrs
    (accessBeforeKeyword: SynAccess option)
    memberFlags
    (accessBeforeId: SynAccess option)
    mInline
    id
    typeParams
    typeWithConstraints
    accessors
    =
    if Option.isSome accessBeforeKeyword then
        errorR (Error(FSComp.SR.parsVisibilityDeclarationsShouldComePriorToIdentifier (), rhs parseState 2))

    let (ty: SynType), arity = typeWithConstraints

    let isInline, doc, explicitValTyparDecls =
        capturingLogger.LogDebug(">>> Entering isInline(explicitValTyparDecls={ExplicitValTyparDecls})", explicitValTyparDecls)
        Option.isSome mInline, grabXmlDoc (parseState, attrs, 1), typeParams

    let mWith, (getSet, getSetRangeOpt: GetSetKeywords option, getterAccess, setterAccess) =
        capturingLogger.LogDebug(">>> Entering mWith()")
        accessors

    let getSetAdjuster arity =
        capturingLogger.LogDebug(">>> Entering getSetAdjuster(arity={Arity})", arity)
        match arity, getSet with
            capturingLogger.LogDebug("<<< Exiting getSetAdjuster(arity={Arity})", arity)
        | SynValInfo([], _), SynMemberKind.Member -> SynMemberKind.PropertyGet
        | _ -> getSet

    let mWhole =
        let m = rhs parseState 1

        match getSetRangeOpt with
        | None -> unionRanges m ty.Range
        | Some gs -> unionRanges m gs.Range
        |> unionRangeWithXmlDoc doc

    [ accessBeforeKeyword; accessBeforeId; getterAccess; setterAccess ]
    |> List.iter (function
        | None -> ()
        | Some access -> errorR (Error(FSComp.SR.parsAccessibilityModsIllegalForAbstract (), access.Range)))

    let mkFlags, leadingKeyword = memberFlags

    let trivia =
        {
            LeadingKeyword = leadingKeyword
            InlineKeyword = mInline
            WithKeyword = mWith
            EqualsRange = None
        }

    let vis2 = SynValSigAccess.Single None

    let valSpfn =
        capturingLogger.LogDebug(">>> Entering valSpfn()")
        SynValSig(attrs, id, explicitValTyparDecls, ty, arity, isInline, false, doc, vis2, None, mWhole, trivia)

    let trivia: SynMemberDefnAbstractSlotTrivia = { GetSetKeywords = getSetRangeOpt }

    [
        SynMemberDefn.AbstractSlot(valSpfn, mkFlags (getSetAdjuster arity), mWhole, trivia)
    ]
