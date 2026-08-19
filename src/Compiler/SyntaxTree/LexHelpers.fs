// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module internal FSharp.Compiler.Lexhelp

open System
open System.Text

open Internal.Utilities
open Internal.Utilities.Library
open Internal.Utilities.Text.Lexing

open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.Features
open FSharp.Compiler.IO
open FSharp.Compiler.ParseHelpers
open FSharp.Compiler.Parser
open FSharp.Compiler.Syntax
open FSharp.Compiler.Syntax.PrettyNaming
open FSharp.Compiler.SyntaxTreeOps
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Range
open FSharp.Compiler.UnicodeLexing

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
/// Manage lexer resources (string interning)
[<Sealed>]
type LexResourceManager(?capacity: int) =
    let strings =
        capturingLogger.LogDebug(">>> Entering strings()")
        System.Collections.Concurrent.ConcurrentDictionary<string, token>(Environment.ProcessorCount, defaultArg capacity 1024)

    member x.InternIdentifierToken(s) =
        capturingLogger.LogDebug(">>> Entering InternIdentifierToken(s={S})", s)
        match strings.TryGetValue s with
            capturingLogger.LogDebug("<<< Exiting InternIdentifierToken(s={S})", s)
        | true, res -> res
        | _ ->
            let res = IDENT s
            strings[s] <- res
            res

/// Lexer parameters
type LexArgs =
    {
        conditionalDefines: string list
        resourceManager: LexResourceManager
        diagnosticsLogger: DiagnosticsLogger
        applyLineDirectives: bool
        pathMap: PathMap
        mutable ifdefStack: LexerIfdefStack
        mutable stringNest: LexerInterpolatedStringNesting
        mutable interpolationDelimiterLength: int
    }

/// possible results of lexing a long Unicode escape sequence in a string literal, e.g. "\U0001F47D",
/// "\U000000E7", or "\UDEADBEEF" returning SurrogatePair, SingleChar, or Invalid, respectively
type LongUnicodeLexResult =
    | SurrogatePair of uint16 * uint16
    | SingleChar of uint16
    | Invalid

let mkLexargs (conditionalDefines, resourceManager, ifdefStack, diagnosticsLogger, pathMap: PathMap, applyLineDirectives) =
    capturingLogger.LogDebug(">>> Entering mkLexargs(conditionalDefines={ConditionalDefines},resourceManager={ResourceManager},ifdefStack={IfdefStack},diagnosticsLogger={DiagnosticsLogger},pathMap={PathMap},applyLineDirectives={ApplyLineDirectives})", conditionalDefines, resourceManager, ifdefStack, diagnosticsLogger, pathMap, applyLineDirectives)
    {
        conditionalDefines = conditionalDefines
        ifdefStack = ifdefStack
        resourceManager = resourceManager
        diagnosticsLogger = diagnosticsLogger
        applyLineDirectives = applyLineDirectives
        stringNest = []
        pathMap = pathMap
        capturingLogger.LogDebug("mkLexargs(conditionalDefines={ConditionalDefines},resourceManager={ResourceManager},ifdefStack={IfdefStack},diagnosticsLogger={DiagnosticsLogger},pathMap={PathMap},applyLineDirectives={ApplyLineDirectives}): interpolationDelimiterLength → {InterpolationDelimiterLength}", conditionalDefines, resourceManager, ifdefStack, diagnosticsLogger, pathMap, applyLineDirectives, interpolationDelimiterLength)
        capturingLogger.LogDebug("mkLexargs(conditionalDefines={ConditionalDefines},resourceManager={ResourceManager},ifdefStack={IfdefStack},diagnosticsLogger={DiagnosticsLogger},pathMap={PathMap},applyLineDirectives={ApplyLineDirectives}): stringNest → {StringNest}", conditionalDefines, resourceManager, ifdefStack, diagnosticsLogger, pathMap, applyLineDirectives, stringNest)
        capturingLogger.LogDebug("<<< Exiting mkLexargs(conditionalDefines={ConditionalDefines},resourceManager={ResourceManager},ifdefStack={IfdefStack},diagnosticsLogger={DiagnosticsLogger},pathMap={PathMap},applyLineDirectives={ApplyLineDirectives})", conditionalDefines, resourceManager, ifdefStack, diagnosticsLogger, pathMap, applyLineDirectives)
        interpolationDelimiterLength = 0
    }

