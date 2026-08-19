// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

/// Functions for Unicode char-based lexing
module internal FSharp.Compiler.UnicodeLexing

open System.IO
open Internal.Utilities.Text.Lexing

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
type Lexbuf = LexBuffer<char>

type LexBuffer<'char> with

    member lexbuf.GetLocalData<'T when 'T: not null>(key: string, initializer) =
        capturingLogger.LogDebug(">>> Entering GetLocalData(when={When},not={Not},initializer={Initializer})", when, not, initializer)
        match lexbuf.BufferLocalStore.TryGetValue key with
            capturingLogger.LogDebug("<<< Exiting GetLocalData(when={When},not={Not},initializer={Initializer})", when, not, initializer)
        | true, data -> data :?> 'T
        | _ ->
            let data = initializer ()
            capturingLogger.LogDebug("GetLocalData(when={When},not={Not},initializer={Initializer}): data → {Data}", when, not, initializer, data)
            lexbuf.BufferLocalStore[key] <- data
            data

    member lexbuf.TryGetLocalData<'T when 'T: not null>(key: string) =
        capturingLogger.LogDebug(">>> Entering TryGetLocalData(when={When},not={Not},string={String})", when, not, string)
        match lexbuf.BufferLocalStore.TryGetValue key with
            capturingLogger.LogDebug("<<< Exiting TryGetLocalData(when={When},not={Not},string={String})", when, not, string)
        | true, data -> Some(data :?> 'T)
        | _ -> None

let StringAsLexbuf (reportLibraryOnlyFeatures, langVersion, s: string) =
    LexBuffer<char>.FromChars(reportLibraryOnlyFeatures, langVersion, s.ToCharArray())

let FunctionAsLexbuf (reportLibraryOnlyFeatures, langVersion, bufferFiller) =
    LexBuffer<char>.FromFunction(reportLibraryOnlyFeatures, langVersion, bufferFiller)

let SourceTextAsLexbuf (reportLibraryOnlyFeatures, langVersion, sourceText) =
    LexBuffer<char>.FromSourceText(reportLibraryOnlyFeatures, langVersion, sourceText)

let StreamReaderAsLexbuf (reportLibraryOnlyFeatures, langVersion, reader: StreamReader) =
    let mutable isFinished = false

    FunctionAsLexbuf(
        reportLibraryOnlyFeatures,
        langVersion,
        fun (chars, start, length) ->
            if isFinished then
                0
            else
                let nBytesRead = reader.Read(chars, start, length)

                if nBytesRead = 0 then
                    isFinished <- true
                    0
                else
                    nBytesRead
    )