/// Register the lexbuf and call the given function
let reusingLexbufForParsing (lexbuf: Lexbuf) f =
    capturingLogger.LogDebug(">>> Entering reusingLexbufForParsing(lexbuf={Lexbuf})", lexbuf)
    use _ = UseBuildPhase BuildPhase.Parse

    capturingLogger.LogDebug("<<< Exiting reusingLexbufForParsing(lexbuf={Lexbuf})", lexbuf)
    try
        f ()
    with
    | :? OperationCanceledException ->
      capturingLogger.LogError("Exception in reusingLexbufForParsing(lexbuf={Lexbuf}): {Arg1}", lexbuf, _.Message)
      reraise ()
    | e ->
        capturingLogger.LogError("Exception in reusingLexbufForParsing(lexbuf={Lexbuf}): {Arg1}", lexbuf, e.Message)
        raise (
            WrappedError(
                e,
                (try
                    lexbuf.LexemeRange
                 with _ ->
                     range0)
            )
        )

let resetLexbufPos fileName (lexbuf: Lexbuf) =
    capturingLogger.LogDebug(">>> Entering resetLexbufPos(fileName={FileName},lexbuf={Lexbuf})", fileName, lexbuf)
    lexbuf.EndPos <- Position.FirstLine(FileIndex.fileIndexOfFile fileName)

/// Reset the lexbuf, configure the initial position with the given file name and call the given function
let usingLexbufForParsing (lexbuf: Lexbuf, fileName) f =
    capturingLogger.LogDebug(">>> Entering usingLexbufForParsing(lexbuf={Lexbuf},fileName={FileName})", lexbuf, fileName)
    resetLexbufPos fileName lexbuf
    capturingLogger.LogDebug("<<< Exiting usingLexbufForParsing(lexbuf={Lexbuf},fileName={FileName})", lexbuf, fileName)
    reusingLexbufForParsing lexbuf (fun () -> f lexbuf)

//------------------------------------------------------------------------
// Functions to manipulate lexer transient state
//-----------------------------------------------------------------------

let stringBufferAsString (buf: ByteBuffer) =
    capturingLogger.LogDebug(">>> Entering stringBufferAsString(buf={Buf})", buf)
    let buf = buf.AsMemory()

    capturingLogger.LogDebug("stringBufferAsString(buf={Buf}): buf → {Buf1}", buf, buf)
    if buf.Length % 2 <> 0 then
        failwith "Expected even number of bytes"

    let chars: char[] = Array.zeroCreate (buf.Length / 2)
    capturingLogger.LogDebug("stringBufferAsString(buf={Buf}): chars → {Chars}", buf, chars)

    for i = 0 to (buf.Length / 2) - 1 do
        let hi = buf.Span[i * 2 + 1]
        let lo = buf.Span[i * 2]
        let c = char (((int hi) * 256) + (int lo))
        capturingLogger.LogDebug("stringBufferAsString(buf={Buf}): c → {C}", buf, c)
        capturingLogger.LogDebug("<<< Exiting stringBufferAsString(buf={Buf})", buf)
        chars[i] <- c

    String(chars)

/// When lexing bytearrays we don't expect to see any unicode stuff.
/// Likewise when lexing string constants we shouldn't see any trigraphs > 127
/// So to turn the bytes collected in the string buffer back into a bytearray
/// we just take every second byte we stored.  Note all bytes > 127 should have been
/// stored using addIntChar
let stringBufferAsBytes (buf: ByteBuffer) =
    capturingLogger.LogDebug(">>> Entering stringBufferAsBytes(buf={Buf})", buf)
    let bytes = buf.AsMemory()
    capturingLogger.LogDebug("<<< Exiting stringBufferAsBytes(buf={Buf})", buf)
    capturingLogger.LogDebug("stringBufferAsBytes(buf={Buf}): bytes → {Bytes}", buf, bytes)
    Array.init (bytes.Length / 2) (fun i -> bytes.Span[i * 2])

[<Flags>]
type LexerStringFinisherContext =
    | InterpolatedPart = 1
    | Verbatim = 2
    | TripleQuote = 4

type LexerStringFinisher =
    | LexerStringFinisher of (ByteBuffer -> LexerStringKind -> LexerStringFinisherContext -> LexerContinuation -> token)

    member fin.Finish (buf: ByteBuffer) kind context cont =
        capturingLogger.LogDebug(">>> Entering Finish(buf={Buf})", buf)
        let (LexerStringFinisher f) = fin
        capturingLogger.LogDebug("<<< Exiting Finish(buf={Buf})", buf)
        f buf kind context cont

    static member Default =
        LexerStringFinisher(fun buf kind context cont ->
            let isPart = context.HasFlag(LexerStringFinisherContext.InterpolatedPart)
            let isVerbatim = context.HasFlag(LexerStringFinisherContext.Verbatim)
            let isTripleQuote = context.HasFlag(LexerStringFinisherContext.TripleQuote)

            if kind.IsInterpolated then
                let s = stringBufferAsString buf

                if kind.IsInterpolatedFirst then
                    let synStringKind =
                        if isTripleQuote then SynStringKind.TripleQuote
                        elif isVerbatim then SynStringKind.Verbatim
                        else SynStringKind.Regular

                    if isPart then
                        INTERP_STRING_BEGIN_PART(s, synStringKind, cont)
                    else
                        INTERP_STRING_BEGIN_END(s, synStringKind, cont)
                else if isPart then
                    INTERP_STRING_PART(s, cont)
                else
                    INTERP_STRING_END(s, cont)
            elif kind.IsByteString then
                let synByteStringKind =
                    if isVerbatim then
                        SynByteStringKind.Verbatim
                    else
                        SynByteStringKind.Regular

                BYTEARRAY(stringBufferAsBytes buf, synByteStringKind, cont)
            else
                let synStringKind =
                    if isVerbatim then SynStringKind.Verbatim
                    elif isTripleQuote then SynStringKind.TripleQuote
                    else SynStringKind.Regular

                STRING(stringBufferAsString buf, synStringKind, cont))

type LexerStringArgs = ByteBuffer * LexerStringFinisher * range * LexerStringKind * LexArgs
type SingleLineCommentArgs = (range * StringBuilder) option * int * range * range * LexArgs
type BlockCommentArgs = int * range * LexArgs

let addUnicodeString (buf: ByteBuffer) (x: string) =
    capturingLogger.LogDebug(">>> Entering addUnicodeString(buf={Buf})", buf)
    buf.EmitBytes(Encoding.Unicode.GetBytes x)

let addIntChar (buf: ByteBuffer) c =
    capturingLogger.LogDebug(">>> Entering addIntChar(buf={Buf})", buf)
    buf.EmitIntAsByte(c % 256)
    capturingLogger.LogDebug("<<< Exiting addIntChar(buf={Buf})", buf)
    buf.EmitIntAsByte(c / 256)

let addUnicodeChar buf c = addIntChar buf (int c)

let addByteChar buf (c: char) = addIntChar buf (int32 c % 256)

type LargerThanOneByte = int
type LargerThan127ButInsideByte = int

/// Sanity check that high bytes are zeros. Further check each low byte <= 127
let errorsInByteStringBuffer (buf: ByteBuffer) =
    capturingLogger.LogDebug(">>> Entering errorsInByteStringBuffer(buf={Buf})", buf)
    let bytes = buf.AsMemory()
    assert (bytes.Length % 2 = 0)
    capturingLogger.LogDebug("errorsInByteStringBuffer(buf={Buf}): bytes → {Bytes}", buf, bytes)

    // Enhancement?: return faulty values?
    //     But issue: we don't know range of values -> no direct mapping from value to range & notation

    // values with high byte <> 0
    let mutable largerThanOneByteCount = 0
    // values with high byte = 0, but low byte > 127
    let mutable largerThan127ButSingleByteCount = 0

    for i = 0 to bytes.Length / 2 - 1 do
        if bytes.Span[i * 2 + 1] <> 0uy then
            largerThanOneByteCount <- largerThanOneByteCount + 1
        elif bytes.Span[i * 2] > 127uy then
            capturingLogger.LogDebug("<<< Exiting errorsInByteStringBuffer(buf={Buf})", buf)
            largerThan127ButSingleByteCount <- largerThan127ButSingleByteCount + 1

    if largerThanOneByteCount + largerThan127ButSingleByteCount > 0 then
        Some(largerThanOneByteCount, largerThan127ButSingleByteCount)
    else
        None

let incrLine (lexbuf: LexBuffer<_>) = lexbuf.EndPos <- lexbuf.EndPos.NextLine

let advanceColumnBy (lexbuf: LexBuffer<_>) n =
    capturingLogger.LogDebug(">>> Entering advanceColumnBy(lexbuf={Lexbuf})", lexbuf)
    lexbuf.EndPos <- lexbuf.EndPos.ShiftColumnBy(n)

let trigraph c1 c2 c3 =
    capturingLogger.LogDebug(">>> Entering trigraph(c1={C1},c2={C2},c3={C3})", c1, c2, c3)
    let digit (c: char) = int c - int '0'
    capturingLogger.LogDebug("<<< Exiting trigraph(c1={C1},c2={C2},c3={C3})", c1, c2, c3)
    char (digit c1 * 100 + digit c2 * 10 + digit c3)

let digit d =
    capturingLogger.LogDebug(">>> Entering digit(d={D})", d)
    if d >= '0' && d <= '9' then
        capturingLogger.LogDebug("<<< Exiting digit(d={D})", d)
        int32 d - int32 '0'
    else
        failwith "digit"

let hexdigit d =
    capturingLogger.LogDebug(">>> Entering hexdigit(d={D})", d)
    if d >= '0' && d <= '9' then digit d
    capturingLogger.LogDebug("<<< Exiting hexdigit(d={D})", d)
    elif d >= 'a' && d <= 'f' then int32 d - int32 'a' + 10
    elif d >= 'A' && d <= 'F' then int32 d - int32 'A' + 10
    else failwith "hexdigit"

let unicodeGraphShort (s: string) =
    capturingLogger.LogDebug(">>> Entering unicodeGraphShort(s={S})", s)
    if s.Length <> 4 then
        capturingLogger.LogDebug("<<< Exiting unicodeGraphShort(s={S})", s)
        failwith "unicodegraph"

    uint16 (hexdigit s[0] * 4096 + hexdigit s[1] * 256 + hexdigit s[2] * 16 + hexdigit s[3])

let hexGraphShort (s: string) =
    capturingLogger.LogDebug(">>> Entering hexGraphShort(s={S})", s)
    if s.Length <> 2 then
        capturingLogger.LogDebug("<<< Exiting hexGraphShort(s={S})", s)
        failwith "hexgraph"

    uint16 (hexdigit s[0] * 16 + hexdigit s[1])

let unicodeGraphLong (s: string) =
    capturingLogger.LogDebug(">>> Entering unicodeGraphLong(s={S})", s)
    if s.Length <> 8 then
        capturingLogger.LogDebug("<<< Exiting unicodeGraphLong(s={S})", s)
        failwith "unicodeGraphLong"

    let high =
        capturingLogger.LogDebug(">>> Entering high()")
        hexdigit s[0] * 4096 + hexdigit s[1] * 256 + hexdigit s[2] * 16 + hexdigit s[3] in

    let low =
        capturingLogger.LogDebug(">>> Entering low()")
        hexdigit s[4] * 4096 + hexdigit s[5] * 256 + hexdigit s[6] * 16 + hexdigit s[7] in
    // not a surrogate pair
    if high = 0 then
        SingleChar(uint16 low)
    // invalid encoding
    elif high > 0x10 then
        Invalid
    // valid supplementary character: code points U+10000 to U+10FFFF
    // valid surrogate pair: see http://www.unicode.org/versions/latest/ch03.pdf , "Surrogates" section
    // high-surrogate code point (U+D800 to U+DBFF) followed by low-surrogate code point (U+DC00 to U+DFFF)
    else
        let codepoint = high * 0x10000 + low
        let hiSurr = uint16 (0xD800 + ((codepoint - 0x10000) / 0x400))
        let loSurr = uint16 (0xDC00 + ((codepoint - 0x10000) % 0x400))
        SurrogatePair(hiSurr, loSurr)

let escape c =
    capturingLogger.LogDebug(">>> Entering escape(c={C})", c)
    match c with
        capturingLogger.LogDebug("<<< Exiting escape(c={C})", c)
    | '\\' -> '\\'
    | '\'' -> '\''
    | 'a' -> char 7
    | 'f' -> char 12
    | 'v' -> char 11
    | 'n' -> '\n'
    | 't' -> '\t'
    | 'b' -> '\b'
    | 'r' -> '\r'
    | c -> c

//------------------------------------------------------------------------
// Keyword table
//-----------------------------------------------------------------------

exception ReservedKeyword of RichText * range

module Keywords =
    type private compatibilityMode =
        | ALWAYS (* keyword *)
        | FSHARP (* keyword, but an identifier under --ml-compatibility mode *)

    let private keywordList =
        capturingLogger.LogDebug(">>> Entering keywordList()")
        [
            FSHARP, "abstract", ABSTRACT
            ALWAYS, "and", AND
            ALWAYS, "as", AS
            ALWAYS, "assert", ASSERT
            ALWAYS, "base", BASE
            ALWAYS, "begin", BEGIN
            ALWAYS, "class", CLASS
            FSHARP, "const", CONST
            FSHARP, "default", DEFAULT
            FSHARP, "delegate", DELEGATE
            ALWAYS, "do", DO
            ALWAYS, "done", DONE
            FSHARP, "downcast", DOWNCAST
            ALWAYS, "downto", DOWNTO
            FSHARP, "elif", ELIF
            ALWAYS, "else", ELSE
            ALWAYS, "end", END
            ALWAYS, "exception", EXCEPTION
            FSHARP, "extern", EXTERN
            ALWAYS, "false", FALSE
            ALWAYS, "finally", FINALLY
            FSHARP, "fixed", FIXED
            ALWAYS, "for", FOR
            ALWAYS, "fun", FUN
            ALWAYS, "function", FUNCTION
            FSHARP, "global", GLOBAL
            ALWAYS, "if", IF
            ALWAYS, "in", IN
            ALWAYS, "inherit", INHERIT
            FSHARP, "inline", INLINE
            FSHARP, "interface", INTERFACE
            FSHARP, "internal", INTERNAL
            ALWAYS, "lazy", LAZY
            ALWAYS, "let", LET(false)
            ALWAYS, "match", MATCH
            FSHARP, "member", MEMBER
            ALWAYS, "mod", INFIX_STAR_DIV_MOD_OP "mod"
            ALWAYS, "module", MODULE
            ALWAYS, "mutable", MUTABLE
            FSHARP, "namespace", NAMESPACE
            ALWAYS, "new", NEW
            FSHARP, "null", NULL
            ALWAYS, "of", OF
            ALWAYS, "open", OPEN
            ALWAYS, "or", OR
            FSHARP, "override", OVERRIDE
            ALWAYS, "private", PRIVATE
            FSHARP, "public", PUBLIC
            ALWAYS, "rec", REC
            FSHARP, "return", YIELD(false)
            ALWAYS, "sig", SIG
            FSHARP, "static", STATIC
            ALWAYS, "struct", STRUCT
            ALWAYS, "then", THEN
            ALWAYS, "to", TO
            ALWAYS, "true", TRUE
            ALWAYS, "try", TRY
            ALWAYS, "type", TYPE
            FSHARP, "upcast", UPCAST
            FSHARP, "use", LET(true)
            ALWAYS, "val", VAL
            FSHARP, "void", VOID
            ALWAYS, "when", WHEN
            ALWAYS, "while", WHILE
            ALWAYS, "with", WITH
            FSHARP, "yield", YIELD(true)
            ALWAYS, "_", UNDERSCORE
            (*------- for prototyping and explaining offside rule *)
            FSHARP, "__token_OBLOCKSEP", OBLOCKSEP
            FSHARP, "__token_OWITH", OWITH
            FSHARP, "__token_ODECLEND", ODECLEND(range0, false)
            FSHARP, "__token_OTHEN", OTHEN
            FSHARP, "__token_OELSE", OELSE
            FSHARP, "__token_OEND", OEND
            FSHARP, "__token_ODO", ODO
            FSHARP, "__token_OLET", OLET(true)
            FSHARP, "__token_constraint", CONSTRAINT
        ]
        (*------- reserved keywords which are ml-compatibility ids *)
        capturingLogger.LogDebug("<<< Exiting keywordList()")
        @ List.map
            (fun s -> (FSHARP, s, RESERVED))
            [
                "break"
                "checked"
                "component"
                "constraint"
                "continue"
                "fori"
                "include"
                "mixin"
                "parallel"
                "params"
                "process"
                "protected"
                "pure"
                "sealed"
                "trait"
                "tailcall"
                "virtual"
            ]

    //------------------------------------------------------------------------
    // Keywords
    //-----------------------------------------------------------------------

    let keywordNames = keywordList |> List.map (fun (_, w, _) -> w)

    let keywordTable =
        capturingLogger.LogDebug(">>> Entering keywordTable()")
        let tab = System.Collections.Generic.Dictionary<string, token>(100)

        capturingLogger.LogDebug("keywordTable(): tab → {Tab}", tab)
        for _, keyword, token in keywordList do
            capturingLogger.LogDebug("<<< Exiting keywordTable()")
            tab.Add(keyword, token)

        tab

    let IdentifierToken args (lexbuf: Lexbuf) (s: string) =
        capturingLogger.LogDebug(">>> Entering IdentifierToken(args={Args},lexbuf={Lexbuf},s={S})", args, lexbuf, s)
        if IsCompilerGeneratedName s then
            capturingLogger.LogDebug("<<< Exiting IdentifierToken(args={Args},lexbuf={Lexbuf},s={S})", args, lexbuf, s)
            warning (Error(FSComp.SR.lexhlpIdentifiersContainingAtSymbolReserved (), lexbuf.LexemeRange))

        args.resourceManager.InternIdentifierToken s

    let KeywordOrIdentifierToken args (lexbuf: Lexbuf) s =
        capturingLogger.LogDebug(">>> Entering KeywordOrIdentifierToken(args={Args},lexbuf={Lexbuf})", args, lexbuf)
        match keywordTable.TryGetValue s with
            capturingLogger.LogDebug("<<< Exiting KeywordOrIdentifierToken(args={Args},lexbuf={Lexbuf})", args, lexbuf)
        | true, v ->
            match v with
            | RESERVED ->
                warning (ReservedKeyword(FSComp.SR.lexhlpIdentifierReserved (RichText.mkKeyword s), lexbuf.LexemeRange))
                IdentifierToken args lexbuf s
            | _ -> v
        | _ ->
            match s with
            | "__SOURCE_DIRECTORY__"
            | "__SOURCE_FILE__"
            | "__LINE__" -> KEYWORD_STRING(s, getSourceIdentifierValue args.pathMap s lexbuf.LexemeRange)
            | _ -> IdentifierToken args lexbuf s

/// Arbitrary value
[<Literal>]
let StringCapacity = 100
